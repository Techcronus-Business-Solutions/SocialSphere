using Microsoft.EntityFrameworkCore;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Infrastructure;
using SocialSphere.Api.Models;
using SocialSphere.Api.Persistence;
using SocialSphere.Api.Services.Media;
using SocialSphere.Api.Services.Studio;

namespace SocialSphere.Api.Services.Analytics;

/// <summary>
/// The AI Growth Advisor. The app first calculates the facts and a built-in set of recommendations
/// (<see cref="AdvisorEngine"/>). When OpenAI is configured it is asked to write the advice from those facts only, and
/// its answer is checked before it is shown. If OpenAI is missing, fails, or answers badly, the built-in analysis is
/// shown and says so. The result always states which one wrote it.
/// </summary>
public sealed class AdvisorService(AppDbContext db, CurrentUser current, AnalyticsService analytics, OpenAiClient openAi, TimeProvider time)
{
    public static readonly IReadOnlyList<int> AllowedDays = [14, 30];

    public bool UsesOpenAi => openAi.IsConfigured;

    public async Task<AdvisorResultDto?> GenerateAsync(int days, CancellationToken ct)
    {
        var a = await analytics.GetAsync(days, null, ct);
        if (a is null) return null;

        var uid = current.Id;
        var user = await db.Users.Where(u => u.Id == uid)
            .Select(u => new { u.BusinessName, u.DisplayName, u.TimeZone })
            .FirstOrDefaultAsync(ct);
        if (user is null) return null;

        var zone = TimeZones.FindOrUtc(user.TimeZone);
        var nowUtc = time.GetUtcNow().UtcDateTime;
        var today = TimeZones.LocalDate(nowUtc, zone);
        var horizon = TimeZones.ToUtc(today.AddDays(14), TimeOnly.MinValue, zone);

        var scheduled = await db.Posts
            .Where(p => p.UserId == uid && p.Status == PostStatus.Scheduled && p.ScheduledAtUtc != null && p.ScheduledAtUtc >= nowUtc && p.ScheduledAtUtc < horizon)
            .Select(p => new { p.Platform, p.ScheduledAtUtc })
            .ToListAsync(ct);
        var upcoming = scheduled
            .Select(p => new UpcomingPost(p.Platform, TimeZones.LocalDate(p.ScheduledAtUtc ?? nowUtc, zone)))
            .ToList();

        var drafts = await db.Posts
            .Where(p => p.UserId == uid && p.Status == PostStatus.Draft)
            .OrderByDescending(p => p.UpdatedAtUtc)
            .Select(p => new { p.Id, p.Platform, p.Hook, p.Caption, p.ImagePath })
            .ToListAsync(ct);
        var withoutPicture = drafts
            .Where(d => d.Platform == SocialPlatform.Instagram && MediaStore.ValidImageOrNull(d.ImagePath) is null)
            .Select(d => new DraftNote(d.Id, Shorten(string.IsNullOrWhiteSpace(d.Hook) ? d.Caption : d.Hook!, 60)))
            .ToList();

        var business = string.IsNullOrWhiteSpace(user.BusinessName) ? user.DisplayName : user.BusinessName!.Trim();
        var input = new AdvisorInput(business, a, new PipelineInfo(today, drafts.Count, withoutPicture, upcoming));
        var built = AdvisorEngine.Build(input);

        var headline = built.Headline;
        var recommendations = built.Recommendations;
        var source = ContentSource.DemoFallback;
        string? notice = null;
        string? model = null;

        if (!openAi.IsConfigured)
        {
            notice = "OpenAI is not configured, so this advice comes from the app's built-in analysis of your numbers. " +
                     "Add OpenAI__ApiKey to your .env file to have OpenAI write it.";
        }
        else if (!a.HasData)
        {
            notice = "There are no analytics numbers yet, so OpenAI was not asked.";
        }
        else
        {
            var outcome = await openAi.CompleteJsonAsync(AdvisorPrompts.System, AdvisorPrompts.User(input, built), ct);
            if (outcome.Content is null)
            {
                notice = $"{outcome.Failure} Showing the built-in analysis instead.";
            }
            else if (AdvisorParser.Parse(outcome.Content, built.Facts, today) is { Recommendations.Count: >= 2 } parsed)
            {
                source = ContentSource.OpenAI;
                model = openAi.Model;
                headline = parsed.Headline ?? built.Headline;
                recommendations = parsed.Recommendations;
                if (parsed.Dropped > 0)
                    notice = $"{parsed.Dropped} of OpenAI's {Plural(parsed.Dropped, "suggestion was", "suggestions were")} left out because " +
                             $"{Plural(parsed.Dropped, "it", "they")} repeated another suggestion, was incomplete, or quoted figures that are not in your data.";
            }
            else
            {
                notice = "OpenAI's answer could not be used. Showing the built-in analysis instead.";
            }
        }

        var label = source == ContentSource.OpenAI
            ? $"Written with OpenAI ({model})"
            : "Built-in analysis (no AI used)";

        return new AdvisorResultDto(
            Source: source, SourceLabel: label, Notice: notice, Model: model,
            GeneratedAtUtc: new DateTimeOffset(nowUtc, TimeSpan.Zero),
            TimeZone: a.TimeZone, From: a.HasData ? a.From : null, To: a.HasData ? a.To : null, Days: days,
            HasEnoughData: built.HasEnoughData, IsSample: a.IsSample,
            Headline: headline, Facts: built.Facts, Recommendations: recommendations, Caveats: built.Caveats);
    }

    private static string Plural(int n, string one, string many) => n == 1 ? one : many;

    private static string Shorten(string text, int max)
    {
        var flat = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return flat.Length <= max ? flat : flat[..(max - 1)].TrimEnd() + "…";
    }
}
