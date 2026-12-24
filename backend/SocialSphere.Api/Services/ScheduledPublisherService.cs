using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Options;
using SocialSphere.Api.Persistence;

namespace SocialSphere.Api.Services;

/// <summary>
/// Publishes scheduled posts and stories when their time comes. It looks for due posts every few seconds and publishes each one as
/// its owner, through the same <see cref="PostPublisher"/> the "Publish now" button uses, so a post goes live only when
/// its account is verified, the live switch is on, the plan allows it and the text is the person's own (or sample-writer text
/// they confirmed when they scheduled it). Everything else is a labeled simulated publish, except when the account was connected
/// and no longer works: then the post fails, because "practice" would look like it went out. A post that keeps failing is retried
/// a few times and then returned to drafts, with every attempt in the publish history. Posts that are long overdue (the server
/// was off) are left alone. A few posts are sent side by side, so a video that takes minutes never makes the next post late.
/// Of several running copies of the server only one does all this: see <see cref="SchedulerTurn"/>.
/// </summary>
public sealed class ScheduledPublisherService(
    IServiceScopeFactory scopes,
    PublishJobs jobs,
    SchedulerTurn turn,
    IOptions<PublishingOptions> options,
    TimeProvider time,
    ILogger<ScheduledPublisherService> logger) : BackgroundService
{
    private const int BatchSize = 25;
    private const int AtOnce = 4;

    // Failures are remembered in memory only. After a restart a failing post simply starts its tries again.
    private readonly ConcurrentDictionary<Guid, (int Attempts, DateTime NextTry)> _failures = [];
    private readonly ConcurrentDictionary<Guid, Task> _sending = [];
    private readonly SemaphoreSlim _slots = new(AtOnce);

    // A post that is being sent when the server stops may finish first. Cutting it off would leave open whether Facebook or
    // Instagram already has it, and the next start would send it again.
    private static readonly TimeSpan FinishWithin = TimeSpan.FromSeconds(20);
    private readonly CancellationTokenSource _cutOff = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        if (!o.BackgroundEnabled)
        {
            logger.LogInformation("The scheduled publisher is turned off (Publishing:BackgroundEnabled = false). Scheduled posts stay scheduled.");
            return;
        }

        logger.LogInformation("The scheduled publisher is running. It checks for due posts every {Seconds} seconds.", o.EffectivePollSeconds);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(o.EffectivePollSeconds));
        try
        {
            do
            {
                try { await RunOnceAsync(stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // A database hiccup must not stop the publisher for good.
                    logger.LogError(ex, "The scheduled publisher hit an error and will try again.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken); // from here on nothing new is started
        try { await Task.WhenAll(_sending.Values).WaitAsync(FinishWithin, cancellationToken); }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            logger.LogWarning("The server stopped while a scheduled post was still being sent.");
        }
        await _cutOff.CancelAsync();
    }

    /// <summary>One pass over the posts that are due. Starts sending each one and returns without waiting for them.</summary>
    private async Task RunOnceAsync(CancellationToken ct)
    {
        if (!await turn.IsMineAsync(ct)) return; // another running copy of the server sends them

        var now = time.GetUtcNow().UtcDateTime;
        var oldest = now.AddMinutes(-options.Value.EffectiveLateGraceMinutes);

        List<(Guid Id, Guid UserId)> due;
        List<(Guid Id, Guid UserId, bool Confirmed)> stories;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var rows = await db.Posts
                .Where(p => p.Status == PostStatus.Scheduled && p.ScheduledAtUtc != null && p.ScheduledAtUtc <= now && p.ScheduledAtUtc >= oldest)
                .OrderBy(p => p.ScheduledAtUtc)
                .Select(p => new { p.Id, p.UserId })
                .Take(BatchSize)
                .ToListAsync(ct);
            due = rows.Select(r => (r.Id, r.UserId)).ToList();

            var ready = await db.Stories
                .Where(s => s.Status == PostStatus.Scheduled && s.ScheduledAtUtc != null && s.ScheduledAtUtc <= now && s.ScheduledAtUtc >= oldest)
                .OrderBy(s => s.ScheduledAtUtc)
                .Take(BatchSize)
                .ToListAsync(ct);
            stories = [];
            foreach (var s in ready)
            {
                // Marked before it is handed over, so the next look (or a second server) doesn't take it again.
                s.Status = PostStatus.Publishing;
                stories.Add((s.Id, s.UserId, s.LiveConfirmed));
            }
            if (ready.Count > 0) await db.SaveChangesAsync(ct);
        }

        foreach (var (storyId, userId, confirmed) in stories) jobs.StartStory(userId, storyId, confirmDemoText: confirmed, scheduled: true);

        foreach (var (postId, userId) in due)
        {
            if (_failures.TryGetValue(postId, out var f) && f.NextTry > now) continue;
            if (_sending.ContainsKey(postId)) continue;
            _sending[postId] = SendAsync(postId, userId, ct);
        }
    }

    private async Task SendAsync(Guid postId, Guid userId, CancellationToken ct)
    {
        await Task.Yield();     // so the loop above can note this task before it finishes
        try
        {
            await _slots.WaitAsync(ct);
            try { await SendOneAsync(postId, userId, _cutOff.Token); }
            finally { _slots.Release(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            logger.LogError(ex, "Scheduled post {PostId} could not be processed.", postId);
        }
        finally { _sending.TryRemove(postId, out _); }
    }

    private async Task SendOneAsync(Guid postId, Guid userId, CancellationToken ct)
    {
        var o = options.Value;

        // A fresh scope per post: its own database context, acting as the post's owner and nobody else.
        using var scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<CurrentUser>().RunAs(userId);
        var publisher = scope.ServiceProvider.GetRequiredService<PostPublisher>();

        var outcome = await publisher.PublishDueAsync(postId, ct);
        switch (outcome.Status)
        {
            case PublishPostStatus.Busy:
                return; // "Publish now" is sending it; look again next time.
            case PublishPostStatus.Done when outcome.Result is { Success: true }:
                _failures.TryRemove(postId, out _);
                logger.LogInformation("Scheduled post {PostId} published ({Mode}).", postId, outcome.Result.Mode);
                break;
            case PublishPostStatus.Done when outcome.Post is { Status: not PostStatus.Scheduled }:
                // Refused before sending, or not certain to have failed, and already handed back to drafts (nothing left to retry).
                _failures.TryRemove(postId, out _);
                break;
            case PublishPostStatus.Done:
                var attempts = (_failures.TryGetValue(postId, out var prior) ? prior.Attempts : 0) + 1;
                logger.LogWarning("Scheduled post {PostId} failed (try {Attempts} of {Max}): {Message}",
                    postId, attempts, o.EffectiveMaxAttempts, outcome.Result?.Message);
                if (attempts >= o.EffectiveMaxAttempts)
                {
                    _failures.TryRemove(postId, out _);
                    await publisher.GiveUpAsync(postId, attempts, ct);
                }
                else
                {
                    _failures[postId] = (attempts, time.GetUtcNow().UtcDateTime.AddSeconds(o.EffectiveRetryBaseSeconds * Math.Pow(2, attempts - 1)));
                }
                break;
            default:
                _failures.TryRemove(postId, out _); // gone, or already published elsewhere
                break;
        }
    }
}
