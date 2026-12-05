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
public sealed class PostsController(AppDbContext db, CurrentUser current, MediaStore media, MediaUsage usage, PlanService plans, TimeProvider time) : ControllerBase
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

        var names = await CampaignNamesAsync(uid, ct);
        return new CalendarDto(
            TimeZones.IanaId(zone!), fromDay.ToString("yyyy-MM-dd"), toDay.ToString("yyyy-MM-dd"),
            rows.Select(p => ToDto(p, names)).ToList(),
            drafts.Select(p => ToDto(p, names)).ToList());
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<PostDto>> Get(Guid id, CancellationToken ct)
    {
        var uid = current.Id;
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == uid, ct);
        return post is null ? NotFoundPost() : ToDto(post, await CampaignNamesAsync(uid, ct));
    }

    /// <summary>Saves a new draft. A new post is always a draft: scheduling comes later.</summary>
    [HttpPost]
    public async Task<ActionResult<PostDto>> Create(PostRequest req, CancellationToken ct)
    {
        var uid = current.Id;
        if (await Validate(req, uid, ct) is { } invalid) return invalid;
        var room = await plans.CheckCanAddPostAsync(ct);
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
        await db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(Get), new { id = post.Id }, ToDto(post, await CampaignNamesAsync(uid, ct)));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<PostDto>> Update(Guid id, PostRequest req, CancellationToken ct)
    {
        var uid = current.Id;
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == uid, ct);
        if (post is null) return NotFoundPost();
        if (IsPublished(post)) return Locked();
        if (await Validate(req, uid, ct) is { } invalid) return invalid;

        // A scheduled Instagram post must keep its picture (a video's cover counts); unschedule it first to remove it.
        if (post.Status == PostStatus.Scheduled && req.Platform == SocialPlatform.Instagram && req.ImageName is null)
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]>
                { ["imageName"] = ["This post is scheduled, and Instagram posts need an image. Unschedule it first to remove the image."] }));

        var previousImage = post.ImagePath;
        var previousVideo = post.VideoPath;
        Apply(post, req);
        await db.SaveChangesAsync(ct);
        await ForgetMediaIfUnusedAsync(uid, previousImage, ct);
        await ForgetMediaIfUnusedAsync(uid, previousVideo, ct);
        return ToDto(post, await CampaignNamesAsync(uid, ct));
    }

    /// <summary>
    /// Schedules a draft, or moves an already scheduled post to a new time. The time is given as the clock reading in
    /// a named time zone and is stored exactly that way, so it is always shown back in the zone it was chosen in.
    /// </summary>
    [HttpPost("{id:guid}/schedule")]
    public async Task<ActionResult<PostDto>> Schedule(Guid id, ScheduleRequest req, CancellationToken ct)
    {
        var uid = current.Id;
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == uid, ct);
        if (post is null) return NotFoundPost();
        if (IsPublished(post))
            return Problem(title: "Published posts can't be scheduled. Duplicate it to start a new draft.", statusCode: StatusCodes.Status409Conflict);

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
        if (errors.Count > 0) return ValidationProblem(new ValidationProblemDetails(errors));

        // The plan decides how far ahead, and how many posts, may be scheduled.
        var allowed = await plans.CheckCanScheduleAsync(post.Id, when.UtcAt!.Value, time.GetUtcNow(), ct);
        if (!allowed.Ok) return this.PlanLimited(allowed);

        post.Status = PostStatus.Scheduled;
        post.ScheduledAtUtc = when.UtcAt;
        post.ScheduledTimeZone = when.ZoneId;
        await db.SaveChangesAsync(ct);
        return ToDto(post, await CampaignNamesAsync(uid, ct));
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

        if (post.Status == PostStatus.Scheduled)
        {
            post.Status = PostStatus.Draft;
            post.ScheduledAtUtc = null;
            post.ScheduledTimeZone = null;
            await db.SaveChangesAsync(ct);
        }
        return ToDto(post, await CampaignNamesAsync(uid, ct));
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
            Status = PostStatus.Draft,
            Source = original.Source == ContentSource.Seed ? ContentSource.Manual : original.Source,
            IsSample = false
        };
        db.Posts.Add(copy);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(Get), new { id = copy.Id }, ToDto(copy, await CampaignNamesAsync(uid, ct)));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var uid = current.Id;
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == uid, ct);
        if (post is null) return NotFoundPost();
        if (IsPublished(post))
            return Problem(title: "Published posts are kept for your records and can't be deleted.", statusCode: StatusCodes.Status409Conflict);

        var image = post.ImagePath;
        var video = post.VideoPath;
        db.Posts.Remove(post);
        await db.SaveChangesAsync(ct);
        await ForgetMediaIfUnusedAsync(uid, image, ct);
        await ForgetMediaIfUnusedAsync(uid, video, ct);
        return NoContent();
    }

    // ------------------------------------------------------------------ helpers

    private static bool IsPublished(Post p) => p.Status is PostStatus.PublishedSimulated or PostStatus.Published;

    private ObjectResult NotFoundPost() => Problem(title: "That post doesn't exist.", statusCode: StatusCodes.Status404NotFound);

    private ObjectResult Locked() =>
        Problem(title: "Published posts can't be edited. Duplicate it to start a new draft from the same text.", statusCode: StatusCodes.Status409Conflict);

    /// <summary>Removes a picture or video file once no post or story of this user refers to it (duplicated posts share one file).</summary>
    private Task ForgetMediaIfUnusedAsync(Guid uid, string? name, CancellationToken ct) =>
        name is null ? Task.CompletedTask : usage.ForgetUnusedAsync(uid, [name], ct);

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
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Checks a post the way publishing will: not empty, within the platform limits, in a campaign the user owns.</summary>
    private async Task<ActionResult?> Validate(PostRequest req, Guid uid, CancellationToken ct)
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

        // The image must be one this user uploaded: other people's files look exactly like missing ones.
        if (req.ImageName is { } image && !media.Exists(uid, image))
            errors["imageName"] = ["That image isn't available any more. Upload it again."];
        if (req.VideoName is { } video && !media.Exists(uid, video))
            errors["videoName"] = ["That video isn't available any more. Upload it again."];
        // A video post needs a cover picture: it is what calendars, previews and Instagram's grid show.
        if (req.VideoName is not null && req.ImageName is null)
            errors["imageName"] = ["A post with a video needs a cover picture. Pick a frame from the video, or upload a picture."];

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
            CharacterCount: full.Length,
            CharacterLimit: PlatformRules.CharacterLimit(p.Platform),
            CreatedAtUtc: p.CreatedAtUtc.AsUtc(),
            UpdatedAtUtc: p.UpdatedAtUtc.AsUtc());
    }
}
