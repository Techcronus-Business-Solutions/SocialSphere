using System.Globalization;
using SocialSphere.Api.Models;

namespace SocialSphere.Api.Services.Analytics;

/// <summary>A draft the user could finish, with a short name to show.</summary>
public sealed record DraftNote(Guid Id, string Title);

/// <summary>A post scheduled for the coming days, on the user's own calendar day.</summary>
public sealed record UpcomingPost(SocialPlatform Platform, DateOnly Date);

/// <summary>What is waiting to go out: drafts and the next two weeks of the calendar.</summary>
public sealed record PipelineInfo(
    DateOnly Today,
    int Drafts,
    IReadOnlyList<DraftNote> InstagramDraftsWithoutPicture,
    IReadOnlyList<UpcomingPost> Upcoming);

public sealed record AdvisorInput(string Business, AnalyticsDto Analytics, PipelineInfo Pipeline);

/// <summary>The built-in analysis: figures, recommendations and honest caveats. Also the base OpenAI is given to work from.</summary>
public sealed record AdvisorDraft(
    string Headline,
    bool HasEnoughData,
    IReadOnlyList<AdvisorFactDto> Facts,
    IReadOnlyList<AdvisorRecommendationDto> Recommendations,
    IReadOnlyList<string> Caveats);

/// <summary>
/// The Growth Advisor's own analysis. It calculates every figure itself and applies a short list of plain rules, so
/// it works with no network and no key, and its numbers can always be traced back to the Analytics page.
/// OpenAI, when configured, is only asked to put these facts into better advice; it never calculates anything.
/// </summary>
public static class AdvisorEngine
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const int MaxRecommendations = 5;

    public static AdvisorDraft Build(AdvisorInput input)
    {
        var a = input.Analytics;
        var pipe = input.Pipeline;
        var days = a.Days;
        var facts = new List<AdvisorFactDto>();
        var caveats = new List<string>();
        var recs = new List<(int Order, AdvisorRecommendationDto Rec)>();

        var distinctDays = a.Daily.Select(d => d.Date).Distinct().Count();
        var enough = a.HasData && distinctDays >= 7;

        if (a.IsSample)
            caveats.Add("This advice is based on sample analytics seeded for the demo. It does not describe a live account.");
        else if (a.IncludesSample)
            caveats.Add("Some of the numbers behind this advice are sample analytics seeded for the demo.");
        if (a.IsStale && a.LatestDataDate is { } latest)
            caveats.Add($"The newest numbers are from {Date(latest)}, so the last few days are missing.");
        if (a.HasData && !enough)
            caveats.Add("There are fewer than 7 days of numbers, so patterns are not reliable yet.");
        if (a.PublishedPostsWithoutData > 0)
            caveats.Add($"{a.PublishedPostsWithoutData} published {Plural(a.PublishedPostsWithoutData, "post has", "posts have")} no analytics, so {Plural(a.PublishedPostsWithoutData, "it is", "they are")} left out of post comparisons.");

        // ---------- facts ----------
        if (a.HasData)
        {
            facts.Add(new("reach", $"Reach, last {days} days", N(a.Totals.Reach),
                a.Changes?.ReachPercent is { } rc
                    ? $"{Direction(rc)} {Math.Abs(rc).ToString("0.#", Inv)}% on the previous {days} days"
                    : "No earlier period to compare with"));

            facts.Add(new("engagement", "Engagement rate", Pct(a.Totals.EngagementRate),
                $"{N(a.Totals.Engagements)} engagements on {N(a.Totals.Reach)} reach" +
                (a.Changes?.EngagementRatePoints is { } pts ? $"; {SignedPoints(pts)} points on the previous {days} days" : "")));

            var ig = a.Platforms.FirstOrDefault(x => x.Platform == SocialPlatform.Instagram);
            var fb = a.Platforms.FirstOrDefault(x => x.Platform == SocialPlatform.Facebook);
            if (ig is not null && fb is not null)
            {
                facts.Add(new("platforms", "Engagement rate by platform",
                    $"Instagram {Pct(ig.Totals.EngagementRate)} · Facebook {Pct(fb.Totals.EngagementRate)}",
                    $"Reach: Instagram {N(ig.Totals.Reach)}, Facebook {N(fb.Totals.Reach)}"));
            }

            facts.Add(new("followers", "Followers gained", N(a.Totals.FollowersGained),
                string.Join(", ", a.Platforms.Select(p => $"{p.Platform} +{N(p.Totals.FollowersGained)}"))));

            if (BestDay(a) is { } best)
            {
                facts.Add(new("best_day", "Strongest day for reach", $"{best.Best.Day}s",
                    $"{N((int)Math.Round(best.Best.AverageReach))} average daily reach, {SignedPercent(best.BestLift)} against your daily average of {N((int)Math.Round(best.Mean))}. " +
                    $"Quietest: {best.Worst.Day}s ({SignedPercent(best.WorstLift)}). Based on {best.Best.DaysCounted} {best.Best.Day}s."));
                caveats.Add("Day-of-week figures mix your audience's habits with the days you happened to post.");
            }
        }

        var published = a.PublishedPosts;
        var perWeek = published * 7.0 / days;
        if (a.HasData || published > 0)
        {
            facts.Add(new("cadence", "Posts published", $"{published} in {days} days",
                $"About {perWeek.ToString("0.#", Inv)} a week"));
        }

        var top = a.TopPosts.OrderByDescending(p => p.Metrics.EngagementRate).ThenByDescending(p => p.Metrics.Reach).FirstOrDefault();
        if (top is not null)
        {
            var attributes = Attributes(top);
            facts.Add(new("top_post", "Best post for engagement", $"“{Title(top)}”",
                $"{Pct(top.Metrics.EngagementRate)} engagement on {N(top.Metrics.Reach)} reach on {top.Platform}. {attributes}"));
            if (a.TopPosts.Count < 8)
                caveats.Add($"Post comparisons rest on only {a.TopPosts.Count} published {Plural(a.TopPosts.Count, "post", "posts")}, so treat them as hints, not proof.");
        }

        var igTotals = a.Platforms.FirstOrDefault(x => x.Platform == SocialPlatform.Instagram)?.Totals;
        double? savesShare = igTotals is { Engagements: >= 200 } ? (double)igTotals.Saves / igTotals.Engagements : null;
        if (savesShare is { } ss && ss > 0)
            facts.Add(new("saves", "Saves on Instagram", Pct(ss), "of Instagram engagements are saves"));

        var next7 = Enumerable.Range(0, 7).Select(i => pipe.Today.AddDays(i)).ToList();
        var next7Posts = pipe.Upcoming.Count(u => u.Date <= pipe.Today.AddDays(6));
        var emptyDays = next7.Count(d => pipe.Upcoming.All(u => u.Date != d));
        facts.Add(new("upcoming", "Scheduled in the next 14 days", pipe.Upcoming.Count.ToString(Inv),
            pipe.Upcoming.Count == 0
                ? "Nothing is scheduled"
                : $"{pipe.Upcoming.Count(u => u.Platform == SocialPlatform.Instagram)} Instagram, {pipe.Upcoming.Count(u => u.Platform == SocialPlatform.Facebook)} Facebook. " +
                  $"{emptyDays} of the next 7 days have nothing scheduled."));

        if (pipe.Drafts > 0)
        {
            var missing = pipe.InstagramDraftsWithoutPicture.Count;
            facts.Add(new("drafts", "Drafts waiting", pipe.Drafts.ToString(Inv),
                missing > 0
                    ? $"{missing} Instagram {Plural(missing, "draft has", "drafts have")} no picture, and Instagram needs one before a post can be scheduled"
                    : "All of them are ready to schedule"));
        }

        bool Has(string id) => facts.Any(f => f.Id == id);
        string[] Ev(params string[] ids) => ids.Where(Has).ToArray();

        // ---------- rules ----------
        if (!a.HasData)
        {
            recs.Add((10, Rec("start", "Publish a few posts, then check back",
                "There are no analytics numbers yet, so there is nothing to compare. Advice gets specific once a couple of weeks of posts have been published.",
                ["Plan three posts for the coming week in the Content Studio.", "Schedule them in the calendar, then return here."],
                "high", "consistency", Ev("upcoming"),
                new AdvisorActionDto("studio", "Write a post in the Studio", SocialPlatform.Instagram, "An introduction to what we offer and what makes us different", "Get a first set of posts out", null, null))));
        }

        // 1. Timing
        if (BestDay(a) is { } timing && timing.BestLift >= 0.08)
        {
            var day = timing.Best.Day;
            var dow = Enum.Parse<DayOfWeek>(day);
            var onBest = pipe.Upcoming.Count(u => u.Date.DayOfWeek == dow);
            if (onBest == 0)
            {
                var next = NextDate(pipe.Today, dow);
                recs.Add((20, Rec("timing", $"Schedule a post for {day}",
                    $"{day}s are your strongest day for reach: {N((int)Math.Round(timing.Best.AverageReach))} on average, {SignedPercent(timing.BestLift)} against your daily average. Nothing is scheduled for the next one, {Date(next)}.",
                    ["Choose a draft that is ready, or write a new post in the Content Studio.", $"Schedule it for {day} {Date(next)} in the calendar."],
                    "high", "timing", Ev("best_day", "upcoming"),
                    new AdvisorActionDto("calendar", "Open the calendar", null, null, null, next.ToString("yyyy-MM-dd", Inv), null))));
            }
        }

        // 2. Platform gap
        var plat = a.Platforms;
        if (plat.Count == 2 && plat.All(p => p.Totals.Reach > 0))
        {
            var hi = plat.OrderByDescending(p => p.Totals.EngagementRate).First();
            var lo = plat.OrderBy(p => p.Totals.EngagementRate).First();
            var gap = hi.Totals.EngagementRate - lo.Totals.EngagementRate;
            if (gap >= 0.01)
            {
                var lower = lo.Platform;
                var steps = lower == SocialPlatform.Facebook
                    ? new[] { "Write the next Facebook post to end with a question people can answer in one sentence.", "Reuse your best Instagram ideas, but rewrite them as a conversation instead of copying the caption." }
                    : new[] { "Open with a strong first line and a clear picture.", "End with a call to action that invites people to save or share the post." };
                recs.Add((30, Rec("platform", $"Lift your {lower} engagement",
                    $"{hi.Platform} earns {Pct(hi.Totals.EngagementRate)} engagement against {Pct(lo.Totals.EngagementRate)} on {lower} over the last {days} days.",
                    steps, gap >= 0.025 ? "high" : "medium", "platform", Ev("platforms"),
                    new AdvisorActionDto("studio", $"Draft a {lower} post", lower, FollowUpTopic(top, "A question for our community"),
                        $"Start conversations on {lower}", null, null))));
            }
        }

        // 3. Trend
        if (a.Changes?.ReachPercent is { } trend)
        {
            if (trend <= -5)
            {
                recs.Add((40, Rec("trend", $"Reach is down {Math.Abs(trend).ToString("0.#", Inv)}%: refresh what you post",
                    $"Reach fell {Math.Abs(trend).ToString("0.#", Inv)}% compared with the previous {days} days.",
                    top is null
                        ? ["Post more often for the next two weeks and compare again.", "Try a different kind of post, such as a question or a behind-the-scenes picture."]
                        : [$"Make a follow-up to “{Title(top)}”, your best post.", "Try a different kind of post, such as a question or a behind-the-scenes picture."],
                    "high", "content", Ev("reach", "top_post"),
                    new AdvisorActionDto("studio", "Draft a follow-up", top?.Platform ?? SocialPlatform.Instagram, FollowUpTopic(top, "A fresh idea for our community"), null, null, null))));
            }
            else if (trend >= 5 && !(a.HasData && days >= 14 && published * 7.0 / days < 2))
            {
                recs.Add((60, Rec("momentum", "Keep your momentum",
                    $"Reach is up {trend.ToString("0.#", Inv)}% on the previous {days} days, so what you are doing is working.",
                    ["Keep to the same rhythm of posting.", "Schedule the next two weeks now so the growth does not stall."],
                    "low", "consistency", Ev("reach", "cadence"),
                    new AdvisorActionDto("calendar", "Open the calendar", null, null, null, null, null))));
            }
        }

        // 4. Cadence
        var cadenceAdvice = a.HasData && days >= 14 && perWeek < 2;
        if (cadenceAdvice)
        {
            recs.Add((35, Rec("cadence", "Post more often",
                $"You published {published} {Plural(published, "post", "posts")} in {days} days, about {perWeek.ToString("0.#", Inv)} a week.",
                ["Aim for at least three posts a week for the next month.", "Write them together in the Content Studio, then schedule them in one go in the calendar."],
                "high", "consistency", Ev("cadence"),
                new AdvisorActionDto("studio", "Write posts in the Studio", top?.Platform ?? SocialPlatform.Instagram, FollowUpTopic(top, "A weekly update for our community"), null, null, null))));
        }

        // 5. Drafts and the calendar
        var blocked = pipe.InstagramDraftsWithoutPicture.Count;
        if (pipe.Drafts > 0 && (next7Posts < 3 || blocked > 0))
        {
            var thin = next7Posts < 3;
            var steps = new List<string>();
            if (thin) steps.Add("Open the calendar and schedule the drafts that are ready.");
            if (blocked > 0)
                steps.Add($"Add a picture to “{pipe.InstagramDraftsWithoutPicture[0].Title}” first, because Instagram posts need one.");
            if (!thin) steps.Add("Then schedule it in the calendar.");
            var action = blocked > 0
                ? new AdvisorActionDto("composer", "Open that draft", null, null, null, null, pipe.InstagramDraftsWithoutPicture[0].Id)
                : new AdvisorActionDto("calendar", "Open the calendar", null, null, null, null, null);
            var why = thin
                ? $"You have {pipe.Drafts} {Plural(pipe.Drafts, "draft", "drafts")} waiting and {next7Posts} {Plural(next7Posts, "post", "posts")} scheduled for the next 7 days."
                : $"{blocked} of your {pipe.Drafts} {Plural(pipe.Drafts, "draft is", "drafts are")} Instagram {Plural(blocked, "post", "posts")} without a picture, so {Plural(blocked, "it", "they")} cannot be scheduled yet.";
            recs.Add((50, Rec("drafts", thin ? "Turn your drafts into scheduled posts" : "Add pictures to your Instagram drafts",
                why, steps, thin ? "medium" : "low", "planning", Ev("drafts", "upcoming"), action)));
        }

        // 6. Repeat the best post
        if (top is not null && a.TopPosts.Count >= 3)
        {
            recs.Add((45, Rec("top_post", $"Make more posts like “{Title(top)}”",
                $"It is your best post for engagement: {Pct(top.Metrics.EngagementRate)} on {N(top.Metrics.Reach)} reach on {top.Platform}. {Attributes(top)}",
                ["Keep what it had: the same kind of picture, the same style of call to action.", "Try the same format with a different product or story."],
                "medium", "content", Ev("top_post"),
                new AdvisorActionDto("studio", "Draft something similar", top.Platform, $"Another post in the style of “{Title(top)}”", null, null, null))));
        }

        // 7. Saves
        if (savesShare is { } share && share >= 0.12)
        {
            recs.Add((70, Rec("saves", "Make something worth saving",
                $"{Pct(share)} of Instagram engagements are saves, which suggests people keep posts they find useful.",
                ["Turn a favourite product or tip into a short how-to post.", "End it with “Save this for later”."],
                "low", "engagement", Ev("saves"),
                new AdvisorActionDto("studio", "Draft a how-to post", SocialPlatform.Instagram, "A practical tip our customers would want to save for later", null, null, null))));
        }

        var ordered = recs
            .OrderBy(r => PriorityRank(r.Rec.Priority)).ThenBy(r => r.Order)
            .Select(r => r.Rec)
            .Take(MaxRecommendations)
            .ToList();

        return new AdvisorDraft(Headline(a, ordered, enough), enough, facts, ordered, caveats);
    }

    // ---------- helpers ----------

    private static AdvisorRecommendationDto Rec(
        string id, string title, string why, IReadOnlyList<string> steps, string priority, string area, IReadOnlyList<string> evidence, AdvisorActionDto? action) =>
        new(id, title, why, steps, priority, area, evidence, action);

    private static string Headline(AnalyticsDto a, List<AdvisorRecommendationDto> recs, bool enough)
    {
        if (!a.HasData)
            return "There are no analytics numbers to learn from yet. Publish a few posts, then ask again.";

        var change = a.Changes?.ReachPercent is { } c
            ? $" ({Direction(c)} {Math.Abs(c).ToString("0.#", Inv)}% on the previous {a.Days} days)"
            : "";
        var sentence = $"Over the last {a.Days} days your reach was {N(a.Totals.Reach)}{change} and your engagement rate was {Pct(a.Totals.EngagementRate)}.";
        if (!enough) sentence += " That is not much data yet, so treat the patterns below as early hints.";
        if (recs.Count > 0 && recs[0].Priority != "low")
            sentence += $" The biggest opportunity: {LowerFirst(recs[0].Title)}.";
        else if (recs.Count > 0)
            sentence += $" Suggestion: {LowerFirst(recs[0].Title)}.";
        return sentence;
    }

    private sealed record DayInsight(WeekdayDto Best, WeekdayDto Worst, double Mean, double BestLift, double WorstLift);

    /// <summary>Needs at least five weekdays with two or more observations each, otherwise the pattern is noise.</summary>
    private static DayInsight? BestDay(AnalyticsDto a)
    {
        var usable = a.Weekdays.Where(w => w.DaysCounted >= 2).ToList();
        if (usable.Count < 5) return null;
        var totalDays = a.Weekdays.Sum(w => w.DaysCounted);
        var mean = a.Weekdays.Sum(w => w.AverageReach * w.DaysCounted) / totalDays;
        if (mean <= 0) return null;
        var best = usable.OrderByDescending(w => w.AverageReach).First();
        var worst = usable.OrderBy(w => w.AverageReach).First();
        return new DayInsight(best, worst, mean, best.AverageReach / mean - 1, worst.AverageReach / mean - 1);
    }

    private static string Attributes(TopPostDto p)
    {
        var parts = new List<string> { p.ImageName is not null ? "It had a picture" : "It had no picture" };
        parts.Add(p.HasCallToAction ? "a call to action" : "no call to action");
        parts.Add($"{p.HashtagCount} {Plural(p.HashtagCount, "hashtag", "hashtags")}");
        return string.Join(", ", parts) + ".";
    }

    private static string FollowUpTopic(TopPostDto? top, string fallback)
    {
        if (top is null) return fallback;
        var text = $"{fallback}, following up on “{Title(top)}”";
        return text.Length <= 300 ? text : fallback;
    }

    private static string Title(TopPostDto p)
    {
        var text = string.IsNullOrWhiteSpace(p.Hook) ? p.Caption : p.Hook!;
        text = text.Trim();
        return text.Length <= 70 ? text : text[..69].TrimEnd() + "…";
    }

    private static DateOnly NextDate(DateOnly today, DayOfWeek day)
    {
        for (var i = 1; i <= 7; i++)
            if (today.AddDays(i).DayOfWeek == day) return today.AddDays(i);
        return today.AddDays(1);
    }

    private static int PriorityRank(string p) => p switch { "high" => 0, "medium" => 1, _ => 2 };
    private static string N(int n) => n.ToString("N0", Inv);
    private static string Pct(double rate) => (rate * 100).ToString("0.0", Inv) + "%";
    private static string Date(DateOnly d) => d.ToString("MMM d", Inv);
    private static string Direction(double change) => change >= 0 ? "up" : "down";
    private static string SignedPercent(double lift) => (lift >= 0 ? "+" : "-") + Math.Abs(lift * 100).ToString("0", Inv) + "%";
    private static string SignedPoints(double points) => (points >= 0 ? "+" : "-") + Math.Abs(points).ToString("0.0", Inv);
    private static string Plural(int n, string one, string many) => n == 1 ? one : many;
    private static string LowerFirst(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];
}
