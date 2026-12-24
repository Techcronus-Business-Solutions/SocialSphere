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
    IReadOnlyList<string> Notices,
    /// <summary>What SocialSphere can do with this account beyond posting, and what is switched on.</summary>
    IReadOnlyList<AccountFeatureDto> Features);

/// <summary>One thing SocialSphere can do with a connected account, such as answering comments.</summary>
/// <param name="On">The account's owner has allowed it on Facebook.</param>
/// <param name="Offered">It can be turned on here.</param>
/// <param name="Missing">Meta's names of the permissions it still needs. Only shown to whoever runs the server.</param>
public sealed record AccountFeatureDto(string Key, string Name, string Description, bool On, bool Offered, IReadOnlyList<string> Missing);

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

    /// <summary>For demo content: what the publish log says about why it wasn't sent.</summary>
    [JsonIgnore]
    public string? WhyDemo { get; set; }

    // Everything below is filled in by the backend when it publishes a saved post. It is never read from the request body,
    // so a client can't point the server at a file or another user's post.

    /// <summary>The post's pictures and videos, in order. For Facebook the files' bytes are uploaded; Instagram downloads pictures from a short-lived link.</summary>
    [JsonIgnore]
    public IReadOnlyList<Services.SendItem> Items { get; set; } = [];

    /// <summary>The saved post this publish belongs to, so the publish log can link back to it.</summary>
    [JsonIgnore]
    public Guid? PostId { get; set; }

    /// <summary>A comment to add as soon as the post is live.</summary>
    [JsonIgnore]
    public string? FirstComment { get; set; }

    [JsonIgnore]
    public IReadOnlyList<string> Collaborators { get; set; } = [];

    [JsonIgnore]
    public bool CommentsOff { get; set; }

    [JsonIgnore]
    public bool ReelOnly { get; set; }

    /// <summary>Its scheduled time has come, so nobody is watching it go out.</summary>
    [JsonIgnore]
    public bool Scheduled { get; set; }

    [JsonIgnore]
    public bool HasVideo => Items.Any(i => i.IsVideo);
}

/// <summary>The optional body of "Publish now".</summary>
public sealed class PublishNowRequest
{
    /// <summary>
    /// "I've read this text and want it posted live." Only honored for text from the built-in demo writer, for this one
    /// publish. Ignored for everything else.
    /// </summary>
    public bool ConfirmDemoText { get; set; }
}

/// <summary>
/// The outcome of publishing a saved post: the post as it is now, and what happened. While a video is still being sent,
/// <paramref name="Result"/> is null and <paramref name="Progress"/> says how far it has got; ask again in a moment.
/// </summary>
public sealed record PostPublishDto(PostDto Post, PublishResultDto? Result, PublishProgressDto? Progress = null);

/// <param name="Stage">uploading, processing, publishing or finishing.</param>
/// <param name="Percent">How much of the file has been sent, while uploading.</param>
/// <param name="Detail">For a story: which slide, on which channel.</param>
public sealed record PublishProgressDto(string Stage, int? Percent, DateTimeOffset StartedAt, string? Detail = null);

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
    DateTimeOffset At,
    /// <summary>The connection was lost while the post was being made public, so it may be live. It must not be sent again without looking.</summary>
    bool Unsure = false,
    /// <summary>In the publish log: the saved post this belongs to, while there still is one.</summary>
    Guid? SavedPostId = null);

public sealed record SystemStatusDto(
    bool LivePublishingEnabled,
    string GraphApiVersion,
    bool AppCredentialsConfigured,
    string Environment,
    bool ScheduledPublishingEnabled,
    int SchedulePollSeconds,
    bool PublicMediaConfigured,
    /// <summary>The login uses a configuration made in the Meta app (Meta__LoginConfigId), which alone decides what Facebook asks for.</summary>
    bool LoginConfigurationUsed,
    /// <summary>
    /// Goes up whenever the app needs a newer server. In development the two are started separately, so the app can say when the
    /// server is still running an earlier version. Keep it the same as SERVER_VERSION in the app's models.ts.
    /// </summary>
    int ServerVersion);
