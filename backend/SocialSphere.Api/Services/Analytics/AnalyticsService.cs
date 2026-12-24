using Microsoft.EntityFrameworkCore;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Infrastructure;
using SocialSphere.Api.Models;
using SocialSphere.Api.Persistence;
using SocialSphere.Api.Services.Media;

namespace SocialSphere.Api.Services.Analytics;

/// <summary>
/// Builds the analytics for the signed-in user. Everything is read from the user's own rows and summed in memory
/// (a few hundred rows at most), so the rules are easy to read and the same code feeds the Growth Advisor.
/// </summary>
public sealed class AnalyticsService(AppDbContext db, CurrentUser current, StatsSync stats, StatsJobs jobs, TimeProvider time)
{
    public static readonly IReadOnlyList<int> AllowedDays = [7, 14, 30];

    /// <summary>How far back rows are loaded: the longest period (30 days), the period before it, and slack for stale data.</summary>
    private const int LoadWindowDays = 130;

    private static readonly string[] WeekdayOrder = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];

    public async Task<AnalyticsDto?> GetAsync(int days, SocialPlatform? platform, CancellationToken ct)
    {
        var uid = current.Id;
        var userZone = await db.Users.Where(u => u.Id == uid).Select(u => u.TimeZone).FirstOrDefaultAsync(ct);
        if (userZone is null) return null;

        var zone = TimeZones.FindOrUtc(userZone);
        var nowUtc = time.GetUtcNow().UtcDateTime;
        var yesterday = TimeZones.LocalDate(nowUtc, zone).AddDays(-1);
        var earliest = yesterday.AddDays(-LoadWindowDays);

        var loaded = await db.AnalyticsRecords
            .Where(a => a.UserId == uid && a.Date >= earliest && a.Date <= yesterday)
            .Select(a => new Row(a.Date, a.Platform, a.PostId, a.Reach, a.Impressions, a.Engagements, a.Likes, a.Comments,
                a.Shares, a.Saves, a.Clicks, a.FollowersGained, a.IsSample))
            .ToListAsync(ct);

        // Real numbers and sample numbers are never mixed: as soon as there are real ones, the samples are left out.
        var real = loaded.Any(r => !r.IsSample) || await db.RemotePosts.AnyAsync(p => p.UserId == uid && p.HasNumbers, ct);
        if (real) loaded = loaded.Where(r => !r.IsSample).ToList();

        var rows = platform is { } only ? loaded.Where(r => r.Platform == only).ToList() : loaded;
        var account = rows.Where(r => r.PostId == null).ToList();

        DateOnly? latest = account.Count > 0 ? account.Max(r => r.Date) : null;
        var to = latest ?? yesterday;
        var from = to.AddDays(-(days - 1));

        var currentRows = account.Where(r => r.Date >= from && r.Date <= to).ToList();
        var totals = Sum(currentRows);

        // The previous period is only used when every day of it is present for every platform that has current data.
        var previousTo = from.AddDays(-1);
        var previousFrom = previousTo.AddDays(-(days - 1));
        var previousRows = account.Where(r => r.Date >= previousFrom && r.Date <= previousTo).ToList();
        string? unavailable = null;
        if (currentRows.Count == 0) unavailable = "There are no numbers in this period yet.";
        else if (!Covers(previousRows, currentRows.Select(r => r.Platform).Distinct(), days))
            unavailable = "There is not enough earlier data to compare with.";
        var hasPrevious = unavailable is null;
        var previous = hasPrevious ? Sum(previousRows) : null;

        var platforms = currentRows
            .GroupBy(r => r.Platform)
            .OrderBy(g => g.Key)
            .Select(g => new PlatformBreakdownDto(
                g.Key,
                Sum(g),
                hasPrevious ? Sum(previousRows.Where(r => r.Platform == g.Key)) : null))
            .ToList();

        var daily = currentRows
            .OrderBy(r => r.Date).ThenBy(r => r.Platform)
            .Select(r => new DailyPointDto(r.Date, r.Platform, r.Reach, r.Impressions, r.Engagements, r.Clicks, r.FollowersGained))
            .ToList();

        var remote = real ? await RemoteAsync(uid, platform, zone, from, to, ct) : null;
        var (posts, withoutData) = remote is null
            ? await TopPostsAsync(uid, platform, rows, zone, from, to, ct)
            : (remote.Top, remote.All - remote.Top.Count);

        return new AnalyticsDto(
            TimeZone: TimeZones.IanaId(zone),
            From: from, To: to, Days: days, Platform: platform,
            HasData: currentRows.Count > 0,
            LatestDataDate: latest,
            // Meta needs up to two days to finish counting, so real numbers are only old after that.
            IsStale: latest is { } l && l < (real ? yesterday.AddDays(-2) : yesterday),
            IsSample: currentRows.Count > 0 && currentRows.All(r => r.IsSample),
            IncludesSample: currentRows.Any(r => r.IsSample) && !currentRows.All(r => r.IsSample),
            Totals: totals,
            PreviousFrom: hasPrevious ? previousFrom : null,
            PreviousTo: hasPrevious ? previousTo : null,
            Previous: previous,
            Changes: previous is null ? null : Compare(totals, previous),
            PreviousUnavailableReason: unavailable,
            Daily: daily,
            Platforms: platforms,
            Weekdays: Weekdays(currentRows),
            TopPosts: posts,
            PublishedPosts: posts.Count + withoutData,
            PublishedPostsWithoutData: remote is null ? withoutData : remote.WithoutNumbers,
            GeneratedAtUtc: new DateTimeOffset(nowUtc, TimeSpan.Zero),
            Mix: remote?.Mix ?? new ReactionMixDto(totals.Likes, totals.Comments, totals.Shares, totals.Saves, false),
            BestTimes: remote?.BestTimes ?? [],
            Channels: await stats.ChannelsAsync(ct),
            Updating: jobs.IsRunning(uid));
    }

    private sealed record Remote(List<TopPostDto> Top, int All, int WithoutNumbers, ReactionMixDto Mix, IReadOnlyList<BestTimeDto> BestTimes);

    /// <summary>What the posts on the real accounts say: the best ones, how people reacted, and the times of day that worked.</summary>
    private async Task<Remote> RemoteAsync(Guid uid, SocialPlatform? platform, TimeZoneInfo zone, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var all = await db.RemotePosts.Where(p => p.UserId == uid).ToListAsync(ct);
        if (platform is { } only) all = all.Where(p => p.Platform == only).ToList();

        // The days in the numbers end at midnight Pacific time, which is later than midnight here for most people, so the newest
        // posts are included up to now.
        var startUtc = TimeZones.ToUtc(from, TimeOnly.MinValue, zone);
        var period = all.Where(p => p.PublishedAtUtc >= startUtc && (to >= TimeZones.LocalDate(time.GetUtcNow().UtcDateTime, zone).AddDays(-3) || TimeZones.LocalDate(p.PublishedAtUtc, zone) <= to)).ToList();

        var ids = period.Where(p => p.PostId != null).Select(p => p.PostId!.Value).ToList();
        var ours = (await db.Posts.Where(p => p.UserId == uid && ids.Contains(p.Id)).ToListAsync(ct)).ToDictionary(p => p.Id);
        var campaigns = (await db.Campaigns.Where(c => c.UserId == uid).Select(c => new { c.Id, c.Name }).ToListAsync(ct)).ToDictionary(c => c.Id, c => c.Name);

        var top = period.Where(p => p.HasNumbers || Reactions(p) > 0)
            .OrderByDescending(Reactions).ThenByDescending(p => p.Reach).ThenByDescending(p => p.PublishedAtUtc)
            .Take(12)
            .Select(p =>
            {
                var post = p.PostId is { } id ? ours.GetValueOrDefault(id) : null;
                return new TopPostDto(post?.Id, p.Id, p.Kind, p.Permalink, p.Platform, post is null || string.IsNullOrWhiteSpace(post.Hook) ? null : post.Hook.Trim(),
                    Snippet(post?.Caption ?? p.Text, 160), MediaStore.ValidImageOrNull(post?.ImagePath), post?.ImageAltText,
                    post?.CampaignId is { } cid && campaigns.TryGetValue(cid, out var name) ? name : null,
                    new DateTimeOffset(DateTime.SpecifyKind(p.PublishedAtUtc, DateTimeKind.Utc)), !string.IsNullOrWhiteSpace(post?.CallToAction),
                    post?.Hashtags.Count ?? p.Text.Count(c => c == '#'),
                    new MetricTotalsDto(p.Reach, p.Views, Reactions(p), p.Likes, p.Comments, p.Shares, p.Saves, p.Clicks, 0, Rate(Reactions(p), p.Reach)), false);
            })
            .ToList();

        var mix = new ReactionMixDto(period.Sum(p => p.Likes), period.Sum(p => p.Comments), period.Sum(p => p.Shares), period.Sum(p => p.Saves), true);
        return new Remote(top, period.Count, period.Count(p => !p.HasNumbers), mix, BestTimes(all, zone));
    }

    /// <summary>
    /// Three-hour parts of the day whose posts got clearly more engagement than the average post. Says nothing with fewer than
    /// eight posts, or for a part of the day with fewer than two: that would be guessing.
    /// </summary>
    private static List<BestTimeDto> BestTimes(List<RemotePost> all, TimeZoneInfo zone)
    {
        var posts = all.Where(p => p.HasNumbers && p.Kind != "story").ToList();
        if (posts.Count < 8) return [];
        var average = posts.Average(Reactions);
        if (average <= 0) return [];
        return posts
            .GroupBy(p => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(p.PublishedAtUtc, DateTimeKind.Utc), zone).Hour / 3 * 3)
            .Where(g => g.Count() >= 2)
            .Select(g => new BestTimeDto(g.Key, g.Key + 3, g.Count(), Math.Round(g.Average(Reactions), 1), Math.Round((g.Average(Reactions) / average - 1) * 100)))
            .Where(b => b.Lift >= 5)
            .OrderByDescending(b => b.Lift)
            .Take(3)
            .ToList();
    }

    private static int Reactions(RemotePost p) => p.Likes + p.Comments + p.Shares + p.Saves;

    // ---------- pieces ----------

    private async Task<(List<TopPostDto> Posts, int WithoutData)> TopPostsAsync(
        Guid uid, SocialPlatform? platform, List<Row> rows, TimeZoneInfo zone, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var startUtc = TimeZones.ToUtc(from, TimeOnly.MinValue, zone);
        var endUtc = TimeZones.ToUtc(to.AddDays(1), TimeOnly.MinValue, zone);

        var published = await db.Posts
            .Where(p => p.UserId == uid && p.PublishedAtUtc != null && p.PublishedAtUtc >= startUtc && p.PublishedAtUtc < endUtc)
            .Select(p => new PostInfo(p.Id, p.Platform, p.Hook, p.Caption, p.ImagePath, p.ImageAltText, p.CampaignId,
                p.PublishedAtUtc, p.CallToAction, p.Hashtags, p.IsSample))
            .ToListAsync(ct);
        if (platform is { } only) published = published.Where(p => p.Platform == only).ToList();

        var campaignNames = (await db.Campaigns.Where(c => c.UserId == uid).Select(c => new { c.Id, c.Name }).ToListAsync(ct))
            .ToDictionary(c => c.Id, c => c.Name);

        var perPost = rows.Where(r => r.PostId != null).GroupBy(r => r.PostId!.Value).ToDictionary(g => g.Key, g => Sum(g));

        var result = new List<TopPostDto>();
        foreach (var p in published)
        {
            if (!perPost.TryGetValue(p.Id, out var metrics)) continue;
            result.Add(new TopPostDto(
                PostId: p.Id,
                RemoteId: null,
                Kind: "photo",
                Link: null,
                Platform: p.Platform,
                Hook: string.IsNullOrWhiteSpace(p.Hook) ? null : p.Hook.Trim(),
                Caption: Snippet(p.Caption, 160),
                ImageName: MediaStore.ValidImageOrNull(p.ImagePath),
                ImageAltText: p.ImageAltText,
                CampaignName: p.CampaignId is { } cid && campaignNames.TryGetValue(cid, out var name) ? name : null,
                PublishedAtUtc: new DateTimeOffset(DateTime.SpecifyKind(p.PublishedAtUtc ?? DateTime.UnixEpoch, DateTimeKind.Utc), TimeSpan.Zero),
                HasCallToAction: !string.IsNullOrWhiteSpace(p.CallToAction),
                HashtagCount: p.Hashtags?.Count ?? 0,
                Metrics: metrics,
                IsSample: p.IsSample));
        }

        var ordered = result.OrderByDescending(r => r.Metrics.Engagements).ThenByDescending(r => r.PublishedAtUtc).Take(12).ToList();
        return (ordered, published.Count - result.Count);
    }

    private static List<WeekdayDto> Weekdays(List<Row> currentRows)
    {
        // First add the platforms up for each calendar day, then average those days by day of the week.
        var perDay = currentRows
            .GroupBy(r => r.Date)
            .Select(g => (Date: g.Key, Reach: g.Sum(x => x.Reach), Engagements: g.Sum(x => x.Engagements)))
            .ToList();

        return WeekdayOrder.Select(name =>
        {
            var dayOfWeek = Enum.Parse<DayOfWeek>(name);
            var matching = perDay.Where(d => d.Date.DayOfWeek == dayOfWeek).ToList();
            if (matching.Count == 0) return new WeekdayDto(name, 0, 0, 0, 0);
            var reach = matching.Sum(d => d.Reach);
            var engagements = matching.Sum(d => d.Engagements);
            return new WeekdayDto(
                name,
                Math.Round((double)reach / matching.Count, 1),
                Math.Round((double)engagements / matching.Count, 1),
                Rate(engagements, reach),
                matching.Count);
        }).ToList();
    }

    private static bool Covers(List<Row> previousRows, IEnumerable<SocialPlatform> platforms, int days) =>
        platforms.All(p => previousRows.Where(r => r.Platform == p).Select(r => r.Date).Distinct().Count() >= days);

    private static MetricTotalsDto Sum(IEnumerable<Row> rows)
    {
        int reach = 0, impressions = 0, engagements = 0, likes = 0, comments = 0, shares = 0, saves = 0, clicks = 0, followers = 0;
        foreach (var r in rows)
        {
            reach += r.Reach; impressions += r.Impressions; engagements += r.Engagements; likes += r.Likes;
            comments += r.Comments; shares += r.Shares; saves += r.Saves; clicks += r.Clicks; followers += r.FollowersGained;
        }
        return new MetricTotalsDto(reach, impressions, engagements, likes, comments, shares, saves, clicks, followers, Rate(engagements, reach));
    }

    private static MetricChangesDto Compare(MetricTotalsDto now, MetricTotalsDto before) => new(
        Change(now.Reach, before.Reach),
        Change(now.Impressions, before.Impressions),
        Change(now.Engagements, before.Engagements),
        Change(now.Clicks, before.Clicks),
        Change(now.FollowersGained, before.FollowersGained),
        before.Reach > 0 ? Math.Round((now.EngagementRate - before.EngagementRate) * 100, 2) : null);

    private static double Rate(int engagements, int reach) => reach > 0 ? Math.Round((double)engagements / reach, 4) : 0;

    private static double? Change(int current, int previous) =>
        previous > 0 ? Math.Round((current - (double)previous) / previous * 100, 1) : null;

    private static string Snippet(string text, int max)
    {
        var flat = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return flat.Length <= max ? flat : flat[..(max - 1)].TrimEnd() + "…";
    }

    private sealed record Row(
        DateOnly Date, SocialPlatform Platform, Guid? PostId, int Reach, int Impressions, int Engagements, int Likes,
        int Comments, int Shares, int Saves, int Clicks, int FollowersGained, bool IsSample);

    private sealed record PostInfo(
        Guid Id, SocialPlatform Platform, string? Hook, string Caption, string? ImagePath, string? ImageAltText, Guid? CampaignId,
        DateTime? PublishedAtUtc, string? CallToAction, List<string>? Hashtags, bool IsSample);
}
