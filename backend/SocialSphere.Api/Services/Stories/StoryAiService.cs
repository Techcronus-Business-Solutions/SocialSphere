using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Models;
using SocialSphere.Api.Persistence;
using SocialSphere.Api.Services.Media;
using SocialSphere.Api.Services.Studio;

namespace SocialSphere.Api.Services.Stories;

/// <summary>
/// The AI story writer. Asks OpenAI when a key is configured; otherwise, or when OpenAI cannot be used for any reason, uses
/// the built-in <see cref="StoryDemoWriter"/>. The result always says which one wrote it, so demo content is never
/// passed off as AI output. The writer only chooses words, a colour theme and stickers: the server lays the slides out
/// (<see cref="StoryLayout"/>), takes link addresses from the brief, and rebuilds every slide with
/// <see cref="StoryValidator"/> before it is returned.
/// </summary>
public sealed partial class StoryAiService(AppDbContext db, CurrentUser current, OpenAiClient openAi, MediaStore media)
{
    public bool UsesOpenAi => openAi.IsConfigured;

    private const string StickerNote =
        "Polls, quizzes, question boxes, sliders and links work inside SocialSphere (planning and preview). Instagram's API can't publish them, so they won't appear on a story published from here.";

    [GeneratedRegex(@"\bslides?\s*#?\d{1,2}", RegexOptions.IgnoreCase)]
    private static partial Regex NamesASlide();

    // ------------------------------------------------------------------ write a new story

    public async Task<StoryResultDto> GenerateAsync(StoryGenerateRequest req, CancellationToken ct)
    {
        var brief = await BriefAsync(req.Platform, req.Topic, req.Audience, req.Tone, req.Objective, req.CallToAction, req.Link, req.IncludeEmojis, ct, req.Slides, req.Stickers, req.Round);
        var (copy, source, model, notice) = await WriteAsync(brief, ct);

        var warnings = new List<string>();
        var slides = Build(copy.Slides, brief);
        var check = StoryValidator.Check(slides, current.Id, media);
        if (check.Slides.Count == 0)
        {
            // Nothing usable came out: fall back to the built-in writer rather than hand back an empty story.
            copy = StoryDemoWriter.Write(brief);
            source = ContentSource.DemoFallback; model = null;
            notice ??= "The story could not be built from OpenAI's answer. Showing demo content instead.";
            check = StoryValidator.Check(Build(copy.Slides, brief), current.Id, media);
        }

        if (check.Slides.Count < brief.Slides)
            warnings.Add($"Only {check.Slides.Count} of the {brief.Slides} slides you asked for could be written.");
        if (check.Slides.Any(s => s.Elements.Any(e => e.Type == "sticker")))
            warnings.Add(StickerNote);

        return new StoryResultDto(source, Label(source, model), notice, model, copy.Title, check.Slides, warnings, DateTimeOffset.UtcNow);
    }

    private async Task<(StoryCopy Copy, ContentSource Source, string? Model, string? Notice)> WriteAsync(StoryBrief brief, CancellationToken ct)
    {
        string? notice;
        if (openAi.IsConfigured)
        {
            var outcome = await openAi.CompleteJsonAsync(StoryPrompts.System, StoryPrompts.Generate(brief), ct, maxTokens: 3500);
            if (outcome.Content is not null)
            {
                if (StoryParser.ParseStory(outcome.Content, brief) is { } parsed)
                    return (parsed, ContentSource.OpenAI, openAi.Model, null);
                notice = "OpenAI's answer could not be used. Showing demo content instead.";
            }
            else notice = $"{outcome.Failure} Showing demo content instead.";
        }
        else
        {
            notice = "OpenAI is not configured, so this story comes from the built-in demo writer. Add OpenAI__ApiKey to your .env file to write with OpenAI.";
        }
        return (StoryDemoWriter.Write(brief), ContentSource.DemoFallback, null, notice);
    }

    /// <summary>Lays out each slide. The link sticker's address always comes from the brief, and stickers appear only if they were asked for.</summary>
    private static List<StorySlideDto> Build(IReadOnlyList<SlideCopy> copies, StoryBrief brief)
    {
        var themes = StoryThemes.ForTone(brief.Tone);
        var slides = new List<StorySlideDto>();
        for (var i = 0; i < copies.Count && i < brief.Slides; i++)
        {
            var c = Prepare(copies[i], brief);
            slides.Add(StoryLayout.BuildSlide(c, themes[(i + brief.Round) % themes.Count]));
        }
        return slides;
    }

    /// <summary>For a slide laid out from scratch: a link sticker gets the brief's address (or is dropped without one), and stickers need the brief's permission.</summary>
    private static SlideCopy Prepare(SlideCopy c, StoryBrief brief)
    {
        var sticker = c.Sticker;
        if (!brief.Stickers) sticker = null;
        else if (sticker is { Kind: "link" })
            sticker = brief.Link is null ? null : sticker with { Url = brief.Link, Label = sticker.Label ?? "Learn more" };
        return c with { Sticker = sticker };
    }

    // ------------------------------------------------------------------ change a story by chatting

    /// <param name="slides">The story as sent by the browser, already cleaned by <see cref="StoryValidator"/>.</param>
    public async Task<StoryRefineResultDto> RefineAsync(StoryRefineRequest req, IReadOnlyList<StorySlideDto> slides, int maxSlides, CancellationToken ct)
    {
        var brief = await BriefAsync(req.Platform, req.Topic ?? "", req.Audience, req.Tone, req.Objective, req.CallToAction, req.Link, req.IncludeEmojis, ct, slides.Count, true, 0);
        var instruction = req.Instruction.Trim();
        var copies = slides.Select((s, i) => StoryLayout.ToCopy(s, i)).ToList();

        // "Slide" scope limits the writer to one slide, unless the person named another slide in their words ("make slide 3 funnier").
        int? only = req.Scope == "slide" && req.SlideIndex is { } si && si >= 0 && si < slides.Count && !NamesASlide().IsMatch(instruction) ? si : null;

        RefineCopy? revised = null;
        var source = ContentSource.DemoFallback;
        string? model = null, notice = null;

        if (openAi.IsConfigured)
        {
            var outcome = await openAi.CompleteJsonAsync(StoryPrompts.System, StoryPrompts.Refine(brief, instruction, only is null ? "story" : "slide", only, copies), ct, maxTokens: 3500);
            if (outcome.Content is not null)
            {
                revised = StoryParser.ParseRefine(outcome.Content, brief, slides.Count, maxSlides);
                if (revised is not null) { source = ContentSource.OpenAI; model = openAi.Model; }
                else notice = "OpenAI's answer could not be used, so I used the built-in writer instead.";
            }
            else notice = $"{outcome.Failure} I used the built-in writer instead.";
        }
        else
        {
            notice = "OpenAI is not configured, so this answer comes from the built-in demo writer, which only understands simple instructions.";
        }
        revised ??= StoryDemoWriter.Refine(copies, brief, instruction, only is null ? "story" : "slide", only, maxSlides);

        var (result, truncated) = Assemble(slides, revised, brief, only, maxSlides);
        var check = StoryValidator.Check(result, current.Id, media);
        var final = check.Slides.Count > 0 ? check.Slides : slides.ToList();

        // Which slides are different from what was sent (matched by id, so inserting or moving a slide doesn't flag the others).
        var before = slides.ToDictionary(s => s.Id, s => StoryJson.Write([s]));
        var changed = final.Select((s, i) => (s, i))
            .Where(x => !before.TryGetValue(x.s.Id, out var old) || old != StoryJson.Write([x.s]))
            .Select(x => x.i).ToList();
        var reordered = final.Count == slides.Count && final.Select(s => s.Id).SequenceEqual(slides.Select(s => s.Id)) ? false : true;

        var reply = revised.Reply;
        if (truncated) reply += $" (I stopped at {maxSlides} slides, the most your plan allows in a story.)";
        if (changed.Count == 0 && !reordered && final.Count == slides.Count && source == ContentSource.OpenAI && string.IsNullOrWhiteSpace(reply))
            reply = "I didn't change anything.";

        return new StoryRefineResultDto(source, Label(source, model), notice, model, reply, final, changed, revised.Title);
    }

    /// <summary>
    /// Builds the revised story: each entry the writer returned is applied to the slide it came from (keeping what the person
    /// arranged), new entries are laid out from scratch, and slides the writer left out are removed.
    /// </summary>
    private static (List<StorySlideDto> Slides, bool Truncated) Assemble(IReadOnlyList<StorySlideDto> existing, RefineCopy revised, StoryBrief brief, int? only, int maxSlides)
    {
        if (only is { } idx)
        {
            // One slide may change; the others stay exactly as they are.
            var entry = revised.Slides.FirstOrDefault(s => s.From == idx);
            var list = existing.ToList();
            if (entry is not null) list[idx] = StoryLayout.Apply(existing[idx], entry, brief.Link);
            return (list, false);
        }

        var themes = StoryThemes.ForTone(brief.Tone);
        var result = new List<StorySlideDto>();
        foreach (var (copy, n) in revised.Slides.Select((c, n) => (c, n)))
        {
            if (result.Count == maxSlides) return (result, true);
            if (copy.From is { } from && from >= 0 && from < existing.Count)
                result.Add(StoryLayout.Apply(existing[from], copy, brief.Link));     // keeps an existing link sticker's address
            else
                result.Add(StoryLayout.BuildSlide(Prepare(copy, brief), themes[(n + brief.Round) % themes.Count]));
        }
        return (result, false);
    }

    // ------------------------------------------------------------------ shared

    private async Task<StoryBrief> BriefAsync(
        SocialPlatform platform, string topic, string? audience, string tone, string? objective, string? callToAction, string? link,
        bool emojis, CancellationToken ct, int slides, bool stickers, int round)
    {
        var uid = current.Id;
        var business = await db.Users.Where(u => u.Id == uid).Select(u => u.BusinessName ?? u.DisplayName).FirstOrDefaultAsync(ct);
        return new StoryBrief(
            Platform: platform,
            BusinessName: string.IsNullOrWhiteSpace(business) ? "our business" : business.Trim(),
            Topic: string.IsNullOrWhiteSpace(topic) ? "our story" : topic.Trim(),
            Audience: string.IsNullOrWhiteSpace(audience) ? "our community" : audience.Trim(),
            Tone: tone,
            Objective: string.IsNullOrWhiteSpace(objective) ? null : objective.Trim(),
            CallToAction: string.IsNullOrWhiteSpace(callToAction) ? null : callToAction.Trim(),
            Link: string.IsNullOrWhiteSpace(link) ? null : link.Trim(),
            IncludeEmojis: emojis,
            Slides: slides,
            Stickers: stickers,
            Round: round);
    }

    private static string Label(ContentSource source, string? model) =>
        source == ContentSource.OpenAI ? $"Written with OpenAI ({model})" : "Demo content from the built-in writer";
}
