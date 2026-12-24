using SocialSphere.Api.Domain;

namespace SocialSphere.Api.Models;

/// <summary>
/// The numbers for one slice of time. Engagements are likes + comments + shares + saves, and the engagement rate is
/// engagements divided by reach (0.052 means 5.2%), the same definition the dashboard uses.
/// </summary>
public sealed record MetricTotalsDto(
    int Reach,
    int Impressions,
    int Engagements,
    int Likes,
    int Comments,
    int Shares,
    int Saves,
    int Clicks,
    int FollowersGained,
    double EngagementRate);

/// <summary>Change against the previous period. Percent values are null when the earlier figure was zero.</summary>
public sealed record MetricChangesDto(
    double? ReachPercent,
    double? ImpressionsPercent,
    double? EngagementsPercent,
    double? ClicksPercent,
    double? FollowersGainedPercent,
    /// <summary>Difference in engagement rate in percentage points (0.4 means 5.0% became 5.4%).</summary>
    double? EngagementRatePoints);

public sealed record DailyPointDto(DateOnly Date, SocialPlatform Platform, int Reach, int Impressions, int Engagements, int Clicks, int FollowersGained);

public sealed record PlatformBreakdownDto(SocialPlatform Platform, MetricTotalsDto Totals, MetricTotalsDto? Previous);

/// <summary>Average per calendar day for one day of the week. Day is the English name, Monday first.</summary>
public sealed record WeekdayDto(string Day, double AverageReach, double AverageEngagements, double EngagementRate, int DaysCounted);

/// <summary>
/// Whether a channel's real statistics are being collected, and what to do when they aren't.
/// </summary>
/// <param name="On">The account allows it and numbers are fetched.</param>
/// <param name="TurnOn">The feature to turn on, when that is all that is missing.</param>
/// <param name="Note">Why numbers are missing, when they are.</param>
public sealed record StatsChannelDto(
    SocialPlatform Platform, string? Name, bool Connected, bool On, string? TurnOn, int? Followers, DateTimeOffset? UpdatedAt, string? Note);

/// <summary>How people reacted. Real numbers are those of the posts published in the period, up to now.</summary>
/// <param name="FromPosts">True when they are counted on the period's posts rather than day by day.</param>
public sealed record ReactionMixDto(int Likes, int Comments, int Shares, int Saves, bool FromPosts);

/// <summary>A part of the day in which posts did well, in the person's own time.</summary>
/// <param name="FromHour">0 to 23.</param>
/// <param name="Lift">How much more engagement than the average post, in percent.</param>
public sealed record BestTimeDto(int FromHour, int ToHour, int Posts, double AverageEngagements, double Lift);

/// <param name="PostId">The SocialSphere post, when it was made here.</param>
/// <param name="RemoteId">The row holding a real post's numbers; its picture is at /api/analytics/posts/{id}/picture.</param>
/// <param name="Kind">photo | album | video | reel | story | text</param>
public sealed record TopPostDto(
    Guid? PostId,
    Guid? RemoteId,
    string Kind,
    string? Link,
    SocialPlatform Platform,
    string? Hook,
    string Caption,
    string? ImageName,
    string? ImageAltText,
    string? CampaignName,
    DateTimeOffset PublishedAtUtc,
    bool HasCallToAction,
    int HashtagCount,
    MetricTotalsDto Metrics,
    bool IsSample);

/// <summary>
/// Analytics for the signed-in user over the last N days that have data (platforms report with a delay, so the range
/// ends on the latest day with numbers, never later than yesterday in the user's time zone). As soon as there are real numbers
/// from a connected account, sample numbers are left out completely; the two are never added together.
/// </summary>
public sealed record AnalyticsDto(
    string TimeZone,
    DateOnly From,
    DateOnly To,
    int Days,
    SocialPlatform? Platform,
    bool HasData,
    /// <summary>The last day that has numbers, or null when there are none.</summary>
    DateOnly? LatestDataDate,
    /// <summary>True when the latest numbers are older than yesterday (for example sample data seeded some days ago).</summary>
    bool IsStale,
    /// <summary>Every figure shown comes from seeded sample analytics.</summary>
    bool IsSample,
    /// <summary>Some, but not all, of the figures are sample analytics.</summary>
    bool IncludesSample,
    MetricTotalsDto Totals,
    DateOnly? PreviousFrom,
    DateOnly? PreviousTo,
    MetricTotalsDto? Previous,
    MetricChangesDto? Changes,
    /// <summary>Why there is no comparison, when there is none.</summary>
    string? PreviousUnavailableReason,
    IReadOnlyList<DailyPointDto> Daily,
    IReadOnlyList<PlatformBreakdownDto> Platforms,
    IReadOnlyList<WeekdayDto> Weekdays,
    /// <summary>Posts published in the period, best engagement first. Their numbers are counted up to the latest data day.</summary>
    IReadOnlyList<TopPostDto> TopPosts,
    int PublishedPosts,
    int PublishedPostsWithoutData,
    DateTimeOffset GeneratedAtUtc,
    ReactionMixDto Mix,
    /// <summary>The parts of the day that worked best, best first. Empty until there are enough posts to say.</summary>
    IReadOnlyList<BestTimeDto> BestTimes,
    IReadOnlyList<StatsChannelDto> Channels,
    /// <summary>New numbers are being fetched right now.</summary>
    bool Updating);

// ---------- Growth Advisor ----------

public sealed class AdvisorRequest
{
    /// <summary>14 or 30. Defaults to 30.</summary>
    public int? Days { get; set; }
}

/// <summary>One computed figure the advice rests on. These are calculated by the app, never by the AI.</summary>
public sealed record AdvisorFactDto(string Id, string Label, string Value, string? Detail);

/// <summary>
/// A button on a recommendation. Type is "studio" (open the Content Studio with this brief), "calendar" (optionally on
/// a date), or "composer" (open one post).
/// </summary>
public sealed record AdvisorActionDto(
    string Type,
    string Label,
    SocialPlatform? Platform,
    string? Topic,
    string? Objective,
    string? Date,
    Guid? PostId);

public sealed record AdvisorRecommendationDto(
    string Id,
    string Title,
    string Why,
    IReadOnlyList<string> Steps,
    /// <summary>high | medium | low</summary>
    string Priority,
    /// <summary>timing | content | platform | consistency | engagement | planning</summary>
    string Area,
    /// <summary>Ids of the facts this recommendation rests on.</summary>
    IReadOnlyList<string> Evidence,
    AdvisorActionDto? Action);

public sealed record AdvisorResultDto(
    ContentSource Source,
    string SourceLabel,
    string? Notice,
    string? Model,
    DateTimeOffset GeneratedAtUtc,
    string TimeZone,
    DateOnly? From,
    DateOnly? To,
    int Days,
    bool HasEnoughData,
    bool IsSample,
    string Headline,
    IReadOnlyList<AdvisorFactDto> Facts,
    IReadOnlyList<AdvisorRecommendationDto> Recommendations,
    IReadOnlyList<string> Caveats);
