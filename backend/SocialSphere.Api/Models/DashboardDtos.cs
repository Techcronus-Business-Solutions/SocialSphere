namespace SocialSphere.Api.Models;

/// <summary>A scheduled time is always sent as the exact UTC instant plus the IANA zone it was chosen in, so the UI never has to guess.</summary>
public sealed record DashboardPostDto(
    Guid Id,
    SocialPlatform Platform,
    string Caption,
    string? Hook,
    string? CampaignName,
    DateTimeOffset? ScheduledAtUtc,
    string? ScheduledTimeZone,
    DateTimeOffset UpdatedAtUtc,
    bool IsSample);

public sealed record DashboardCountsDto(int Drafts, int Scheduled, int PublishedSimulated, int Published, int Campaigns);

public sealed record DailyMetricDto(DateOnly Date, int Reach, int Engagements);

public sealed record PlatformSummaryDto(SocialPlatform Platform, int Reach, int Engagements, double EngagementRate, int FollowersGained);

/// <summary>Reach and engagement over the last 7 full days, compared with the 7 days before.</summary>
public sealed record PerformanceSummaryDto(
    DateOnly From,
    DateOnly To,
    int Reach,
    int PreviousReach,
    double? ReachChangePercent,
    int Engagements,
    int PreviousEngagements,
    double? EngagementChangePercent,
    double EngagementRate,
    int FollowersGained,
    IReadOnlyList<PlatformSummaryDto> Platforms,
    IReadOnlyList<DailyMetricDto> Daily,
    /// <summary>True when every figure comes from seeded sample analytics. The UI must label it.</summary>
    bool IsSample);

public sealed record DashboardDto(
    string BusinessName,
    string TimeZone,
    DateTimeOffset GeneratedAtUtc,
    DashboardCountsDto Counts,
    DashboardPostDto? NextScheduled,
    IReadOnlyList<DashboardPostDto> Upcoming,
    IReadOnlyList<DashboardPostDto> RecentDrafts,
    PerformanceSummaryDto? Performance,
    bool HasSampleContent);
