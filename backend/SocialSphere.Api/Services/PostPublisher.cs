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
    /// <summary>A video is being sent in the background. The post's status says when it is finished.</summary>
    Started,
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
///
/// Pictures go out while the person waits. A video can take minutes, so it is handed to <see cref="PublishJobs"/> and the
/// post is marked "Publishing" until it is done.
/// </summary>
public sealed partial class PostPublisher(
    AppDbContext db,
    CurrentUser current,
    PublishingService publisher,
    PublishLog log,
    MediaStore media,
    PublicImageLinks publicLinks,
    PostPublishLock locks,
    PublishJobs jobs,
    TimeProvider time,
    ILogger<PostPublisher> logger)
{
    /// <summary>
    /// "Publish now": the post goes out immediately, whatever its schedule says. <paramref name="confirmDemoText"/> is the
    /// person's explicit "I've read this text, post it live" for text the built-in sample writer produced. It applies to this
    /// one call. (A scheduled post remembers its own confirmation, given when the time was chosen: see <see cref="Post.LiveConfirmed"/>.)
    /// </summary>
    public async Task<PublishPostOutcome> PublishNowAsync(Guid postId, CancellationToken ct, bool confirmDemoText = false)
    {
        // A video that really has to be sent is started here and finished in the background.
        PublishPostOutcome? started = null;
        using (var gate = locks.TryEnter(postId))
        {
            if (gate is null) return new PublishPostOutcome(PublishPostStatus.Busy);
            var uid = current.Id;
            var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == postId && p.UserId == uid, ct);
            if (post is null) return new PublishPostOutcome(PublishPostStatus.NotFound);
            if (post.Status == PostStatus.Publishing) return new PublishPostOutcome(PublishPostStatus.Busy);

            var sendsVideo = PostGallery.HasVideo(post)
                && (post.Status is PostStatus.Draft or PostStatus.Scheduled)
                && !SampleText.OnlyPractice(post.IsSample, post.Source, confirmDemoText)
                && await publisher.IsLiveAsync(post.Platform, ct);
            if (sendsVideo)
            {
                var errors = Problems(post, uid);
                if (errors.Count > 0) return new PublishPostOutcome(PublishPostStatus.Invalid, Errors: errors);
                post.Status = PostStatus.Publishing;
                post.RemoteUploadId = null;
                await db.SaveChangesAsync(ct);
                started = new PublishPostOutcome(PublishPostStatus.Started, await ToDtoAsync(post, uid, ct));
            }
        }
        if (started is not null)
        {
            // Only now that the lock is free again: the background job takes it. The saved "Publishing" keeps everyone else out.
            jobs.Start(current.Id, postId, confirmDemoText);
            return started;
        }
        return await RunAsync(postId, now: true, confirmDemoText, background: false, ct);
    }

    /// <summary>Called by the background publisher when a scheduled post's time has come.</summary>
    public Task<PublishPostOutcome> PublishDueAsync(Guid postId, CancellationToken ct) => RunAsync(postId, now: false, confirmDemoText: false, background: true, ct);

    /// <summary>Called by <see cref="PublishJobs"/> to do the sending of a post that is already marked "Publishing".</summary>
    internal Task<PublishPostOutcome> SendMarkedAsync(Guid postId, bool confirmDemoText, CancellationToken ct) => RunAsync(postId, now: true, confirmDemoText, background: true, ct, marked: true);

    private async Task<PublishPostOutcome> RunAsync(Guid postId, bool now, bool confirmDemoText, bool background, CancellationToken ct, bool marked = false)
    {
        // One publish per post at a time, so a click on "Publish now" can't double-post a post the scheduler is sending.
        using var gate = locks.TryEnter(postId);
        if (gate is null) return new PublishPostOutcome(PublishPostStatus.Busy);

        var uid = current.Id;
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == postId && p.UserId == uid, ct);
        if (post is null) return new PublishPostOutcome(PublishPostStatus.NotFound);
        if (post.Status is PostStatus.Published or PostStatus.PublishedSimulated)
            return new PublishPostOutcome(PublishPostStatus.AlreadyPublished);
        if (post.Status == PostStatus.Publishing && !marked) return new PublishPostOutcome(PublishPostStatus.Busy);

        // Nobody is there to ask when a scheduled post's time comes, so it goes by what was said when the time was chosen.
        if (!now) confirmDemoText = post.LiveConfirmed;

        // Where the post goes back to if this doesn't work out.
        var before = post.ScheduledAtUtc is not null && post.ScheduledTimeZone is not null ? PostStatus.Scheduled : PostStatus.Draft;

        var errors = Problems(post, uid);
        if (errors.Count > 0)
        {
            if (background)
            {
                // Nobody is watching a background publish, so record why it didn't go out and hand the post back.
                var why = string.Join(" ", errors.Values.SelectMany(v => v));
                var failed = await log.AddAsync(Failure(post, now ? $"The post couldn't be published: {why}" : $"The scheduled post couldn't be published: {why}", confirmDemoText), post.Id, ct);
                await ReturnToDraftAsync(post, ct);
                return new PublishPostOutcome(PublishPostStatus.Done, await ToDtoAsync(post, uid, ct), failed);
            }
            return new PublishPostOutcome(PublishPostStatus.Invalid, Errors: errors);
        }

        var request = BuildRequest(post, uid, confirmDemoText);
        request.Scheduled = !now;

        // A long send is written down before it starts, so a restart in the middle can't lose or repeat it.
        var following = false;
        if (!marked && request.HasVideo && !request.IsDemoContent && await publisher.IsLiveAsync(post.Platform, ct))
        {
            post.Status = PostStatus.Publishing;
            post.RemoteUploadId = null;
            await db.SaveChangesAsync(ct);
            jobs.Follow(post.Id);
            following = true;
        }

        try
        {
            var result = await publisher.PublishAsync(request, ct, HooksFor(post, ct));
            await SettleAsync(post, result, now, before, ct);
            return new PublishPostOutcome(PublishPostStatus.Done, await ToDtoAsync(post, uid, ct), result);
        }
        finally
        {
            if (following) jobs.Unfollow(post.Id);
        }
    }

    private SendHooks HooksFor(Post post, CancellationToken ct) => new(
        (stage, percent) => jobs.Report(post.Id, stage, percent),
        async uploadId =>
        {
            // Only a background send is worth remembering; a picture post is over in a second or two.
            if (post.Status != PostStatus.Publishing || post.RemoteUploadId == uploadId) return;
            post.RemoteUploadId = uploadId.Length <= 120 ? uploadId : null;
            await db.SaveChangesAsync(ct);
        });

    /// <summary>Writes the outcome of a publish onto the post.</summary>
    private async Task SettleAsync(Post post, PublishResultDto result, bool now, PostStatus before, CancellationToken ct)
    {
        if (result.Success)
        {
            var at = time.GetUtcNow().UtcDateTime;
            post.Status = result.Simulated ? PostStatus.PublishedSimulated : PostStatus.Published;
            post.PublishedAtUtc = at;
            post.RemoteUploadId = null;
            if (!result.Simulated)
            {
                post.ExternalId = result.PostId is { Length: <= 120 } id ? id : null;
                post.Permalink = result.PermalinkHint is { Length: <= 500 } link ? link : null;
                post.EditedLiveAtUtc = null;
                post.RemovedLiveAtUtc = null;
            }
            if (now || post.ScheduledAtUtc is null)
            {
                // Show it on the calendar on the day it really went out.
                post.ScheduledAtUtc = at;
                post.ScheduledTimeZone = await UserZoneIdAsync(post.UserId, ct);
            }
        }
        else if (result.Unsure)
        {
            // It may be live. Take it off the schedule so nothing sends it a second time without a person looking.
            post.Status = PostStatus.Draft;
            post.ScheduledAtUtc = null;
            post.ScheduledTimeZone = null;
            post.RemoteUploadId = null;
        }
        else if (post.Status == PostStatus.Publishing)
        {
            post.Status = before;
            post.RemoteUploadId = null;
        }
        else return;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (result.Success)
        {
            // The post is already out. Say so loudly: scheduling it again would post it twice.
            logger.LogError(ex, "Post {PostId} was published ({Mode}) but its status could not be saved.", post.Id, result.Mode);
            throw;
        }
    }

    /// <summary>
    /// A post that was being sent when the app stopped. Meta is asked what became of it: if it went live it is marked published,
    /// if Instagram had it ready it is finished now, and otherwise it becomes a draft again with a note. It is never simply sent again.
    /// </summary>
    internal async Task RecoverAsync(Guid postId, MetaGraphClient graph, AccountStore accounts, CancellationToken ct)
    {
        using var gate = locks.TryEnter(postId);
        if (gate is null) return;
        var uid = current.Id;
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == postId && p.UserId == uid && p.Status == PostStatus.Publishing, ct);
        if (post is null) return;

        var account = await accounts.GetAsync(post.Platform, ct);
        var token = account is null ? null : accounts.UnprotectToken(account);
        var fate = post.RemoteUploadId is null ? MetaGraphClient.UploadFate.NotPublished
            : token is null ? MetaGraphClient.UploadFate.Unknown // something was sent, and there is no way to ask what became of it
            : await graph.FateOfUploadAsync(post.Platform, post.RemoteUploadId, token, ct);
        logger.LogInformation("Post {PostId} was being sent to {Platform} when the app stopped. Outcome: {Fate}.", post.Id, post.Platform, fate);

        if (fate == MetaGraphClient.UploadFate.Ready)
        {
            jobs.Report(post.Id, "processing", null);
            var request = BuildRequest(post, uid, confirmDemoText: true);
            var result = await publisher.FinishInterruptedAsync(request, post.RemoteUploadId!, ct, HooksFor(post, ct));
            await SettleAsync(post, result, now: true, PostStatus.Draft, ct);
            if (!result.Success) await ReturnToDraftAsync(post, ct);
            return;
        }

        if (fate == MetaGraphClient.UploadFate.Published)
        {
            // Facebook keeps the upload's ID as the video's ID. Instagram gives the post a new one, so look for it among the newest posts.
            string? id = post.RemoteUploadId, link = $"https://www.facebook.com/{post.RemoteUploadId}";
            if (post.Platform == SocialPlatform.Instagram)
                (id, link) = await graph.FindInstagramPostAsync(account!.AccountId, PostText.Compose(post.Hook, post.Caption, post.CallToAction, post.Hashtags), token!, ct);
            var done = await log.AddAsync(new PublishResultDto(Guid.NewGuid(), post.Platform, PublishMode.Live, true, false, id, link,
                $"Published on {post.Platform}. SocialSphere was restarted while it was being sent.", [], Preview(post), false, time.GetUtcNow()), post.Id, ct);
            await SettleAsync(post, done, now: true, PostStatus.Draft, ct);
            return;
        }

        await log.AddAsync(Failure(post, fate == MetaGraphClient.UploadFate.Unknown
            ? $"SocialSphere was restarted while this was being sent, and we couldn't check what happened. Look on {post.Platform} before you publish it again."
            : "SocialSphere was restarted before this was sent. Nothing was posted. You can publish it again.", confirmed: true), post.Id, ct);
        await ReturnToDraftAsync(post, ct);
    }

    /// <summary>Takes a scheduled post off the schedule after it kept failing, so it stops being retried.</summary>
    public async Task<PublishPostOutcome> GiveUpAsync(Guid postId, int attempts, CancellationToken ct)
    {
        var uid = current.Id;
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == postId && p.UserId == uid && p.Status == PostStatus.Scheduled, ct);
        if (post is null) return new PublishPostOutcome(PublishPostStatus.NotFound);

        var note = await log.AddAsync(Failure(post,
            $"Publishing failed {attempts} times, so the post was taken off the schedule and is a draft again. Check the messages above, fix the cause, then schedule it again or use Publish now.", post.LiveConfirmed), post.Id, ct);
        await ReturnToDraftAsync(post, ct);
        return new PublishPostOutcome(PublishPostStatus.Done, await ToDtoAsync(post, uid, ct), note);
    }

    // ------------------------------------------------------------------ helpers

    private async Task ReturnToDraftAsync(Post post, CancellationToken ct)
    {
        post.Status = PostStatus.Draft;
        post.ScheduledAtUtc = null;
        post.ScheduledTimeZone = null;
        post.RemoteUploadId = null;
        await db.SaveChangesAsync(ct);
    }

    private static string Preview(Post post)
    {
        var text = PostText.Compose(post.Hook, post.Caption, post.CallToAction, post.Hashtags);
        return text.Length > 140 ? text[..140] + "…" : text;
    }

    private PublishResultDto Failure(Post post, string message, bool confirmed) =>
        new(Guid.NewGuid(), post.Platform, PublishMode.Simulated, false, false, null, null, message, [], Preview(post),
            SampleText.OnlyPractice(post.IsSample, post.Source, confirmed), time.GetUtcNow());

    /// <summary>The same checks scheduling makes, plus a check that every file is still on disk (a missing one would be dropped silently).</summary>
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
        if (PostGallery.Read(post.GalleryJson).Any(m => !media.Exists(uid, m.Name)))
            errors["more"] = ["One of this post's pictures isn't available any more. Open the post and add it again."];
        return errors;
    }

    private PublishRequest BuildRequest(Post post, Guid uid, bool confirmDemoText)
    {
        var request = new PublishRequest
        {
            Platform = post.Platform,
            Text = PostText.Compose(post.Hook, post.Caption, post.CallToAction, post.Hashtags),
            IsDemoContent = SampleText.OnlyPractice(post.IsSample, post.Source, confirmDemoText),
            WhyDemo = SampleText.WhyNotSent(post.IsSample, post.Source, "post"),
            PostId = post.Id,
            FirstComment = post.FirstComment,
            Collaborators = post.Platform == SocialPlatform.Instagram ? post.Collaborators : [],
            CommentsOff = post.CommentsOff,
            ReelOnly = post.ReelOnly,
            Items = ItemsOf(post, uid),
        };
        request.Link = FirstUrl(request.Text);
        return request;
    }

    /// <summary>The post's pictures and videos in order, each with what Meta needs: its file, its size and (for Instagram) a short-lived link.</summary>
    private List<SendItem> ItemsOf(Post post, Guid uid)
    {
        var items = new List<SendItem>();
        if (MediaStore.IsVideoName(post.VideoPath) && media.Exists(uid, post.VideoPath!))
            items.Add(Item(uid, post.Platform, post.VideoPath!, null, post.ImagePath));
        else if (MediaStore.IsImageName(post.ImagePath) && media.Exists(uid, post.ImagePath!))
            items.Add(Item(uid, post.Platform, post.ImagePath!, post.ImageAltText, null));
        foreach (var m in PostGallery.Read(post.GalleryJson))
            if (media.Exists(uid, m.Name)) items.Add(Item(uid, post.Platform, m.Name, m.Alt, m.Cover));
        return items;
    }

    private SendItem Item(Guid uid, SocialPlatform platform, string name, string? alt, string? cover) =>
        SendItems.From(media, publicLinks, uid, name, alt, cover, needsLink: platform == SocialPlatform.Instagram);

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

/// <summary>Turns a stored file into something that can be sent, reading its size and format from the file itself.</summary>
public static class SendItems
{
    public static SendItem From(MediaStore media, PublicImageLinks links, Guid uid, string name, string? alt, string? cover, bool needsLink)
    {
        var path = media.PathFor(uid, name);
        var link = needsLink ? links.Create(uid, name) : null;
        if (MediaStore.IsVideoName(name))
        {
            VideoInfo? v = null;
            try { using var s = File.OpenRead(path); v = VideoInspector.Inspect(s).Info; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            var hasCover = MediaStore.IsImageName(cover) && media.Exists(uid, cover!);
            return new SendItem(true, path, MediaStore.ContentTypeFor(name), link)
            {
                Width = v?.Width ?? 0, Height = v?.Height ?? 0, Seconds = v?.DurationSeconds, Codec = v?.Codec,
                CoverPath = hasCover && cover!.EndsWith(".jpg", StringComparison.Ordinal) ? media.PathFor(uid, cover) : null,
                CoverUrl = hasCover && needsLink && cover!.EndsWith(".jpg", StringComparison.Ordinal) ? links.Create(uid, cover) : null,
            };
        }

        ImageInfo? p = null;
        try { p = ImageInspector.Inspect(File.ReadAllBytes(path)).Info; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return new SendItem(false, path, MediaStore.ContentTypeFor(name), link) { Alt = alt, Width = p?.Width ?? 0, Height = p?.Height ?? 0 };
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
