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
using SocialSphere.Api.Services.Stories;

namespace SocialSphere.Api.Controllers;

/// <summary>
/// Saved stories: multi-slide vertical stories with text and interactive stickers. They are planned, previewed and refined
/// with the AI here, and can be published or scheduled to Instagram and Facebook as pictures and videos. Every query is
/// limited to the signed-in user's own stories, and asking for someone else's looks exactly like asking for one
/// that does not exist. Slides are rebuilt by <see cref="StoryValidator"/> before they are saved.
/// </summary>
[ApiController]
[Route("api/stories")]
public sealed class StoriesController(AppDbContext db, CurrentUser current, MediaStore media, MediaUsage usage, PlanService plans, StoryPublisher publisher, PublishJobs jobs, TimeProvider time) : ControllerBase
{
    private const int MaxListed = 200;

    [HttpGet]
    public async Task<IReadOnlyList<StorySummaryDto>> List(CancellationToken ct)
    {
        var uid = current.Id;
        var rows = await db.Stories.Where(s => s.UserId == uid).OrderByDescending(s => s.UpdatedAtUtc).Take(MaxListed).ToListAsync(ct);
        return rows.Select(Summary).ToList();
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<StoryDto>> Get(Guid id, CancellationToken ct)
    {
        var uid = current.Id;
        var story = await db.Stories.FirstOrDefaultAsync(s => s.Id == id && s.UserId == uid, ct);
        return story is null ? NotFoundStory() : ToDto(story);
    }

    [HttpPost]
    public async Task<ActionResult<StoryDto>> Create(StoryRequest req, CancellationToken ct)
    {
        var uid = current.Id;
        var check = StoryValidator.Check(req.Slides, uid, media);
        if (!check.Ok) return ValidationProblem(new ValidationProblemDetails(check.Errors));

        var room = await plans.CheckCanAddStoryAsync(ct);
        if (!room.Ok) return this.PlanLimited(room);
        var slides = await plans.CheckSlideCountAsync(check.Slides.Count, ct);
        if (!slides.Ok) return this.PlanLimited(slides);

        var story = new Story
        {
            Id = Guid.NewGuid(),
            UserId = uid,
            Source = req.Source is ContentSource.OpenAI or ContentSource.DemoFallback ? req.Source.Value : ContentSource.Manual,
        };
        Apply(story, req, check.Slides);
        db.Stories.Add(story);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(Get), new { id = story.Id }, ToDto(story));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<StoryDto>> Update(Guid id, StoryRequest req, CancellationToken ct)
    {
        var uid = current.Id;
        var story = await db.Stories.FirstOrDefaultAsync(s => s.Id == id && s.UserId == uid, ct);
        if (story is null) return NotFoundStory();
        if (story.Status == PostStatus.Publishing) return Sending();

        var check = StoryValidator.Check(req.Slides, uid, media);
        if (!check.Ok) return ValidationProblem(new ValidationProblemDetails(check.Errors));
        var slides = await plans.CheckSlideCountAsync(check.Slides.Count, ct);
        if (!slides.Ok) return this.PlanLimited(slides);

        var before = MediaStore.NamesIn(story.SlidesJson).Concat(MediaStore.NamesIn(story.FramesJson)).ToHashSet();
        var was = story.SlidesJson;
        Apply(story, req, check.Slides);
        if (story.SlidesJson != was)
        {
            if (story.Status == PostStatus.Scheduled)
            {
                // What goes up at its time must be what was just saved, so the slides have to be drawn again.
                var frames = (req.Frames ?? []).Select(n => new StoryFrame(n)).ToList();
                if (frames.Count != check.Slides.Count || publisher.Problem(frames, story.Channels) is not null)
                {
                    story.SlidesJson = was;
                    return Problem(title: "This story is scheduled. Take it off the schedule first, then change it.", statusCode: StatusCodes.Status409Conflict);
                }
                story.FramesJson = StoryFrames.Write(frames);
            }
            else
            {
                // A changed story is a new one as far as publishing goes.
                story.Status = PostStatus.Draft;
                story.FramesJson = null;
                story.SendsJson = null;
                story.ScheduledAtUtc = null;
                story.ScheduledTimeZone = null;
            }
        }
        await db.SaveChangesAsync(ct);

        // Pictures and videos this edit took out of the story are freed straight away, so the allowance isn't held for a day.
        var after = MediaStore.NamesIn(story.SlidesJson).Concat(MediaStore.NamesIn(story.FramesJson)).ToHashSet();
        await usage.ForgetUnusedAsync(uid, before.Where(n => !after.Contains(n)), ct);
        return ToDto(story);
    }

    /// <summary>Makes a copy of a story (same slides, same pictures and videos) to build on.</summary>
    [HttpPost("{id:guid}/duplicate")]
    public async Task<ActionResult<StoryDto>> Duplicate(Guid id, CancellationToken ct)
    {
        var uid = current.Id;
        var original = await db.Stories.FirstOrDefaultAsync(s => s.Id == id && s.UserId == uid, ct);
        if (original is null) return NotFoundStory();
        var room = await plans.CheckCanAddStoryAsync(ct);
        if (!room.Ok) return this.PlanLimited(room);

        const string suffix = " (copy)";
        var title = original.Title.Length + suffix.Length > 120 ? original.Title[..(120 - suffix.Length)] + suffix : original.Title + suffix;
        var copy = new Story
        {
            Id = Guid.NewGuid(),
            UserId = uid,
            Title = title,
            Platform = original.Platform,
            Topic = original.Topic,
            Audience = original.Audience,
            Tone = original.Tone,
            Objective = original.Objective,
            Source = original.Source == ContentSource.Seed ? ContentSource.Manual : original.Source,
            SlidesJson = original.SlidesJson,
            IsSample = false,
        };
        db.Stories.Add(copy);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(Get), new { id = copy.Id }, ToDto(copy));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var uid = current.Id;
        var story = await db.Stories.FirstOrDefaultAsync(s => s.Id == id && s.UserId == uid, ct);
        if (story is null) return NotFoundStory();

        if (story.Status == PostStatus.Publishing) return Sending();
        var names = MediaStore.NamesIn(story.SlidesJson).Concat(MediaStore.NamesIn(story.FramesJson)).ToList();
        db.Stories.Remove(story);
        await db.SaveChangesAsync(ct);
        await usage.ForgetUnusedAsync(uid, names, ct);
        return NoContent();
    }

    // ------------------------------------------------------------------ publishing

    /// <summary>
    /// Puts the story up on Instagram, Facebook or both. The browser has drawn each slide as a picture and uploaded it first.
    /// Sending goes on in the background; ask <c>GET {id}/publish</c> how it is getting on.
    /// </summary>
    [HttpPost("{id:guid}/publish")]
    public async Task<ActionResult<StoryPublishDto>> Publish(Guid id, StoryPublishRequest req, CancellationToken ct)
    {
        var (story, refused) = await ReadyAsync(id, req, ct);
        if (refused is not null) return refused;

        var kept = req.OnlyMissing ? StoryFrames.ReadSends(story!.SendsJson) : [];
        story!.SendsJson = kept.Count == 0 ? null : StoryFrames.WriteSends(kept);
        story.Status = PostStatus.Publishing;
        story.ScheduledAtUtc = null;
        await db.SaveChangesAsync(ct);
        jobs.StartStory(current.Id, id, req.ConfirmDemoText);
        return Accepted(new StoryPublishDto(ToDto(story), jobs.ProgressOf(id), []));
    }

    [HttpGet("{id:guid}/publish")]
    public async Task<ActionResult<StoryPublishDto>> Progress(Guid id, CancellationToken ct)
    {
        var uid = current.Id;
        var story = await db.Stories.FirstOrDefaultAsync(s => s.Id == id && s.UserId == uid, ct);
        if (story is null) return NotFoundStory();
        if (story.Status == PostStatus.Publishing) return new StoryPublishDto(ToDto(story), jobs.ProgressOf(id), []);

        // One line per channel from the last send: the newest lines of the log for this story.
        var title = $"Story: {story.Title}";
        var lines = await db.PublishRecords.Where(r => r.UserId == uid && r.PostId == null && r.TextPreview == title)
            .OrderByDescending(r => r.CreatedAtUtc).Take(4).ToListAsync(ct);
        return new StoryPublishDto(ToDto(story), null, [.. lines.GroupBy(r => r.Platform).Select(g => PublishLog.ToDto(g.First()))]);
    }

    /// <summary>Schedules the story, or moves it to another time.</summary>
    [HttpPost("{id:guid}/schedule")]
    public async Task<ActionResult<StoryDto>> Schedule(Guid id, StoryPublishRequest req, CancellationToken ct)
    {
        var when = ScheduleCalculator.Resolve(req.ScheduledLocal ?? "", req.TimeZone ?? "", time.GetUtcNow());
        if (!when.Ok) return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { [when.ErrorField!] = [when.Error!] }));
        var (story, refused) = await ReadyAsync(id, req, ct);
        if (refused is not null) return refused;
        var allowed = await plans.CheckCanScheduleAsync(id, when.UtcAt!.Value, time.GetUtcNow(), ct);
        if (!allowed.Ok) return this.PlanLimited(allowed);

        story!.Status = PostStatus.Scheduled;
        story.SendsJson = null;
        story.ScheduledAtUtc = when.UtcAt;
        story.ScheduledTimeZone = when.ZoneId;
        story.LiveConfirmed = req.ConfirmDemoText && SampleText.CanConfirm(story.IsSample, story.Source);
        await db.SaveChangesAsync(ct);
        return ToDto(story);
    }

    [HttpPost("{id:guid}/unschedule")]
    public async Task<ActionResult<StoryDto>> Unschedule(Guid id, CancellationToken ct)
    {
        var uid = current.Id;
        var story = await db.Stories.FirstOrDefaultAsync(s => s.Id == id && s.UserId == uid, ct);
        if (story is null) return NotFoundStory();
        if (story.Status == PostStatus.Publishing) return Sending();
        if (story.Status == PostStatus.Scheduled)
        {
            var frames = MediaStore.NamesIn(story.FramesJson).ToList();
            story.Status = PostStatus.Draft;
            story.ScheduledAtUtc = null;
            story.ScheduledTimeZone = null;
            story.FramesJson = null;
            await db.SaveChangesAsync(ct);
            await usage.ForgetUnusedAsync(uid, frames, ct);
        }
        return ToDto(story);
    }

    /// <summary>The checks publishing and scheduling share. On success the drawn slides and channels are on the story (not saved yet).</summary>
    private async Task<(Story? Story, ActionResult? Refused)> ReadyAsync(Guid id, StoryPublishRequest req, CancellationToken ct)
    {
        var uid = current.Id;
        var story = await db.Stories.FirstOrDefaultAsync(s => s.Id == id && s.UserId == uid, ct);
        if (story is null) return (null, NotFoundStory());
        if (story.Status == PostStatus.Publishing) return (null, Sending());

        var channels = req.Channels.Distinct().Select(c => c.ToString()).ToList();
        var frames = req.Frames.Select(n => new StoryFrame(n)).ToList();
        if (frames.Count != StoryJson.Read(story.SlidesJson).Count)
            return (null, Problem(title: "Save the story first, then publish it.", statusCode: StatusCodes.Status409Conflict));
        if (publisher.Problem(frames, channels) is { } problem)
            return (null, ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { ["frames"] = [problem] })));

        var old = MediaStore.NamesIn(story.FramesJson).Except(frames.Select(f => f.Name)).ToList();
        story.Channels = channels;
        story.FramesJson = StoryFrames.Write(frames);
        await db.SaveChangesAsync(ct);
        await usage.ForgetUnusedAsync(uid, old, ct);
        return (story, null);
    }

    private ObjectResult Sending() => Problem(title: "This story is being published right now. Wait until it is finished.", statusCode: StatusCodes.Status409Conflict);

    internal static CalendarStoryDto OnCalendar(Story s) => new(
        s.Id, s.Title, s.Channels, StoryJson.Read(s.SlidesJson).Count, s.Status, s.ScheduledAtUtc!.Value.AsUtc(), s.ScheduledTimeZone,
        StoryFrames.Read(s.FramesJson).Select(f => f.Name).FirstOrDefault(MediaStore.IsImageName), s.Source, s.IsSample, s.LiveConfirmed);

    // ------------------------------------------------------------------ helpers

    private ObjectResult NotFoundStory() => Problem(title: "That story doesn't exist.", statusCode: StatusCodes.Status404NotFound);

    private static void Apply(Story story, StoryRequest req, IReadOnlyList<StorySlideDto> slides)
    {
        story.Title = StoryValidator.Clean(req.Title, 120, multiline: false) is { Length: > 0 } t ? t : "Untitled story";
        story.Platform = req.Platform;
        story.Topic = StoryValidator.Clean(req.Topic, 300, false) ?? "";
        story.Audience = StoryValidator.Clean(req.Audience, 200, false) ?? "";
        story.Tone = req.Tone;
        story.Objective = string.IsNullOrWhiteSpace(req.Objective) ? null : StoryValidator.Clean(req.Objective, 1000, true);
        story.SlidesJson = StoryJson.Write(slides);
    }

    internal static StoryDto ToDto(Story s) => new(
        s.Id, s.Title, s.Platform, s.Topic, s.Audience, s.Tone, s.Objective, s.Source, s.IsSample, s.LiveConfirmed,
        StoryJson.Read(s.SlidesJson), s.CreatedAtUtc.AsUtc(), s.UpdatedAtUtc.AsUtc(),
        s.Status, s.Channels, s.ScheduledAtUtc.AsUtc(), s.ScheduledTimeZone, s.PublishedAtUtc.AsUtc(),
        [.. StoryFrames.ReadSends(s.SendsJson).OrderBy(x => x.Channel).ThenBy(x => x.Slide).Select(x => new StorySendDto(x.Channel, x.Slide, x.Sent, x.Simulated, x.Unsure, x.Error))]);

    private static StorySummaryDto Summary(Story s)
    {
        var slides = StoryJson.Read(s.SlidesJson);
        return new StorySummaryDto(s.Id, s.Title, s.Platform, slides.Count, s.Source, s.IsSample, slides.FirstOrDefault(), s.UpdatedAtUtc.AsUtc(),
            s.Status, s.Channels, s.ScheduledAtUtc.AsUtc(), s.PublishedAtUtc.AsUtc());
    }
}
