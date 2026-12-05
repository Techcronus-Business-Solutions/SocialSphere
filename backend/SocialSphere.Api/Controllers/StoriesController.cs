using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Infrastructure;
using SocialSphere.Api.Models;
using SocialSphere.Api.Persistence;
using SocialSphere.Api.Services.Media;
using SocialSphere.Api.Services.Plans;
using SocialSphere.Api.Services.Stories;

namespace SocialSphere.Api.Controllers;

/// <summary>
/// Saved stories: multi-slide vertical stories with text and interactive stickers. Stories are drafts inside
/// SocialSphere (they are planned, previewed and refined with the AI here, not published from here). Every query is
/// limited to the signed-in user's own stories, and asking for someone else's looks exactly like asking for one
/// that does not exist. Slides are rebuilt by <see cref="StoryValidator"/> before they are saved.
/// </summary>
[ApiController]
[Route("api/stories")]
public sealed class StoriesController(AppDbContext db, CurrentUser current, MediaStore media, MediaUsage usage, PlanService plans) : ControllerBase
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

        var check = StoryValidator.Check(req.Slides, uid, media);
        if (!check.Ok) return ValidationProblem(new ValidationProblemDetails(check.Errors));
        var slides = await plans.CheckSlideCountAsync(check.Slides.Count, ct);
        if (!slides.Ok) return this.PlanLimited(slides);

        var before = MediaStore.NamesIn(story.SlidesJson).ToHashSet();
        Apply(story, req, check.Slides);
        await db.SaveChangesAsync(ct);

        // Pictures and videos this edit took out of the story are freed straight away, so the allowance isn't held for a day.
        var after = MediaStore.NamesIn(story.SlidesJson).ToHashSet();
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

        var names = MediaStore.NamesIn(story.SlidesJson).ToList();
        db.Stories.Remove(story);
        await db.SaveChangesAsync(ct);
        await usage.ForgetUnusedAsync(uid, names, ct);
        return NoContent();
    }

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
        s.Id, s.Title, s.Platform, s.Topic, s.Audience, s.Tone, s.Objective, s.Source, s.IsSample,
        StoryJson.Read(s.SlidesJson), s.CreatedAtUtc.AsUtc(), s.UpdatedAtUtc.AsUtc());

    private static StorySummaryDto Summary(Story s)
    {
        var slides = StoryJson.Read(s.SlidesJson);
        return new StorySummaryDto(s.Id, s.Title, s.Platform, slides.Count, s.Source, s.IsSample, slides.FirstOrDefault(), s.UpdatedAtUtc.AsUtc());
    }
}
