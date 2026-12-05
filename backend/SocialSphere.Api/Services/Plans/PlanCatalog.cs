using SocialSphere.Api.Domain;

namespace SocialSphere.Api.Services.Plans;

/// <summary>What one plan allows. Every number is checked on the server, not just shown in the page.</summary>
public sealed record PlanLimits(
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

/// <summary>One plan: its name, price and limits.</summary>
public sealed record PlanDefinition(PlanTier Tier, string Name, string Tagline, int PriceMonthlyUsd, bool Recommended, PlanLimits Limits);

/// <summary>
/// The three plans and what each one includes. The single source of truth: the register page, the "Plan &amp; usage"
/// page and every limit check read from here. Prices are in whole US dollars per month and are for show only:
/// this demo never charges anyone and never asks for card details.
///
/// To change a price or a limit, edit the numbers below and restart the API. Bigger plans always include at least
/// as much as smaller ones.
/// </summary>
public static class PlanCatalog
{
    public static readonly IReadOnlyList<PlanDefinition> All =
    [
        new(PlanTier.Demo, "Demo", "Try the whole workflow for free.", 0, false,
            new PlanLimits(
                AiRequestsPerTenMinutes: 10,
                IdeasPerGeneration: 2,
                Posts: 30,
                Campaigns: 5,
                Pictures: 20,
                ScheduledPosts: 8,
                ScheduleDays: 14,
                LivePublishing: false,
                Stories: 5,
                SlidesPerStory: 3,
                Videos: 3,
                MaxVideoMb: 25)),

        new(PlanTier.Enterprise, "Enterprise", "For a business that posts every week.", 49, true,
            new PlanLimits(
                AiRequestsPerTenMinutes: 30,
                IdeasPerGeneration: 4,
                Posts: 300,
                Campaigns: 25,
                Pictures: 300,
                ScheduledPosts: 60,
                ScheduleDays: 90,
                LivePublishing: true,
                Stories: 50,
                SlidesPerStory: 6,
                Videos: 20,
                MaxVideoMb: 50)),

        new(PlanTier.Organization, "Organization", "For brands and agencies with a lot to plan.", 149, false,
            new PlanLimits(
                AiRequestsPerTenMinutes: 100,
                IdeasPerGeneration: 4,
                Posts: 3000,
                Campaigns: 250,
                Pictures: 1500,
                ScheduledPosts: 600,
                ScheduleDays: 365,
                LivePublishing: true,
                Stories: 500,
                SlidesPerStory: 10,
                Videos: 100,
                MaxVideoMb: 100)),
    ];

    public static PlanDefinition For(PlanTier tier) => All.First(p => p.Tier == tier);

    public static PlanLimits LimitsFor(PlanTier tier) => For(tier).Limits;

    /// <summary>The next bigger plan, or null for the biggest.</summary>
    public static PlanDefinition? NextAbove(PlanTier tier) => All.FirstOrDefault(p => p.Tier > tier);

    public static bool IsKnown(PlanTier tier) => Enum.IsDefined(tier);
}
