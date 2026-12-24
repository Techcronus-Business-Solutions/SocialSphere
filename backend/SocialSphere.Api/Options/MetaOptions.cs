using SocialSphere.Api.Models;

namespace SocialSphere.Api.Options;

/// <summary>
/// Bound from the "Meta" configuration section. Put AppId/AppSecret in user-secrets or
/// environment variables (Meta__AppSecret), never in appsettings.json or the Angular app.
/// </summary>
public sealed class MetaOptions
{
    public const string Section = "Meta";

    public string GraphApiBaseUrl { get; set; } = "https://graph.facebook.com";
    public string GraphApiVersion { get; set; } = "v26.0";

    /// <summary>
    /// Master switch. While false (the default) every publish is simulated, even for verified
    /// accounts, so the demo can never post to a real page by accident.
    /// </summary>
    public bool LivePublishingEnabled { get; set; }

    /// <summary>Optional. Enables debug_token permission checks and appsecret_proof.</summary>
    public string? AppId { get; set; }

    /// <summary>Optional. Secret. Backend only.</summary>
    public string? AppSecret { get; set; }

    public int TimeoutSeconds { get; set; } = 20;

    /// <summary>Where Meta takes video files (Meta__UploadBaseUrl). Only changed for testing.</summary>
    public string UploadBaseUrl { get; set; } = "https://rupload.facebook.com";

    /// <summary>How long to wait for Instagram to prepare a video before giving up, in seconds (Meta__VideoWaitSeconds). 10 minutes by default.</summary>
    public int VideoWaitSeconds { get; set; } = 600;

    /// <summary>Check on a video every this many seconds instead of the usual "often at first, then less" (Meta__PollSeconds). For testing.</summary>
    public int? PollSeconds { get; set; }

    /// <summary>
    /// Which optional features people may turn on for their accounts, separated by commas (Meta__Features): comments, messages,
    /// profile, cover, insights, delete. Each one asks Facebook for more permissions. Before other businesses can use a feature,
    /// Meta has to approve its permissions for your app, so list only the approved ones once real customers sign up. Empty means none.
    /// </summary>
    public string Features { get; set; } = "comments,messages,profile,cover,insights,delete";

    public bool Offers(string feature) =>
        Features.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(feature, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// How often, in hours, the server re-checks every saved Facebook token and renews the ones that are running out
    /// (Meta__TokenCheckHours). 0 turns the background check off. The check on sign-in stays on either way.
    /// </summary>
    public int TokenCheckHours { get; set; } = 6;

    /// <summary>
    /// How old, in hours, an account's statistics may get before the server fetches them again (Meta__StatsHours). 12 by default,
    /// 0 fetches them only when somebody presses "Update now".
    /// </summary>
    public int StatsHours { get; set; } = 12;

    public int EffectiveStatsHours => Math.Clamp(StatsHours, 0, 168);

    /// <summary>A token that stops working within this many days is renewed (Meta__RenewBeforeDays).</summary>
    public int RenewBeforeDays { get; set; } = 14;

    /// <summary>
    /// The address people open SocialSphere at (the Angular app). "Connect with Facebook" builds its return address from it
    /// and sends the browser back to the Social accounts page there (Meta__AppUrl).
    /// </summary>
    public string AppUrl { get; set; } = "http://localhost:4200";

    /// <summary>
    /// Optional. The address Facebook sends people back to after they approve. It must match an entry in the Meta app's
    /// "Valid OAuth Redirect URIs" exactly. When empty it is AppUrl + /api/accounts/facebook/connect/callback (Meta__OAuthRedirectUri).
    /// </summary>
    public string? OAuthRedirectUri { get; set; }

    /// <summary>
    /// Optional. Only for Meta apps that use Facebook Login for Business: the configuration ID, which replaces the list of
    /// permissions in the login dialog (Meta__LoginConfigId).
    /// </summary>
    public string? LoginConfigId { get; set; }

    /// <summary>How long a Facebook login (and the Page choice that follows it) may take, in seconds. Default 600 (Meta__LoginSeconds).</summary>
    public int LoginSeconds { get; set; } = 600;

    public int EffectiveLoginSeconds => Math.Clamp(LoginSeconds, 5, 3600);

    /// <summary>The permissions asked for in the login dialog: enough to list Pages, post to them and read their engagement.</summary>
    public const string LoginScopes = "pages_show_list,pages_manage_posts,pages_read_engagement";

    /// <summary>
    /// The permissions asked for when connecting Instagram: list the Pages (the Instagram account hangs off a Page), read
    /// them, and publish to the linked Instagram professional account.
    /// </summary>
    public const string InstagramLoginScopes = "pages_show_list,pages_read_engagement,instagram_basic,instagram_content_publish";

    /// <summary>
    /// Optional. The public https address of this API, for example the address a tunnel gives you
    /// (Meta__PublicBaseUrl). Instagram downloads each picture itself, so it can only be given a picture at an address
    /// the whole internet can reach; Facebook posts don't need this because the picture is uploaded to Meta directly.
    /// </summary>
    public string? PublicBaseUrl { get; set; }

    /// <summary>The public address without a trailing slash, or null when it isn't set or isn't an https address.</summary>
    public string? EffectivePublicBaseUrl =>
        Uri.TryCreate(PublicBaseUrl?.Trim(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(u.Query) && string.IsNullOrEmpty(u.Fragment)
            ? u.GetLeftPart(UriPartial.Path).TrimEnd('/')
            : null;

    /// <summary>The login permissions for a platform: what to list in the dialog when no configuration ID is set.</summary>
    public static string ScopesFor(SocialPlatform platform) => platform == SocialPlatform.Instagram ? InstagramLoginScopes : LoginScopes;

    /// <summary>The address of the Angular app without a trailing slash, or null if Meta__AppUrl isn't a web address.</summary>
    public string? EffectiveAppUrl =>
        Uri.TryCreate(AppUrl?.Trim(), UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && string.IsNullOrEmpty(u.Query) && string.IsNullOrEmpty(u.Fragment)
            ? u.GetLeftPart(UriPartial.Path).TrimEnd('/')
            : null;

    /// <summary>The callback address given to Facebook, or null when neither it nor AppUrl is a usable web address.</summary>
    public string? EffectiveRedirectUri
    {
        get
        {
            var explicitUri = OAuthRedirectUri?.Trim();
            if (!string.IsNullOrEmpty(explicitUri))
                return Uri.TryCreate(explicitUri, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? explicitUri : null;
            return EffectiveAppUrl is { } app ? app + "/api/accounts/facebook/connect/callback" : null;
        }
    }

    public int EffectiveTokenCheckHours => Math.Clamp(TokenCheckHours, 0, 168);
    public int EffectiveRenewBeforeDays => Math.Clamp(RenewBeforeDays, 1, 60);

    public bool HasAppCredentials => !string.IsNullOrWhiteSpace(AppId) && !string.IsNullOrWhiteSpace(AppSecret);
}
