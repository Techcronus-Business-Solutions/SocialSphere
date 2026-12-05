using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Options;
using SocialSphere.Api.Persistence;

namespace SocialSphere.Api.Services;

/// <summary>
/// Publishes scheduled posts when their time comes. It looks for due posts every few seconds and publishes each one as
/// its owner, through the same <see cref="PostPublisher"/> the "Publish now" button uses, so a post goes live only when
/// its account is verified, the live switch is on, the plan allows it and the text isn't demo content. Everything else
/// is a labeled simulated publish. A post that keeps failing is retried a few times and then returned to drafts, with
/// every attempt in the publish history. Posts that are long overdue (the server was off) are left alone.
/// </summary>
public sealed class ScheduledPublisherService(
    IServiceScopeFactory scopes,
    IOptions<PublishingOptions> options,
    TimeProvider time,
    ILogger<ScheduledPublisherService> logger) : BackgroundService
{
    private const int BatchSize = 25;

    // Failures are remembered in memory only. After a restart a failing post simply starts its tries again.
    private readonly Dictionary<Guid, (int Attempts, DateTime NextTry)> _failures = [];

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

    /// <summary>One pass over the posts that are due. Returns how many it handled.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        var o = options.Value;
        var now = time.GetUtcNow().UtcDateTime;
        var oldest = now.AddMinutes(-o.EffectiveLateGraceMinutes);

        List<(Guid Id, Guid UserId)> due;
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
        }

        var handled = 0;
        foreach (var (postId, userId) in due)
        {
            ct.ThrowIfCancellationRequested();
            if (_failures.TryGetValue(postId, out var f) && f.NextTry > now) continue;

            // A fresh scope per post: its own database context, acting as the post's owner and nobody else.
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<CurrentUser>().RunAs(userId);
            var publisher = scope.ServiceProvider.GetRequiredService<PostPublisher>();

            try
            {
                var outcome = await publisher.PublishDueAsync(postId, ct);
                switch (outcome.Status)
                {
                    case PublishPostStatus.Busy:
                        continue; // "Publish now" is sending it; look again next time.
                    case PublishPostStatus.Done when outcome.Result is { Success: true }:
                        _failures.Remove(postId);
                        handled++;
                        logger.LogInformation("Scheduled post {PostId} published ({Mode}).", postId, outcome.Result.Mode);
                        break;
                    case PublishPostStatus.Done when outcome.Post is { Status: not PostStatus.Scheduled }:
                        // Refused before sending and already handed back to drafts (nothing left to retry).
                        _failures.Remove(postId);
                        handled++;
                        break;
                    case PublishPostStatus.Done:
                        handled++;
                        var attempts = (_failures.TryGetValue(postId, out var prior) ? prior.Attempts : 0) + 1;
                        logger.LogWarning("Scheduled post {PostId} failed (try {Attempts} of {Max}): {Message}",
                            postId, attempts, o.EffectiveMaxAttempts, outcome.Result?.Message);
                        if (attempts >= o.EffectiveMaxAttempts)
                        {
                            _failures.Remove(postId);
                            await publisher.GiveUpAsync(postId, attempts, ct);
                        }
                        else
                        {
                            _failures[postId] = (attempts, now.AddSeconds(o.EffectiveRetryBaseSeconds * Math.Pow(2, attempts - 1)));
                        }
                        break;
                    default:
                        _failures.Remove(postId); // gone, or already published elsewhere
                        break;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Scheduled post {PostId} could not be processed.", postId);
            }
        }
        return handled;
    }
}
