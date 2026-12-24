using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Models;
using SocialSphere.Api.Options;
using SocialSphere.Api.Persistence;
using SocialSphere.Api.Services.Stories;

namespace SocialSphere.Api.Services;

/// <summary>
/// Sends videos and stories in the background and remembers how far each one has got, so the page can show "Uploading 40%" and the
/// person can leave it. When the app starts it also looks after posts that were being sent when it last stopped (see
/// <see cref="PostPublisher.RecoverAsync"/>).
/// </summary>
public sealed class PublishJobs(IServiceScopeFactory scopes, SchedulerTurn turn, IOptions<PublishingOptions> options, TimeProvider time, ILogger<PublishJobs> logger) : IHostedService
{
    private readonly ConcurrentDictionary<Guid, PublishProgressDto> _progress = new();
    private readonly ConcurrentDictionary<Guid, Task> _running = new();
    private readonly CancellationTokenSource _stop = new();

    /// <summary>How a post is getting on, or null when it isn't being sent.</summary>
    public PublishProgressDto? ProgressOf(Guid postId) => _progress.TryGetValue(postId, out var p) ? p : null;

    /// <summary>Notes how far a post has got. Only kept for posts that are being sent in the background.</summary>
    public void Report(Guid postId, string stage, int? percent, string? detail = null)
    {
        if (_progress.TryGetValue(postId, out var now)) _progress[postId] = now with { Stage = stage, Percent = percent, Detail = detail };
    }

    /// <summary>Starts following a post that is about to be sent.</summary>
    public void Follow(Guid postId) => _progress[postId] = new PublishProgressDto("uploading", 0, time.GetUtcNow());

    public void Unfollow(Guid postId) => _progress.TryRemove(postId, out _);

    /// <summary>Sends a post that has just been marked "Publishing".</summary>
    public void Start(Guid userId, Guid postId, bool confirmDemoText) =>
        Run(postId, userId, async (sp, ct) =>
        {
            var outcome = await sp.GetRequiredService<PostPublisher>().SendMarkedAsync(postId, confirmDemoText, ct);
            logger.LogInformation("Video post {PostId}: {Status}, {Outcome}.", postId, outcome.Status, outcome.Result is { } r ? (r.Success ? "sent" : r.Message) : "nothing to do");
        });

    /// <summary>Sends a story that has just been marked "Publishing".</summary>
    /// <param name="scheduled">Its time has come, and nobody is watching.</param>
    public void StartStory(Guid userId, Guid storyId, bool confirmDemoText, bool scheduled = false) =>
        Run(storyId, userId, (sp, ct) => sp.GetRequiredService<StoryPublisher>().SendAsync(storyId, confirmDemoText, ct, scheduled), isStory: true);

    private void Run(Guid postId, Guid userId, Func<IServiceProvider, CancellationToken, Task> work, bool isStory = false)
    {
        Follow(postId);
        _running[postId] = Task.Run(async () =>
        {
            try
            {
                using var scope = scopes.CreateScope();
                scope.ServiceProvider.GetRequiredService<CurrentUser>().RunAs(userId);
                await work(scope.ServiceProvider, _stop.Token);
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                logger.LogInformation("The app is stopping while post {PostId} is being sent. It will be looked at when the app starts again.", postId);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Sending {Kind} {PostId} stopped unexpectedly.", isStory ? "story" : "post", postId);
                await GiveBackAsync(postId, userId, isStory);
            }
            finally
            {
                Unfollow(postId);
                _running.TryRemove(postId, out _);
            }
        });
    }

    /// <summary>After an unexpected error: nobody should be left looking at "Publishing" for ever.</summary>
    private async Task GiveBackAsync(Guid postId, Guid userId, bool isStory)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var sp = scope.ServiceProvider;
            sp.GetRequiredService<CurrentUser>().RunAs(userId);
            if (isStory) await sp.GetRequiredService<StoryPublisher>().RecoverAsync(postId, _stop.Token);
            else await sp.GetRequiredService<PostPublisher>().RecoverAsync(postId, sp.GetRequiredService<MetaGraphClient>(), sp.GetRequiredService<AccountStore>(), _stop.Token);
        }
        catch (Exception ex) { logger.LogError(ex, "Post {PostId} could not be put back after an error. It is looked at again when the app restarts.", postId); }
    }

    public Task StartAsync(CancellationToken ct)
    {
        _ = Task.Run(RecoverAllAsync, CancellationToken.None);
        return Task.CompletedTask;
    }

    private async Task RecoverAllAsync()
    {
        try
        {
            // Another copy of the server may still be sending them (IIS starts the new one first), so wait until it has stopped.
            while (!await turn.IsMineAsync(_stop.Token)) await Task.Delay(TimeSpan.FromSeconds(3), _stop.Token);

            List<(Guid Id, Guid UserId)> left, stories;
            using (var scope = scopes.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var rows = await db.Posts.Where(p => p.Status == PostStatus.Publishing).Select(p => new { p.Id, p.UserId }).ToListAsync(_stop.Token);
                left = rows.Select(r => (r.Id, r.UserId)).ToList();
                var cut = await db.Stories.Where(s => s.Status == PostStatus.Publishing).Select(s => new { s.Id, s.UserId }).ToListAsync(_stop.Token);
                stories = cut.Select(r => (r.Id, r.UserId)).ToList();
            }
            // What this copy has started sending in the meantime is not left over from anything.
            foreach (var (id, userId) in stories.Where(s => !_running.ContainsKey(s.Id)))
                Run(id, userId, (sp, ct) => sp.GetRequiredService<StoryPublisher>().RecoverAsync(id, ct), isStory: true);
            foreach (var (id, userId) in left.Where(p => !_running.ContainsKey(p.Id)))
                Run(id, userId, (sp, ct) => sp.GetRequiredService<PostPublisher>().RecoverAsync(id, sp.GetRequiredService<MetaGraphClient>(), sp.GetRequiredService<AccountStore>(), ct));

            // A copy that doesn't send scheduled posts must not keep the others from doing it.
            if (!options.Value.BackgroundEnabled) await turn.GiveBackAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Looking for interrupted posts failed.");
        }
    }

    public async Task StopAsync(CancellationToken ct)
    {
        await _stop.CancelAsync();
        try { await Task.WhenAll(_running.Values).WaitAsync(TimeSpan.FromSeconds(5), ct); }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException) { }
    }
}
