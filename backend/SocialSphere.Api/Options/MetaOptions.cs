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

    public bool HasAppCredentials => !string.IsNullOrWhiteSpace(AppId) && !string.IsNullOrWhiteSpace(AppSecret);
}
