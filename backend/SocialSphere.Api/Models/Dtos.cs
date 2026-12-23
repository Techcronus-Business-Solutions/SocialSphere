using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SocialSphere.Api.Models;

// ---------- Accounts ----------

/// <summary>
/// What the Angular app is allowed to know about an account. Deliberately contains no token,
/// no token fragment and no app secret: only booleans and public metadata.
/// </summary>
public sealed record AccountStatusDto(
    SocialPlatform Platform,
    bool Configured,
    string? DisplayName,
    string? AccountId,
    bool HasAccessToken,
    DateTimeOffset? TokenUpdatedAt,
    VerificationState Verification,
    DateTimeOffset? VerifiedAt,
    string? RemoteName,
    IReadOnlyList<string> RequiredPermissions,
    IReadOnlyList<string> GrantedPermissions,
    IReadOnlyList<string> MissingPermissions,
    bool PermissionsConfirmed,
    PublishMode PublishMode,
    IReadOnlyList<string> Notices);

public sealed class SaveAccountRequest
{
    [Required, StringLength(100, MinimumLength = 1)]
    public string DisplayName { get; set; } = "";

    [Required, RegularExpression(@"^\d{5,30}$", ErrorMessage = "Account ID must be the numeric ID from Meta (5–30 digits).")]
    public string AccountId { get; set; } = "";

    /// <summary>Write-only. Omit or leave empty to keep the token already stored on the server.</summary>
    [StringLength(4096)]
    public string? AccessToken { get; set; }
}

// ---------- Publishing ----------

public sealed class PublishRequest
{
    [Required]
    public SocialPlatform Platform { get; set; }

    /// <summary>Final post text (caption for Instagram, message for Facebook), including hashtags.</summary>
    [Required, StringLength(63_206, MinimumLength = 1)]
    public string Text { get; set; } = "";

    [Url, StringLength(500)]
    public string? Link { get; set; }

    /// <summary>Publicly reachable JPEG URL. Required for live Instagram publishing. For a saved post the backend fills it in with a short-lived link to the post's picture.</summary>
    [Url, StringLength(1000)]
    public string? ImageUrl { get; set; }

    public bool IsDemoContent { get; set; }

    // The three properties below are filled in by the backend when it publishes a saved post. They are never read
    // from the request body, so a client can't point the server at a file or another user's post.

    /// <summary>A picture stored by SocialSphere. For Facebook the file's bytes are uploaded to Meta, so no public address is needed.</summary>
    [JsonIgnore]
    public LocalImage? LocalImage { get; set; }

    /// <summary>The saved post this publish belongs to, so the publish log can link back to it.</summary>
    [JsonIgnore]
    public Guid? PostId { get; set; }

    /// <summary>True when the saved post carries a video. Live video posting isn't supported yet, so a live publish is refused.</summary>
    [JsonIgnore]
    public bool HasVideo { get; set; }
}

/// <summary>A picture file in the signed-in user's upload folder.</summary>
public sealed record LocalImage(string Path, string ContentType);

/// <summary>The optional body of "Publish now".</summary>
public sealed class PublishNowRequest
{
    /// <summary>
    /// "I've read this text and want it posted live." Only honored for text from the built-in demo writer, for this one
    /// publish. Ignored for everything else.
    /// </summary>
    public bool ConfirmDemoText { get; set; }
}

/// <summary>The outcome of publishing a saved post: the post as it is now, and what happened.</summary>
public sealed record PostPublishDto(PostDto Post, PublishResultDto Result);

public sealed record PublishResultDto(
    Guid Id,
    SocialPlatform Platform,
    PublishMode Mode,
    bool Success,
    bool Simulated,
    string? PostId,
    string? PermalinkHint,
    string Message,
    IReadOnlyList<string> Reasons,
    string TextPreview,
    bool IsDemoContent,
    DateTimeOffset At);

public sealed record SystemStatusDto(
    bool LivePublishingEnabled,
    string GraphApiVersion,
    bool AppCredentialsConfigured,
    string Environment,
    bool ScheduledPublishingEnabled,
    int SchedulePollSeconds,
    bool PublicMediaConfigured);
