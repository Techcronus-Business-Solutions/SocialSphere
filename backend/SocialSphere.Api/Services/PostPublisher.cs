using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Controllers;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Infrastructure;
using SocialSphere.Api.Models;
using SocialSphere.Api.Persistence;
using SocialSphere.Api.Services.Media;
using SocialSphere.Api.Services.Studio;

namespace SocialSphere.Api.Services;

public enum PublishPostStatus
{
    /// <summary>The publish ran. Look at the result: it may be a success (live or simulated) or a failure.</summary>
    Done,
    NotFound,
    AlreadyPublished,
    /// <summary>Another publish of the same post is running right now.</summary>
    Busy,
    /// <summary>The post can't be published as it stands (empty, too long, missing picture). Nothing was sent.</summary>
    Invalid,
}

public sealed record PublishPostOutcome(
    PublishPostStatus Status,
    PostDto? Post = null,
    PublishResultDto? Result = null,
    IReadOnlyDictionary<string, string[]>? Errors = null);

/// <summary>
/// Publishes a saved post and keeps the post in step with what happened: a live or simulated success marks it
/// Published (or PublishedSimulated), a failure leaves it exactly as it was. The same code serves the "Publish now"
/// button and the background publisher, so both follow the same rules (live gate, demo content, plan).
/// </summary>
public sealed partial class PostPublisher(
    AppDbContext db,
    CurrentUser current,
    PublishingService publisher,
    PublishLog log,
    MediaStore media,
    PublicImageLinks publicLinks,
    PostPublishLock locks,
    TimeProvider time,
    ILogger<PostPublisher> logger)
{
    /// <summary>
    /// "Publish now": the post goes out immediately, whatever its schedule says. <paramref name="confirmDemoText"/> is the
    /// person's explicit "I've read this text, post it live" for text the built-in demo writer produced. It only ever
    /// applies to this one call, never to the sample data, and never to a scheduled publish.
    /// </summary>
    public Task<PublishPostOutcome> PublishNowAsync(Guid postId, CancellationToken ct, bool confirmDemoText = false) =>
        RunAsync(postId, now: true, confirmDemoText, ct);

    /// <summary>Called by the background publisher when a scheduled post's time has come.</summary>
    public Task<PublishPostOutcome> PublishDueAsync(Guid postId, CancellationToken ct) => RunAsync(postId, now: false, confirmDemoText: false, ct);

    private async Task<PublishPostOutcome> RunAsync(Guid postId, bool now, bool confirmDemoText, CancellationToken ct)
    {
        // One publish per post at a time, so a click on "Publish now" can't double-post a post the scheduler is sending.
        using var gate = locks.TryEnter(postId);
        if (gate is null) return new PublishPostOutcome(PublishPostStatus.Busy);

        var uid = current.Id;
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == postId && p.UserId == uid, ct);
        if (post is null) return new PublishPostOutcome(PublishPostStatus.NotFound);
        if (post.Status is PostStatus.Published or PostStatus.PublishedSimulated)
            return new PublishPostOutcome(PublishPostStatus.AlreadyPublished);

        var errors = Problems(post, uid);
        if (errors.Count > 0)
        {
            if (!now)
            {
                // Nobody is watching a scheduled publish, so record why it didn't go out and hand the post back.
                var why = string.Join(" ", errors.Values.SelectMany(v => v));
                var failed = await log.AddAsync(Failure(post, $"The scheduled post couldn't be published: {why}"), post.Id, ct);
                await ReturnToDraftAsync(post, ct);
                return new PublishPostOutcome(PublishPostStatus.Done, await ToDtoAsync(post, uid, ct), failed);
            }
            return new PublishPostOutcome(PublishPostStatus.Invalid, Errors: errors);
        }

        var request = BuildRequest(post, uid, confirmDemoText);
        var result = await publisher.PublishAsync(request, ct);

        if (result.Success)
        {
            var at = time.GetUtcNow().UtcDateTime;
            post.Status = result.Simulated ? PostStatus.PublishedSimulated : PostStatus.Published;
            post.PublishedAtUtc = at;
            if (now || post.ScheduledAtUtc is null)
            {
                // Show it on the calendar on the day it really went out.
                post.ScheduledAtUtc = at;
                post.ScheduledTimeZone = await UserZoneIdAsync(uid, ct);
            }
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (Exception ex)
            {
                // The post is already out. Say so loudly: scheduling it again would post it twice.
                logger.LogError(ex, "Post {PostId} was published ({Mode}) but its status could not be saved.", post.Id, result.Mode);
                throw;
            }
        }

        return new PublishPostOutcome(PublishPostStatus.Done, await ToDtoAsync(post, uid, ct), result);
    }

    /// <summary>Takes a scheduled post off the schedule after it kept failing, so it stops being retried.</summary>
    public async Task<PublishPostOutcome> GiveUpAsync(Guid postId, int attempts, CancellationToken ct)
    {
        var uid = current.Id;
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == postId && p.UserId == uid && p.Status == PostStatus.Scheduled, ct);
        if (post is null) return new PublishPostOutcome(PublishPostStatus.NotFound);

        var note = await log.AddAsync(Failure(post,
            $"Publishing failed {attempts} times, so the post was taken off the schedule and is a draft again. Check the messages above, fix the cause, then schedule it again or use Publish now."), post.Id, ct);
        await ReturnToDraftAsync(post, ct);
        return new PublishPostOutcome(PublishPostStatus.Done, await ToDtoAsync(post, uid, ct), note);
    }

    // ------------------------------------------------------------------ helpers

    private async Task ReturnToDraftAsync(Post post, CancellationToken ct)
    {
        post.Status = PostStatus.Draft;
        post.ScheduledAtUtc = null;
        post.ScheduledTimeZone = null;
        await db.SaveChangesAsync(ct);
    }

    private PublishResultDto Failure(Post post, string message)
    {
        var text = PostText.Compose(post.Hook, post.Caption, post.CallToAction, post.Hashtags);
        return new PublishResultDto(Guid.NewGuid(), post.Platform, PublishMode.Simulated, false, false, null, null, message, [],
            text.Length > 140 ? text[..140] + "…" : text, IsDemoContent(post), time.GetUtcNow());
    }

    /// <summary>The same checks scheduling makes, plus a check that the picture is still on disk (a missing one would be dropped silently).</summary>
    private Dictionary<string, string[]> Problems(Post post, Guid uid)
    {
        var errors = new Dictionary<string, string[]>();
        var full = PostText.Compose(post.Hook, post.Caption, post.CallToAction, post.Hashtags);
        if (full.Length == 0) errors["caption"] = ["The post is empty. Write a caption first."];
        var limits = PlatformRules.ValidateText(post.Platform, full);
        if (limits.Count > 0) errors["text"] = [.. limits];

        var hasImage = MediaStore.IsImageName(post.ImagePath) && media.Exists(uid, post.ImagePath!);
        if (post.Platform == SocialPlatform.Instagram && !hasImage)
            errors["imageName"] = ["Instagram posts need an image. Add one in the composer first."];
        else if (post.ImagePath is not null && !hasImage)
            errors["imageName"] = ["This post's picture isn't available any more. Upload it again in the composer."];
        if (post.VideoPath is not null && !(MediaStore.IsVideoName(post.VideoPath) && media.Exists(uid, post.VideoPath)))
            errors["videoName"] = ["The video isn't available any more. Upload it again in the composer."];
        return errors;
    }

    /// <summary>Text the built-in demo writer produced, and the sample posts, are labeled demo content and are never sent live.</summary>
    private static bool IsDemoContent(Post post) => post.IsSample || post.Source is ContentSource.DemoFallback or ContentSource.Seed;

    /// <summary>
    /// Text from the built-in demo writer is the person's own brief run through a template, so they may confirm it for one
    /// "Publish now". The sample posts (seed data nobody wrote) can never be confirmed.
    /// </summary>
    private static bool ConfirmedByPerson(Post post, bool confirmDemoText) =>
        confirmDemoText && !post.IsSample && post.Source == ContentSource.DemoFallback;

    private PublishRequest BuildRequest(Post post, Guid uid, bool confirmDemoText)
    {
        var request = new PublishRequest
        {
            Platform = post.Platform,
            Text = PostText.Compose(post.Hook, post.Caption, post.CallToAction, post.Hashtags),
            IsDemoContent = IsDemoContent(post) && !ConfirmedByPerson(post, confirmDemoText),
            PostId = post.Id,
            HasVideo = post.VideoPath is not null,
        };
        request.Link = FirstUrl(request.Text);
        if (MediaStore.IsImageName(post.ImagePath) && media.Exists(uid, post.ImagePath!))
        {
            request.LocalImage = new LocalImage(media.PathFor(uid, post.ImagePath!), MediaStore.ContentTypeFor(post.ImagePath!));
            // Instagram downloads the picture itself, so it gets a short-lived public link to just this one picture
            // (null when no public address is set, which the publish then explains). Facebook gets the file's bytes instead.
            if (post.Platform == SocialPlatform.Instagram)
                request.ImageUrl = publicLinks.Create(uid, post.ImagePath!);
        }
        return request;
    }

    /// <summary>The first web address in the text, without trailing punctuation. The Facebook preview card is built from it.</summary>
    internal static string? FirstUrl(string text)
    {
        var m = UrlPattern().Match(text);
        if (!m.Success) return null;
        var url = m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '}', '\'', '"');
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && url.Length <= 500 ? url : null;
    }

    [GeneratedRegex(@"https?://[^\s]+", RegexOptions.CultureInvariant)]
    private static partial Regex UrlPattern();

    private async Task<string> UserZoneIdAsync(Guid uid, CancellationToken ct)
    {
        var name = await db.Users.Where(u => u.Id == uid).Select(u => u.TimeZone).FirstOrDefaultAsync(ct);
        var zone = TimeZones.Find(name ?? "UTC");
        return zone is null ? "UTC" : TimeZones.IanaId(zone);
    }

    private async Task<PostDto> ToDtoAsync(Post post, Guid uid, CancellationToken ct)
    {
        var names = (await db.Campaigns.Where(c => c.UserId == uid).Select(c => new { c.Id, c.Name }).ToListAsync(ct))
            .ToDictionary(c => c.Id, c => c.Name);
        return PostsController.ToDto(post, names);
    }
}

/// <summary>Remembers which posts are being published right now, so a post can't be sent twice at once.</summary>
public sealed class PostPublishLock
{
    private readonly ConcurrentDictionary<Guid, byte> _busy = new();

    public IDisposable? TryEnter(Guid postId) => _busy.TryAdd(postId, 0) ? new Releaser(this, postId) : null;

    private sealed class Releaser(PostPublishLock owner, Guid id) : IDisposable
    {
        public void Dispose() => owner._busy.TryRemove(id, out _);
    }
}

/// <summary>Stops a double click (or a script) from sending a burst of test posts to a real Page.</summary>
public sealed class TestPostThrottle(TimeProvider time)
{
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _last = new();

    /// <summary>0 when a test post may go ahead (and counts it), otherwise the seconds to wait.</summary>
    public int TryUse(Guid userId, int cooldownSeconds = 15)
    {
        var now = time.GetUtcNow();
        while (true)
        {
            if (!_last.TryGetValue(userId, out var last))
            {
                if (_last.TryAdd(userId, now)) return 0;
                continue;
            }
            var wait = (int)Math.Ceiling((last.AddSeconds(cooldownSeconds) - now).TotalSeconds);
            if (wait > 0) return wait;
            if (_last.TryUpdate(userId, now, last)) return 0;
        }
    }
}
