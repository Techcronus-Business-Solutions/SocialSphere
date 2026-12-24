using SocialSphere.Api.Models;
using SocialSphere.Api.Options;

namespace SocialSphere.Api.Services;

/// <summary>
/// One thing SocialSphere can do with a connected account and the permissions Facebook has to grant for it. Posting is asked
/// for when an account is connected. Everything else is asked for only when the person turns it on, one feature at a time, so
/// nobody has to hand over more than they use, and a permission that isn't available can never break a working connection.
/// </summary>
public sealed record MetaFeature(string Key, SocialPlatform Platform, string Name, string Description, IReadOnlyList<string> Permissions);

public static class MetaFeatures
{
    public const string Comments = "comments";
    public const string Messages = "messages";
    public const string Profile = "profile";
    public const string Cover = "cover";
    public const string Insights = "insights";
    public const string Delete = "delete";

    public static readonly IReadOnlyList<MetaFeature> All =
    [
        new(Comments, SocialPlatform.Facebook, "Comments", "Read and answer the comments on your posts, and add a first comment.",
            ["pages_read_user_content", "pages_manage_engagement"]),
        new(Messages, SocialPlatform.Facebook, "Messages", "Read and answer your Page's Messenger messages.",
            ["pages_messaging", "pages_manage_metadata"]),
        new(Profile, SocialPlatform.Facebook, "Page details and settings", "Change your Page's description, contact details, opening hours, profile picture and settings.",
            ["pages_manage_metadata"]),
        new(Cover, SocialPlatform.Facebook, "Cover photo", "Change your Page's cover photo. Facebook asks for this one separately.",
            ["pages_manage_metadata", "business_management"]),
        new(Insights, SocialPlatform.Facebook, "Statistics", "Show your Page's real reach, views and engagement.",
            ["read_insights"]),

        new(Comments, SocialPlatform.Instagram, "Comments", "Read and answer comments, add a first comment, and turn comments on or off.",
            ["instagram_manage_comments"]),
        new(Messages, SocialPlatform.Instagram, "Messages", "Read and answer your Instagram direct messages.",
            ["instagram_manage_messages", "pages_manage_metadata"]),
        new(Insights, SocialPlatform.Instagram, "Statistics", "Show your account's real reach, views and engagement.",
            ["instagram_manage_insights"]),
        new(Delete, SocialPlatform.Instagram, "Delete posts", "Delete a post from Instagram, or delete it and post it again with a new caption.",
            ["instagram_manage_contents"]),
    ];

    public static MetaFeature? Find(SocialPlatform platform, string key) =>
        All.FirstOrDefault(f => f.Platform == platform && string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>True when the account's owner has granted everything the feature needs (or Meta wouldn't say, in which case trying is the only way to know).</summary>
    public static bool IsOn(SocialPlatform platform, string key, VerificationResult v) =>
        Find(platform, key) is { } f && v.State == VerificationState.Verified && (!v.PermissionsConfirmed || f.Permissions.All(v.GrantedPermissions.Contains));

    /// <summary>The permissions a feature still lacks. Empty when Meta wouldn't say what was granted.</summary>
    private static IReadOnlyList<string> Missing(MetaFeature f, VerificationResult? v) =>
        v is { PermissionsConfirmed: true } ? [.. f.Permissions.Where(p => !v.GrantedPermissions.Contains(p))] : [];

    /// <summary>
    /// Everything to ask for in one login: what posting needs, the features being turned on now, and those that are on
    /// already (the login replaces the saved access, so leaving them out would switch them off).
    /// </summary>
    public static string ScopesFor(SocialPlatform platform, IEnumerable<string> turnOn, VerificationResult? now, MetaOptions options)
    {
        var scopes = new List<string>(MetaOptions.ScopesFor(platform).Split(','));
        foreach (var f in All.Where(f => f.Platform == platform && options.Offers(f.Key)))
        {
            var already = now is { PermissionsConfirmed: true } && f.Permissions.All(now.GrantedPermissions.Contains);
            if (already || turnOn.Contains(f.Key, StringComparer.OrdinalIgnoreCase)) scopes.AddRange(f.Permissions);
        }
        return string.Join(',', scopes.Distinct());
    }

    public static IReadOnlyList<AccountFeatureDto> Describe(SocialPlatform platform, VerificationResult? v, MetaOptions options) =>
        [.. All.Where(f => f.Platform == platform)
            .Select(f => new AccountFeatureDto(f.Key, f.Name, f.Description, v is not null && IsOn(platform, f.Key, v), options.Offers(f.Key), Missing(f, v)))
            .Where(f => f.On || f.Offered)];
}
