using System.Text.Json.Serialization;

namespace SocialSphere.Api.Models;

[JsonConverter(typeof(JsonStringEnumConverter<SocialPlatform>))]
public enum SocialPlatform
{
    Instagram,
    Facebook
}

[JsonConverter(typeof(JsonStringEnumConverter<VerificationState>))]
public enum VerificationState
{
    NotVerified,
    Verified,
    Failed
}

[JsonConverter(typeof(JsonStringEnumConverter<PublishMode>))]
public enum PublishMode
{
    /// <summary>No account configured: demo content, simulated publishing.</summary>
    Demo,
    /// <summary>Account configured but live publishing is not possible right now: simulated publishing.</summary>
    Simulated,
    /// <summary>Account verified with publish permissions and live publishing enabled.</summary>
    Live
}

/// <summary>
/// Server-side record of a connected account. The access token is stored ONLY in protected
/// (encrypted) form and is never returned by any API endpoint.
/// </summary>
public sealed class StoredAccount
{
    public SocialPlatform Platform { get; set; }
    public string DisplayName { get; set; } = "";
    /// <summary>Facebook Page ID, or Instagram professional account (IG user) ID.</summary>
    public string AccountId { get; set; } = "";
    public string? ProtectedAccessToken { get; set; }
    /// <summary>
    /// The long-lived user token the Page token was made from, encrypted like the Page token. It lets the backend get a
    /// fresh Page token if the saved one stops working. Never returned by the API.
    /// </summary>
    public string? ProtectedUserToken { get; set; }
    public DateTimeOffset? TokenUpdatedAt { get; set; }
    /// <summary>When Meta says the saved token stops working, if it said. Null means no end date was reported.</summary>
    public DateTimeOffset? TokenExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public VerificationResult Verification { get; set; } = new();
}

public sealed class VerificationResult
{
    public VerificationState State { get; set; } = VerificationState.NotVerified;
    public DateTimeOffset? CheckedAt { get; set; }
    /// <summary>Name/username reported by Meta for the account (if verified).</summary>
    public string? RemoteName { get; set; }
    public List<string> GrantedPermissions { get; set; } = [];
    /// <summary>False when Meta could not tell us which permissions the token has.</summary>
    public bool PermissionsConfirmed { get; set; }
    public string? Error { get; set; }
    /// <summary>True when the check failed only because Meta couldn't be reached (offline, timeout), not because of the token.</summary>
    public bool Unreachable { get; set; }
}
