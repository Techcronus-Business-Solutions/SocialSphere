using System.ComponentModel.DataAnnotations;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Services.Plans;

namespace SocialSphere.Api.Models;

/// <summary>What a plan allows, in numbers the app can show and compare.</summary>
public sealed record PlanLimitsDto(
    int AiRequestsPerTenMinutes,
    int IdeasPerGeneration,
    int Posts,
    int Campaigns,
    int Pictures,
    int ScheduledPosts,
    int ScheduleDays,
    bool LivePublishing,
    int Stories,
    int SlidesPerStory,
    int Videos,
    int MaxVideoMb);

/// <summary>A plan for the register page and the "Plan &amp; usage" page. Prices are whole US dollars per month and are simulated.</summary>
public sealed record PlanDto(PlanTier Tier, string Name, string Tagline, int PriceMonthlyUsd, bool Recommended, PlanLimitsDto Limits)
{
    public static PlanDto From(PlanDefinition p) => new(p.Tier, p.Name, p.Tagline, p.PriceMonthlyUsd, p.Recommended,
        new PlanLimitsDto(p.Limits.AiRequestsPerTenMinutes, p.Limits.IdeasPerGeneration, p.Limits.Posts, p.Limits.Campaigns,
            p.Limits.Pictures, p.Limits.ScheduledPosts, p.Limits.ScheduleDays, p.Limits.LivePublishing,
            p.Limits.Stories, p.Limits.SlidesPerStory, p.Limits.Videos, p.Limits.MaxVideoMb));
}

public sealed record UsageItemDto(string Key, string Label, int Used, int Limit);

/// <summary>The signed-in user's plan and how much of it they have used.</summary>
public sealed record PlanStatusDto(
    PlanDto Plan,
    IReadOnlyList<UsageItemDto> Usage,
    DateTimeOffset? ChangedAtUtc,
    bool CanChange,
    string? LockedReason);

public sealed class ChangePlanRequest
{
    [Required]
    public PlanTier? Plan { get; set; }

    /// <summary>Must be true when moving to a paid plan: the person confirms they understand nothing is charged.</summary>
    public bool AcknowledgeSimulatedBilling { get; set; }
}

public sealed class RegisterRequest
{
    [Required, StringLength(100, MinimumLength = 2)]
    public string DisplayName { get; set; } = "";

    [Required, EmailAddress, StringLength(254)]
    public string Email { get; set; } = "";

    /// <summary>The business or organization the account is for. Required for the Enterprise and Organization plans.</summary>
    [StringLength(120)]
    public string? OrganizationName { get; set; }

    // Length and strength are checked by PasswordRules, which words the problem for a person; 1,000 only stops absurd bodies.
    [Required, StringLength(1000)]
    public string Password { get; set; } = "";

    [Required, StringLength(64)]
    public string TimeZone { get; set; } = "";

    [Required]
    public PlanTier? Plan { get; set; }

    /// <summary>Must be true for the Enterprise and Organization plans: nothing is charged, and no card is collected.</summary>
    public bool AcknowledgeSimulatedBilling { get; set; }

    /// <summary>Fill the new workspace with the labeled sample coffee-shop content so the calendar and analytics aren't empty.</summary>
    public bool StartWithSampleContent { get; set; }
}
