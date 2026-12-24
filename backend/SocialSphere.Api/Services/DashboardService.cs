using Microsoft.EntityFrameworkCore;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Infrastructure;
using SocialSphere.Api.Models;
using SocialSphere.Api.Persistence;

namespace SocialSphere.Api.Services;

/// <summary>Builds the dashboard for the signed-in user from their own posts, campaigns and analytics.</summary>
public sealed class DashboardService(AppDbContext db, CurrentUser current, TimeProvider time)
{
    public async Task<DashboardDto?> BuildAsync(CancellationToken ct)
    {
        var uid = current.Id;
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == uid, ct);
        if (user is null) return null;

        var zone = TimeZones.FindOrUtc(user.TimeZone);
        var nowUtc = time.GetUtcNow().UtcDateTime;

        var counts = new DashboardCountsDto(
            Drafts: await db.Posts.CountAsync(p => p.UserId == uid && p.Status == PostStatus.Draft, ct),
            Scheduled: await db.Posts.CountAsync(p => p.UserId == uid && p.Status == PostStatus.Scheduled, ct),
            PublishedSimulated: await db.Posts.CountAsync(p => p.UserId == uid && p.Status == PostStatus.PublishedSimulated, ct),
            Published: await db.Posts.CountAsync(p => p.UserId == uid && p.Status == PostStatus.Published, ct),
            Campaigns: await db.Campaigns.CountAsync(c => c.UserId == uid, ct));

        var campaignNames = (await db.Campaigns.Where(c => c.UserId == uid)
                .Select(c => new { c.Id, c.Name }).ToListAsync(ct))
            .ToDictionary(c => c.Id, c => c.Name);

        var upcomingRows = await db.Posts
            .Where(p => p.UserId == uid && p.Status == PostStatus.Scheduled && p.ScheduledAtUtc >= nowUtc)
            .OrderBy(p => p.ScheduledAtUtc)
            .Take(5)
            .Select(p => new PostRow(p.Id, p.Platform, p.Caption, p.Hook, p.CampaignId, p.ScheduledAtUtc, p.ScheduledTimeZone, p.UpdatedAtUtc, p.IsSample))
            .ToListAsync(ct);

        var draftRows = await db.Posts
            .Where(p => p.UserId == uid && p.Status == PostStatus.Draft)
            .OrderByDescending(p => p.UpdatedAtUtc)
            .Take(3)
            .Select(p => new PostRow(p.Id, p.Platform, p.Caption, p.Hook, p.CampaignId, p.ScheduledAtUtc, p.ScheduledTimeZone, p.UpdatedAtUtc, p.IsSample))
            .ToListAsync(ct);

        var upcoming = upcomingRows.Select(r => r.ToDto(campaignNames)).ToList();

        return new DashboardDto(
            BusinessName: user.BusinessName ?? user.DisplayName,
            TimeZone: user.TimeZone,
            GeneratedAtUtc: new DateTimeOffset(nowUtc, TimeSpan.Zero),
            Counts: counts,
            NextScheduled: upcoming.FirstOrDefault(),
            Upcoming: upcoming,
            RecentDrafts: draftRows.Select(r => r.ToDto(campaignNames)).ToList(),
            Performance: await BuildPerformanceAsync(uid, zone, nowUtc, ct),
            HasSampleContent: await db.Posts.AnyAsync(p => p.UserId == uid && p.IsSample, ct)
                              || await db.AnalyticsRecords.AnyAsync(a => a.UserId == uid && a.IsSample, ct));
    }

    /// <summary>How many days Meta may be behind with real numbers.</summary>
    private const int MaxDelayDays = 3;

    private async Task<PerformanceSummaryDto?> BuildPerformanceAsync(Guid uid, TimeZoneInfo zone, DateTime nowUtc, CancellationToken ct)
    {
        // Last 7 full days (ending yesterday in the user's zone) versus the 7 days before.
        var to = TimeZones.LocalDate(nowUtc, zone).AddDays(-1);
        var from = to.AddDays(-6);
        var earliest = from.AddDays(-7 - MaxDelayDays);

        var rows = await db.AnalyticsRecords
            .Where(a => a.UserId == uid && a.PostId == null && a.Date >= earliest && a.Date <= to)
            .Select(a => new MetricRow(a.Date, a.Platform, a.Reach, a.Engagements, a.FollowersGained, a.IsSample))
            .ToListAsync(ct);
        // As soon as there are real numbers, sample numbers are left out.
        if (rows.Any(r => !r.IsSample)) rows = rows.Where(r => !r.IsSample).ToList();
        if (rows.Count == 0) return null;

        // Meta counts with a delay, so the seven days end on the last day that has real numbers.
        if (!rows[0].IsSample && rows.Max(r => r.Date) is var newest && newest < to && newest >= to.AddDays(-MaxDelayDays))
        {
            to = newest;
            from = to.AddDays(-6);
        }
        rows = rows.Where(r => r.Date >= from.AddDays(-7) && r.Date <= to).ToList();
        if (rows.Count == 0) return null;

        var current = rows.Where(r => r.Date >= from).ToList();
        var previous = rows.Where(r => r.Date < from).ToList();

        var reach = current.Sum(r => r.Reach);
        var previousReach = previous.Sum(r => r.Reach);
        var engagements = current.Sum(r => r.Engagements);
        var previousEngagements = previous.Sum(r => r.Engagements);

        var platforms = current
            .GroupBy(r => r.Platform)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var r = g.Sum(x => x.Reach);
                var e = g.Sum(x => x.Engagements);
                return new PlatformSummaryDto(g.Key, r, e, Rate(e, r), g.Sum(x => x.FollowersGained));
            })
            .ToList();

        var daily = rows
            .GroupBy(r => r.Date)
            .OrderBy(g => g.Key)
            .Select(g => new DailyMetricDto(g.Key, g.Sum(x => x.Reach), g.Sum(x => x.Engagements)))
            .ToList();

        return new PerformanceSummaryDto(
            From: from, To: to,
            Reach: reach, PreviousReach: previousReach, ReachChangePercent: Change(reach, previousReach),
            Engagements: engagements, PreviousEngagements: previousEngagements,
            EngagementChangePercent: Change(engagements, previousEngagements),
            EngagementRate: Rate(engagements, reach),
            FollowersGained: current.Sum(r => r.FollowersGained),
            Platforms: platforms, Daily: daily,
            IsSample: rows.All(r => r.IsSample));
    }

    private static double Rate(int engagements, int reach) => reach > 0 ? Math.Round((double)engagements / reach, 4) : 0;

    private static double? Change(int current, int previous) =>
        previous > 0 ? Math.Round((current - (double)previous) / previous * 100, 1) : null;

    private sealed record MetricRow(DateOnly Date, SocialPlatform Platform, int Reach, int Engagements, int FollowersGained, bool IsSample);

    private sealed record PostRow(
        Guid Id, SocialPlatform Platform, string Caption, string? Hook, Guid? CampaignId,
        DateTime? ScheduledAtUtc, string? ScheduledTimeZone, DateTime UpdatedAtUtc, bool IsSample)
    {
        public DashboardPostDto ToDto(IReadOnlyDictionary<Guid, string> campaigns) => new(
            Id, Platform, Caption, Hook,
            CampaignId is { } id && campaigns.TryGetValue(id, out var name) ? name : null,
            ScheduledAtUtc is { } s ? new DateTimeOffset(DateTime.SpecifyKind(s, DateTimeKind.Utc)) : null,
            ScheduledTimeZone,
            new DateTimeOffset(DateTime.SpecifyKind(UpdatedAtUtc, DateTimeKind.Utc)),
            IsSample);
    }
}
