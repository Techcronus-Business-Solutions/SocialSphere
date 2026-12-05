namespace SocialSphere.Api.Options;

/// <summary>
/// Bound from the "OpenAI" configuration section. The key is read only by the backend and is never sent to
/// the browser. With no key the Content Studio uses a built-in writer and labels everything it makes as demo content.
/// </summary>
public sealed class OpenAiOptions
{
    public const string Section = "OpenAI";

    /// <summary>Secret. Put it in .env (OpenAI__ApiKey) or user-secrets, never in appsettings.json.</summary>
    public string? ApiKey { get; set; }

    public string Model { get; set; } = "gpt-4o-mini";

    /// <summary>Change only to use an OpenAI-compatible gateway. Must end up at ".../v1".</summary>
    public string BaseUrl { get; set; } = "https://api.openai.com/v1";

    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>
    /// Leave unset to let each user's plan decide (10, 30 or 100 AI requests per ten minutes). Setting it overrides every
    /// plan with one number, which protects a shared API key from runaway use.
    /// </summary>
    public int? RequestsPerTenMinutes { get; set; }

    public bool HasApiKey => !string.IsNullOrWhiteSpace(ApiKey);
}
