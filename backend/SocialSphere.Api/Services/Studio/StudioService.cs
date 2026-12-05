using Microsoft.EntityFrameworkCore;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Models;
using SocialSphere.Api.Persistence;

namespace SocialSphere.Api.Services.Studio;

/// <summary>
/// The AI Content Studio. Asks OpenAI when a key is configured; otherwise, or when OpenAI cannot be used for any
/// reason, uses the built-in <see cref="DemoWriter"/>. The result always says which one wrote the ideas, so demo
/// content is never passed off as AI output.
/// </summary>
public sealed class StudioService(AppDbContext db, CurrentUser current, OpenAiClient openAi)
{
    public StudioStatusDto Status() => openAi.IsConfigured
        ? new StudioStatusDto(true, openAi.Model, $"OpenAI ({openAi.Model})")
        : new StudioStatusDto(false, null, "Demo writer (OpenAI is not configured)");

    public bool UsesOpenAi => openAi.IsConfigured;

    public async Task<StudioResultDto> GenerateAsync(StudioGenerateRequest req, CancellationToken ct) =>
        await RunAsync(await BriefAsync(req, null, null, ct), ct);

    public async Task<StudioResultDto> VariationsAsync(StudioVariationRequest req, CancellationToken ct) =>
        await RunAsync(await BriefAsync(req, req.Base, req.Style, ct), ct);

    private async Task<StudioBrief> BriefAsync(StudioGenerateRequest req, StudioOptionInput? baseIdea, string? style, CancellationToken ct)
    {
        var uid = current.Id;
        var business = await db.Users.Where(u => u.Id == uid).Select(u => u.BusinessName ?? u.DisplayName).FirstOrDefaultAsync(ct);

        return new StudioBrief(
            Platform: req.Platform,
            BusinessName: string.IsNullOrWhiteSpace(business) ? "our business" : business.Trim(),
            Topic: req.Topic.Trim(),
            Audience: string.IsNullOrWhiteSpace(req.Audience) ? "our community" : req.Audience.Trim(),
            Tone: req.Tone,
            Objective: string.IsNullOrWhiteSpace(req.Objective) ? null : req.Objective.Trim(),
            CallToAction: string.IsNullOrWhiteSpace(req.CallToAction) ? null : req.CallToAction.Trim(),
            Link: string.IsNullOrWhiteSpace(req.Link) ? null : req.Link.Trim(),
            IncludeEmojis: req.IncludeEmojis,
            Count: Math.Clamp(req.Count, 1, 4),
            Round: req.Round,
            Base: baseIdea,
            Style: style);
    }

    private async Task<StudioResultDto> RunAsync(StudioBrief brief, CancellationToken ct)
    {
        List<RawOption>? raw = null;
        var source = ContentSource.DemoFallback;
        string? notice = null;
        string? model = null;

        if (openAi.IsConfigured)
        {
            var outcome = await openAi.CompleteJsonAsync(OpenAiPrompts.System, OpenAiPrompts.User(brief), ct);
            if (outcome.Content is not null)
            {
                var parsed = OpenAiParser.Parse(outcome.Content, brief);
                if (parsed is { Count: > 0 })
                {
                    raw = parsed;
                    source = ContentSource.OpenAI;
                    model = openAi.Model;
                }
                else
                {
                    notice = "OpenAI's answer could not be used. Showing demo content instead.";
                }
            }
            else
            {
                notice = $"{outcome.Failure} Showing demo content instead.";
            }
        }
        else
        {
            notice = "OpenAI is not configured, so these ideas come from the built-in demo writer. " +
                     "Add OpenAI__ApiKey to your .env file to write with OpenAI.";
        }

        raw ??= DemoWriter.Write(brief);

        if (raw.Count == 0)
            notice = "This post is already as short as it gets.";

        var maxTags = brief.Platform == SocialPlatform.Instagram ? 30 : 10;
        var finished = raw.Select(r => Finish(r, brief, maxTags)).ToList();

        var label = source == ContentSource.OpenAI
            ? $"Written with OpenAI ({model})"
            : "Demo content from the built-in writer";

        return new StudioResultDto(source, label, notice, model, brief.Platform, finished, DateTimeOffset.UtcNow);
    }

    private static StudioOptionDto Finish(RawOption r, StudioBrief brief, int maxTags)
    {
        var tags = PostText.NormalizeHashtags(r.Hashtags, maxTags);
        var full = PostText.Compose(r.Hook, r.Caption, r.CallToAction, tags);
        var warnings = PlatformRules.ValidateText(brief.Platform, full);
        if (brief.Platform == SocialPlatform.Instagram && brief.Link is not null)
            warnings.Add("Links in Instagram captions are not clickable, so the call to action points to your bio.");

        return new StudioOptionDto(
            Angle: r.Angle,
            Hook: r.Hook,
            Caption: r.Caption,
            CallToAction: r.CallToAction,
            Hashtags: tags,
            FullText: full,
            ImageIdea: r.ImageIdea,
            AltText: r.AltText,
            CharacterCount: full.Length,
            CharacterLimit: PlatformRules.CharacterLimit(brief.Platform),
            Warnings: warnings);
    }
}
