using SocialPlatform = SocialSphere.Api.Models.SocialPlatform;

namespace SocialSphere.Api.Services;

/// <summary>Per-platform limits and the permissions needed to publish.</summary>
public static class PlatformRules
{
    public const int InstagramCaptionLimit = 2_200;
    public const int InstagramMaxHashtags = 30;
    public const int FacebookPostLimit = 63_206;

    // Instagram API with Facebook Login (graph.facebook.com, IG professional account linked to a Page).
    public static readonly IReadOnlyList<string> InstagramPermissions =
        ["instagram_basic", "instagram_content_publish"];

    // Publishing to a Facebook Page with a Page access token.
    public static readonly IReadOnlyList<string> FacebookPermissions =
        ["pages_manage_posts", "pages_read_engagement"];

    public static IReadOnlyList<string> RequiredPermissions(SocialPlatform p) =>
        p == SocialPlatform.Instagram ? InstagramPermissions : FacebookPermissions;

    public static int CharacterLimit(SocialPlatform p) =>
        p == SocialPlatform.Instagram ? InstagramCaptionLimit : FacebookPostLimit;

    public static int CountHashtags(string text) =>
        System.Text.RegularExpressions.Regex.Matches(text, @"(?<!\w)#[\p{L}\p{N}_]+").Count;

    /// <summary>Returns blocking problems with the post text for the platform.</summary>
    public static List<string> ValidateText(SocialPlatform p, string text)
    {
        var errors = new List<string>();
        var limit = CharacterLimit(p);
        if (text.Length > limit)
            errors.Add($"{p} posts are limited to {limit:N0} characters (this one has {text.Length:N0}).");
        if (p == SocialPlatform.Instagram && CountHashtags(text) > InstagramMaxHashtags)
            errors.Add($"Instagram allows at most {InstagramMaxHashtags} hashtags per caption.");
        return errors;
    }
}
