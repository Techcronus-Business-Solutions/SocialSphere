namespace SocialSphere.Api.Options;

/// <summary>Settings for the demo login token. The signing key comes from .env / environment variables, never from source.</summary>
public sealed class JwtOptions
{
    public const string Section = "Jwt";

    public string Issuer { get; set; } = "SocialSphere.Api";
    public string Audience { get; set; } = "SocialSphere.Web";

    /// <summary>At least 32 characters. Set Jwt__SigningKey in .env. In Development a temporary key is generated if it is missing.</summary>
    public string SigningKey { get; set; } = "";

    /// <summary>How long a login lasts before the user is asked to sign in again.</summary>
    public int ExpiryMinutes { get; set; } = 480;
}
