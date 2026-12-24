using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Infrastructure;
using SocialSphere.Api.Models;
using SocialSphere.Api.Persistence;
using SocialSphere.Api.Services;
using SocialSphere.Api.Services.Media;
using SocialSphere.Api.Services.Plans;
using SocialSphere.Api.Services.Scheduling;
using SocialSphere.Api.Services.Studio;

namespace SocialSphere.Api.Controllers;

/// <summary>
/// Drafts and scheduled posts. Every query is limited to the signed-in user's own posts, and asking for someone
/// else's post looks exactly like asking for one that does not exist.
/// </summary>
[ApiController]
[Route("api/posts")]
public sealed class PostsController(AppDbContext db, CurrentUser current, MediaStore media, MediaUsage usage, PlanService plans, AccountStatusService accountStatus, PublicImageLinks links, TimeProvider time) : ControllerBase
{
    private const int MaxHashtags = 30;
    private const int MaxCalendarDays = 100;
    private const int MaxCalendarItems = 500;
    private const int MaxCalendarDrafts = 50;

    [HttpGet]
    public async Task<IReadOnlyList<PostDto>> List(
        [FromQuery] PostStatus? status, [FromQuery] Guid? campaignId, [FromQuery] SocialPlatform? platform, CancellationToken ct)
    {
        var uid = current.Id;
        var query = db.Posts.Where(p => p.UserId == uid);
        if (status is { } s) query = query.Where(p => p.Status == s);
        if (campaignId is { } c) query = query.Where(p => p.CampaignId == c);
        if (platform is { } pl) query = query.Where(p => p.Platform == pl);

        var rows = await query.OrderByDescending(p => p.UpdatedAtUtc).Take(200).ToListAsync(ct);
        var names = await CampaignNamesAsync(uid, ct);
        return rows.Select(p => ToDto(p, names)).ToList();
    }

    /// <summary>
    /// Scheduled and published posts on the days <paramref name="from"/> to <paramref name="to"/> (inclusive, as
    /// yyyy-MM-dd), where a day starts and ends in <paramref name="timeZone"/>. Also returns drafts that have no date yet.
    /// </summary>
    [HttpGet("calendar")]
    public async Task<ActionResult<CalendarDto>> Calendar(
        [FromQuery] string from, [FromQuery] string to, [FromQuery] string timeZone, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (!DateOnly.TryParseExact(from, "yyyy-MM-dd", out var fromDay)) errors["from"] = ["Use a date like 2026-12-01."];
        if (!DateOnly.TryParseExact(to, "yyyy-MM-dd", out var toDay)) errors["to"] = ["Use a date like 2026-12-31."];
        var zone = TimeZones.Find(timeZone);
        if (zone is null) errors["timeZone"] = ["Choose a valid time zone, for example Asia/Kolkata."];
        if (errors.Count == 0 && toDay < fromDay) errors["to"] = ["The end date can't be before the start date."];
        if (errors.Count == 0 && toDay.DayNumber - fromDay.DayNumber >= MaxCalendarDays) errors["to"] = [$"Ask for at most {MaxCalendarDays} days at a time."];
        if (errors.Count > 0) return ValidationProblem(new ValidationProblemDetails(errors));

        // Start of the first day and start of the day after the last one, in the zone the calendar is shown in.
        var fromUtc = TimeZones.ToUtc(fromDay, TimeOnly.MinValue, zone!);
        var toUtc = TimeZones.ToUtc(toDay.AddDays(1), TimeOnly.MinValue, zone!);

        var uid = current.Id;
        var rows = await db.Posts
            .Where(p => p.UserId == uid && p.ScheduledAtUtc != null && p.ScheduledAtUtc >= fromUtc && p.ScheduledAtUtc < toUtc)
            .OrderBy(p => p.ScheduledAtUtc)
            .Take(MaxCalendarItems)
            .ToListAsync(ct);
        var drafts = await db.Posts
            .Where(p => p.UserId == uid && p.Status == PostStatus.Draft)
            .OrderByDescending(p => p.UpdatedAtUtc)
            .Take(MaxCalendarDrafts)
            .ToListAsync(ct);

        var stories = await db.Stories
            .Where(s => s.UserId == uid && s.ScheduledAtUtc != null && s.ScheduledAtUtc >= fromUtc && s.ScheduledAtUtc < toUtc && s.Status != PostStatus.Draft)
            .OrderBy(s => s.ScheduledAtUtc)
            .Take(MaxCalendarItems)
            .ToListAsync(ct);

        var names = await CampaignNamesAsync(uid, ct);
        return new CalendarDto(
            TimeZones.IanaId(zone!), fromDay.ToString("yyyy-MM-dd"), toDay.ToString("yyyy-MM-dd"),
            rows.Select(p => ToDto(p, names)).ToList(),
            drafts.Select(p => ToDto(p, names)).ToList(),
            stories.Select(StoriesController.OnCalendar).ToList());
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<PostDto>> Get(Guid id, CancellationToken ct)
    {
        var uid = current.Id;
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == uid, ct);
        return post is null ? NotFoundPost() : await OneAsync(post, uid, ct);
    }

    /// <summary>
    /// Saves a new draft. A new post is always a draft: scheduling comes later. With BothChannels a second draft with the same
    /// content is made for the other channel, and the two stay linked.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<PostDto>> Create(PostRequest req, CancellationToken ct)
    {
        var uid = current.Id;
        if (await Validate(req, uid, ct, alsoFor: req.BothChannels ? Other(req.Platform) : null) is { } invalid) return invalid;
        var room = await plans.CheckCanAddPostAsync(ct, req.BothChannels ? 2 : 1);
        if (!room.Ok) return this.PlanLimited(room);

        var post = new Post
        {
            Id = Guid.NewGuid(),
            UserId = uid,
            Status = PostStatus.Draft,
            Source = req.Source is ContentSource.OpenAI or ContentSource.DemoFallback ? req.Source.Value : ContentSource.Manual
        };
        Apply(post, req);
        db.Posts.Add(post);
        if (req.BothChannels) db.Posts.Add(MakePair(post));
        await db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(Get), new { id = post.Id }, await OneAsync(post, uid, ct));
    }

    /// <summary>Makes a version of a saved post for the other channel, with the same content, and links the two.</summary>
    [HttpPost("{id:guid}/pair")]
    public async Task<ActionResult<PostDto>> AddPair(Guid id, CancellationToken ct)
    {
        var uid = current.Id;
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == uid, ct);
        if (post is null) return NotFoundPost();
        if (await PairOfAsync(post, uid, ct) is not null)
            return Problem(title: $"This post already has a version for {Other(post.Platform)}.", statusCode: StatusCodes.Status409Conflict);
        var room = await plans.CheckCanAddPostAsync(ct);
        if (!room.Ok) return this.PlanLimited(room);

        db.Posts.Add(MakePair(post));
        await db.SaveChangesAsync(ct);
        return await OneAsync(post, uid, ct);
    }

    /// <summary>Separates the two versions of a post. Both are kept; from now on each one is edited and sent on its own.</summary>
    [HttpDelete("{id:guid}/pair")]
    public async Task<ActionResult<PostDto>> RemovePair(Guid id, CancellationToken ct)
    {
        var uid = current.Id;
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == uid, ct);
        if (post is null) return NotFoundPost();
        if (await PairOfAsync(post, uid, ct) is { } other) other.PairId = null;
        post.PairId = null;
        await db.SaveChangesAsync(ct);
        return await OneAsync(post, uid, ct);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<PostDto>> Update(Guid id, PostRequest req, CancellationToken ct)
    {
        var uid = current.Id;
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == uid, ct);
        if (post is null) return NotFoundPost();
        if (IsPublished(post)) return Locked();
        if (post.Status == PostStatus.Publishing) return Sending();

        var other = await PairOfAsync(post, uid, ct);
        if (other is not null && other.Platform == req.Platform)
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]>
                { ["platform"] = [$"This post already has a version for {req.Platform}. Separate the two first to change its channel."] }));
        var both = req.ApplyToPair && other is not null && IsOpen(other);
        if (await Validate(req, uid, ct, alsoFor: both ? other!.Platform : null) is { } invalid) return invalid;

        // A scheduled Instagram post must keep its picture (a video's cover counts); unschedule it first to remove it.
        var needsPicture = (post.Status == PostStatus.Scheduled && req.Platform == SocialPlatform.Instagram)
                           || (both && other!.Status == PostStatus.Scheduled && other.Platform == SocialPlatform.Instagram);
        if (needsPicture && req.ImageName is null)
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]>
                { ["imageName"] = ["This post is scheduled, and Instagram posts need an image. Unschedule it first to remove the image."] }));

        var before = PostGallery.FilesOf(post).Concat(both ? PostGallery.FilesOf(other!) : []).ToHashSet();
        var words = SampleText.Words(post);
        Apply(post, req);
        SampleText.NoteRewrite(post, words, req.Source);
        if (both)
        {
            CopyContent(post, other!);
            // The same words, so written by the same hand.
            other!.Source = post.Source;
            other.IsSample = post.IsSample;
            other.LiveConfirmed |= post.LiveConfirmed;
        }
        await db.SaveChangesAsync(ct);
        await usage.ForgetUnusedAsync(uid, before.Except(PostGallery.FilesOf(post)), ct);
        return await OneAsync(post, uid, ct);
    }

    /// <summary>
    /// Schedules a draft, or moves an already scheduled post to a new time. The time is given as the clock reading in
    /// a named time zone and is stored exactly that way, so it is always shown back in the zone it was chosen in.
    /// Text from the sample writer goes live at that time only when the person confirms it here (<c>ConfirmDemoText</c>).
    /// </summary>
    [HttpPost("{id:guid}/schedule")]
    public async Task<ActionResult<PostDto>> Schedule(Guid id, ScheduleRequest req, CancellationToken ct)
    {
        var uid = current.Id;
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == uid, ct);
        if (post is null) return NotFoundPost();
        if (IsPublished(post))
            return Problem(title: "Published posts can't be scheduled. Duplicate it to start a new draft.", statusCode: StatusCodes.Status409Conflict);
        if (post.Status == PostStatus.Publishing) return Sending();

        var errors = new Dictionary<string, string[]>();
        var when = ScheduleCalculator.Resolve(req.ScheduledLocal, req.TimeZone, time.GetUtcNow());
        if (!when.Ok) errors[when.ErrorField!] = [when.Error!];

        // The post has to be publishable as it stands.
        var full = PostText.Compose(post.Hook, post.Caption, post.CallToAction, post.Hashtags);
        if (full.Length == 0)
            errors["caption"] = ["The post is empty. Write a caption first."];
        var limits = PlatformRules.ValidateText(post.Platform, full);
        if (limits.Count > 0)
            errors["text"] = [.. limits];
        if (post.Platform == SocialPlatform.Instagram && !(MediaStore.IsImageName(post.ImagePath) && media.Exists(uid, post.ImagePath!)))
            errors["imageName"] = [post.VideoPath is null
                ? "Instagram posts need an image. Add one in the composer, then schedule the post."
                : "Instagram posts with a video need a cover picture. Pick a cover frame in the composer, then schedule the post."];
        if (post.VideoPath is not null && !(MediaStore.IsVideoName(post.VideoPath) && media.Exists(uid, post.VideoPath)))
            errors["videoName"] = ["The video isn't available any more. Upload it again in the composer."];
        if (PostGallery.Read(post.GalleryJson).Any(m => !media.Exists(uid, m.Name)))
            errors["more"] = ["One of this post's pictures isn't available any more. Open the post and add it again."];
        var confirmed = req.ConfirmDemoText is { } yes ? yes && SampleText.CanConfirm(post.IsSample, post.Source) : post.LiveConfirmed;

        // On an account that posts live, a picture or video the channel won't take would wait for its time and then fail, so
        // say so now. (Sample text nobody confirmed isn't sent, so it can still be scheduled as a practice.)
        if (errors.Count == 0 && !SampleText.OnlyPractice(post.IsSample, post.Source, confirmed)
            && (await accountStatus.GetStatusAsync(post.Platform, ct)).PublishMode == PublishMode.Live
            && PostFit.Problem(post.Platform, SendItemsOf(post, uid)) is { } unfit)
            errors["media"] = [unfit.Message];
        if (errors.Count > 0) return ValidationProblem(new ValidationProblemDetails(errors));

        // The plan decides how far ahead, and how many posts, may be scheduled.
        var allowed = await plans.CheckCanScheduleAsync(post.Id, when.UtcAt!.Value, time.GetUtcNow(), ct);
        if (!allowed.Ok) return this.PlanLimited(allowed);

        post.Status = PostStatus.Scheduled;
        post.ScheduledAtUtc = when.UtcAt;
        post.ScheduledTimeZone = when.ZoneId;
        post.LiveConfirmed = confirmed;
        await db.SaveChangesAsync(ct);
        return await OneAsync(post, uid, ct);
    }

    /// <summary>Takes a scheduled post off the calendar and turns it back into a draft.</summary>
    [HttpPost("{id:guid}/unschedule")]
    public async Task<ActionResult<PostDto>> Unschedule(Guid id, CancellationToken ct)
    {
        var uid = current.Id;
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == uid, ct);
        if (post is null) return NotFoundPost();
        if (IsPublished(post))
            return Problem(title: "Published posts can't be unscheduled.", statusCode: StatusCodes.Status409Conflict);
        if (post.Status == PostStatus.Publishing) return Sending();

        if (post.Status == PostStatus.Scheduled)
        {
            post.Status = PostStatus.Draft;
            post.ScheduledAtUtc = null;
            post.ScheduledTimeZone = null;
            await db.SaveChangesAsync(ct);
        }
        return await OneAsync(post, uid, ct);
    }

    /// <summary>Makes a new draft with the same text, for example to reuse a post that is already published.</summary>
    [HttpPost("{id:guid}/duplicate")]
    public async Task<ActionResult<PostDto>> Duplicate(Guid id, CancellationToken ct)
    {
        var uid = current.Id;
        var original = await db.Posts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == uid, ct);
        if (original is null) return NotFoundPost();
        var room = await plans.CheckCanAddPostAsync(ct);
        if (!room.Ok) return this.PlanLimited(room);

        var copy = new Post
        {
            Id = Guid.NewGuid(),
            UserId = uid,
            CampaignId = original.CampaignId,
            Platform = original.Platform,
            Hook = original.Hook,
            Caption = original.Caption,
            CallToAction = original.CallToAction,
            Hashtags = [.. original.Hashtags],
            ImagePath = original.ImagePath,
            VideoPath = original.VideoPath,
            ImageAltText = original.ImageAltText,
            GalleryJson = original.GalleryJson,
            FirstComment = original.FirstComment,
            Collaborators = [.. original.Collaborators],
            CommentsOff = original.CommentsOff,
            ReelOnly = original.ReelOnly,
            Status = PostStatus.Draft,
            Source = original.Source == ContentSource.Seed ? ContentSource.Manual : original.Source,
            IsSample = false
        };
        db.Posts.Add(copy);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(Get), new { id = copy.Id }, ToDto(copy, await CampaignNamesAsync(uid, ct)));
    }

    /// <summary>
    /// Deletes a post from SocialSphere. A post that is on Facebook or Instagram stays there, and can't be changed or deleted from
    /// here afterwards, so for that one the caller has to say it is meant (<c>keepLive=true</c>). Its entry in the publish log stays.
    /// </summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, [FromQuery] bool keepLive, CancellationToken ct)
    {
        var uid = current.Id;
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == uid, ct);
        if (post is null) return NotFoundPost();
        if (post.Status == PostStatus.Publishing) return Sending();
        if (post.Status == PostStatus.Published && post.RemovedLiveAtUtc is null && !keepLive)
            return Problem(title: $"This post is still on {post.Platform}. Delete it from {post.Platform} first, or choose to remove only the copy in SocialSphere.", statusCode: StatusCodes.Status409Conflict);

        var files = PostGallery.FilesOf(post).ToList();
        if (await PairOfAsync(post, uid, ct) is { } left) left.PairId = null;
        // The post keeps its place among the statistics, but there is nothing left here to open.
        foreach (var copy in await db.RemotePosts.Where(r => r.UserId == uid && r.PostId == id).ToListAsync(ct)) copy.PostId = null;
        db.AnalyticsRecords.RemoveRange(await db.AnalyticsRecords.Where(a => a.UserId == uid && a.PostId == id).ToListAsync(ct));
        db.Posts.Remove(post);
        await db.SaveChangesAsync(ct);
        await usage.ForgetUnusedAsync(uid, files, ct);
        return NoContent();
    }

    // ------------------------------------------------------------------ helpers

    private static bool IsPublished(Post p) => p.Status is PostStatus.PublishedSimulated or PostStatus.Published;

    private ObjectResult NotFoundPost() => Problem(title: "That post doesn't exist.", statusCode: StatusCodes.Status404NotFound);

    private ObjectResult Locked() =>
        Problem(title: "Published posts can't be edited. Duplicate it to start a new draft from the same text.", statusCode: StatusCodes.Status409Conflict);

    private ObjectResult Sending() =>
        Problem(title: "This post is being published right now. Wait until it is finished.", statusCode: StatusCodes.Status409Conflict);

    // ---------- the two versions of a post that goes to both channels ----------

    private static SocialPlatform Other(SocialPlatform p) => p == SocialPlatform.Instagram ? SocialPlatform.Facebook : SocialPlatform.Instagram;

    /// <summary>A post that can still be changed.</summary>
    private static bool IsOpen(Post p) => p.Status is PostStatus.Draft or PostStatus.Scheduled;

    private async Task<Post?> PairOfAsync(Post post, Guid uid, CancellationToken ct)
    {
        if (post.PairId is not { } pair) return null;
        var id = post.Id;
        return await db.Posts.FirstOrDefaultAsync(p => p.PairId == pair && p.Id != id && p.UserId == uid, ct);
    }

    /// <summary>A new draft for the other channel with the same content, linked to this one.</summary>
    private static Post MakePair(Post post)
    {
        post.PairId ??= Guid.NewGuid();
        var pair = new Post
        {
            Id = Guid.NewGuid(),
            UserId = post.UserId,
            Platform = Other(post.Platform),
            PairId = post.PairId,
            Status = PostStatus.Draft,
            Source = post.Source == ContentSource.Seed ? ContentSource.Manual : post.Source,
        };
        CopyContent(post, pair);
        return pair;
    }

    /// <summary>Everything people write or choose. Not the channel, the schedule or anything that happened after publishing.</summary>
    private static void CopyContent(Post from, Post to)
    {
        to.CampaignId = from.CampaignId;
        to.Hook = from.Hook;
        to.Caption = from.Caption;
        to.CallToAction = from.CallToAction;
        to.Hashtags = [.. from.Hashtags];
        to.ImagePath = from.ImagePath;
        to.ImageAltText = from.ImageAltText;
        to.VideoPath = from.VideoPath;
        to.GalleryJson = from.GalleryJson;
        to.FirstComment = from.FirstComment;
        to.Collaborators = [.. from.Collaborators];
        to.CommentsOff = from.CommentsOff;
        to.ReelOnly = from.ReelOnly;
    }

    private static bool SameContent(Post a, Post b) =>
        a.Hook == b.Hook && a.Caption == b.Caption && a.CallToAction == b.CallToAction && a.Hashtags.SequenceEqual(b.Hashtags)
        && a.ImagePath == b.ImagePath && a.VideoPath == b.VideoPath && a.GalleryJson == b.GalleryJson && a.ImageAltText == b.ImageAltText
        && a.FirstComment == b.FirstComment;

    /// <summary>One post as the composer needs it: with its campaign and its version for the other channel.</summary>
    private async Task<PostDto> OneAsync(Post post, Guid uid, CancellationToken ct)
    {
        var dto = ToDto(post, await CampaignNamesAsync(uid, ct));
        return await PairOfAsync(post, uid, ct) is { } other
            ? dto with { Pair = new PostPairDto(other.Id, other.Platform, other.Status, SameContent(post, other), other.Source, other.IsSample, other.LiveConfirmed) }
            : dto;
    }

    private List<SendItem> SendItemsOf(Post post, Guid uid)
    {
        var items = new List<SendItem>();
        if (post.VideoPath is not null) items.Add(SendItems.From(media, links, uid, post.VideoPath, null, post.ImagePath, needsLink: false));
        else if (post.ImagePath is not null) items.Add(SendItems.From(media, links, uid, post.ImagePath, null, null, needsLink: false));
        items.AddRange(PostGallery.Read(post.GalleryJson).Select(m => SendItems.From(media, links, uid, m.Name, null, m.Cover, needsLink: false)));
        return items;
    }

    private static void Apply(Post post, PostRequest req)
    {
        post.CampaignId = req.CampaignId;
        post.Platform = req.Platform;
        post.Hook = Blank(req.Hook);
        post.Caption = req.Caption.Trim();
        post.CallToAction = Blank(req.CallToAction);
        post.Hashtags = PostText.NormalizeHashtags(req.Hashtags, MaxHashtags);
        post.ImageAltText = Blank(req.ImageAltText);
        post.ImagePath = req.ImageName;
        post.VideoPath = req.VideoName;
        post.GalleryJson = PostGallery.Write(req.More);
        post.FirstComment = Blank(req.FirstComment);
        post.Collaborators = Usernames(req.Collaborators);
        post.CommentsOff = req.CommentsOff;
        post.ReelOnly = req.ReelOnly;
    }

    /// <summary>Instagram usernames as Instagram writes them: no @, no spaces, no repeats.</summary>
    private static List<string> Usernames(IEnumerable<string>? names) =>
        [.. (names ?? []).Select(n => n.Trim().TrimStart('@').ToLowerInvariant()).Where(n => n.Length > 0).Distinct()];

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Checks a post the way publishing will: not empty, within the platform limits, in a campaign the user owns.</summary>
    private async Task<ActionResult?> Validate(PostRequest req, Guid uid, CancellationToken ct, SocialPlatform? alsoFor = null)
    {
        var errors = new Dictionary<string, string[]>();
        var rawTags = PostText.NormalizeHashtags(req.Hashtags, MaxHashtags + 1);
        var full = PostText.Compose(Blank(req.Hook), req.Caption, Blank(req.CallToAction), rawTags);

        if (full.Length == 0)
            errors["caption"] = ["The post is empty. Write a caption first."];
        if (rawTags.Count > MaxHashtags)
            errors["hashtags"] = [$"Use at most {MaxHashtags} hashtags."];
        var limits = PlatformRules.ValidateText(req.Platform, full);
        if (limits.Count > 0)
            errors["text"] = [.. limits];
        else if (alsoFor is { } second && PlatformRules.ValidateText(second, full) is { Count: > 0 } secondLimits)
            errors["text"] = [.. secondLimits.Select(l => $"{l} Shorten it, or write a separate version for {second}.")];

        // The image must be one this user uploaded: other people's files look exactly like missing ones.
        if (req.ImageName is { } image && !media.Exists(uid, image))
            errors["imageName"] = ["That image isn't available any more. Upload it again."];
        if (req.VideoName is { } video && !media.Exists(uid, video))
            errors["videoName"] = ["That video isn't available any more. Upload it again."];
        // A video post needs a cover picture: it is what calendars, previews and Instagram's grid show.
        if (req.VideoName is not null && req.ImageName is null)
            errors["imageName"] = ["A post with a video needs a cover picture. Pick a frame from the video, or upload a picture."];

        if (req.More is { Count: > 0 } more)
        {
            if (req.ImageName is null) errors["more"] = ["Add the first picture before the others."];
            else if (more.Any(m => !media.Exists(uid, m.Name) || (m.Cover is not null && !media.Exists(uid, m.Cover))))
                errors["more"] = ["One of the pictures isn't available any more. Remove it and upload it again."];
            else if (more.Select(m => m.Name).Append(req.VideoName ?? req.ImageName).Distinct().Count() != more.Count + 1)
                errors["more"] = ["The same picture is in the post twice. Remove one of them."];
        }
        if (Usernames(req.Collaborators).Any(n => n.Length > 30 || n.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '_'))))
            errors["collaborators"] = ["Write collaborators as Instagram usernames, for example maplebean.coffee."];

        if (req.CampaignId is { } cid && !await db.Campaigns.AnyAsync(c => c.Id == cid && c.UserId == uid, ct))
            errors["campaignId"] = ["That campaign doesn't exist."];

        return errors.Count == 0 ? null : ValidationProblem(new ValidationProblemDetails(errors));
    }

    private async Task<Dictionary<Guid, string>> CampaignNamesAsync(Guid uid, CancellationToken ct) =>
        (await db.Campaigns.Where(c => c.UserId == uid).Select(c => new { c.Id, c.Name }).ToListAsync(ct))
            .ToDictionary(c => c.Id, c => c.Name);

    internal static PostDto ToDto(Post p, IReadOnlyDictionary<Guid, string> campaignNames)
    {
        var full = PostText.Compose(p.Hook, p.Caption, p.CallToAction, p.Hashtags);
        return new PostDto(
            Id: p.Id,
            CampaignId: p.CampaignId,
            CampaignName: p.CampaignId is { } cid && campaignNames.TryGetValue(cid, out var name) ? name : null,
            Platform: p.Platform,
            Hook: p.Hook,
            Caption: p.Caption,
            CallToAction: p.CallToAction,
            Hashtags: p.Hashtags,
            FullText: full,
            ImagePath: MediaStore.ValidImageOrNull(p.ImagePath) is { } image ? MediaStore.UrlFor(image) : null,
            ImageName: MediaStore.ValidImageOrNull(p.ImagePath),
            VideoName: MediaStore.ValidVideoOrNull(p.VideoPath),
            ImageAltText: p.ImageAltText,
            Status: p.Status,
            ScheduledAtUtc: p.ScheduledAtUtc.AsUtc(),
            ScheduledTimeZone: p.ScheduledTimeZone,
            Source: p.Source,
            IsSample: p.IsSample,
            LiveConfirmed: p.LiveConfirmed,
            CharacterCount: full.Length,
            CharacterLimit: PlatformRules.CharacterLimit(p.Platform),
            CreatedAtUtc: p.CreatedAtUtc.AsUtc(),
            UpdatedAtUtc: p.UpdatedAtUtc.AsUtc(),
            More: PostGallery.Read(p.GalleryJson),
            FirstComment: p.FirstComment,
            Collaborators: p.Collaborators ?? [],
            CommentsOff: p.CommentsOff,
            ReelOnly: p.ReelOnly,
            PairId: p.PairId,
            Pair: null,
            PublishedAtUtc: p.PublishedAtUtc.AsUtc(),
            Live: LivePostService.Describe(p));
    }
}
