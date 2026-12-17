using SocialSphere.Api.Models;

namespace SocialSphere.Api.Domain;

/// <summary>Entities stamped automatically by <see cref="Persistence.AppDbContext"/> on save.</summary>
public interface IHasTimestamps
{
    DateTime CreatedAtUtc { get; set; }
    DateTime UpdatedAtUtc { get; set; }
}

/// <summary>Records that belong to one user. Every query on these is filtered by the signed-in user.</summary>
public interface IUserOwned
{
    Guid UserId { get; set; }
}

/// <summary>
/// The three plans, cheapest first. The order matters: a higher number is a bigger plan, so "upgrade" and
/// "downgrade" are comparisons. Stored in the database by name. See <c>Services/Plans/PlanCatalog.cs</c> for what each includes.
/// </summary>
public enum PlanTier
{
    Demo = 0,
    Enterprise = 1,
    Organization = 2
}

public enum PostStatus
{
    Draft,
    Scheduled,
    /// <summary>"Published" by the simulator; nothing was sent to a real account.</summary>
    PublishedSimulated,
    /// <summary>Actually posted through the Meta Graph API (only when live publishing is enabled).</summary>
    Published
}

/// <summary>Where a post's text came from, so the UI can label demo-generated content honestly.</summary>
public enum ContentSource
{
    Manual,
    OpenAI,
    DemoFallback,
    Seed
}

public sealed class User
{
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = "";
    public string Email { get; set; } = "";
    /// <summary>Upper-cased email used for the unique index and case-insensitive login.</summary>
    public string NormalizedEmail { get; set; } = "";
    /// <summary>ASP.NET Core Identity PasswordHasher output (PBKDF2). Never plaintext.</summary>
    public string PasswordHash { get; set; } = "";
    public string? BusinessName { get; set; }
    /// <summary>IANA time zone the user schedules in, e.g. "Asia/Kolkata". Shown next to every scheduled time.</summary>
    public string TimeZone { get; set; } = "UTC";
    public bool IsDemo { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>The plan the user chose (Demo, Enterprise or Organization). It decides the limits in <c>PlanCatalog</c>.</summary>
    public PlanTier Plan { get; set; } = PlanTier.Demo;
    /// <summary>When the plan was last chosen or changed (null for accounts that existed before plans did).</summary>
    public DateTime? PlanChangedAtUtc { get; set; }

    public List<Campaign> Campaigns { get; set; } = [];
    public List<Post> Posts { get; set; } = [];
    public List<Story> Stories { get; set; } = [];
}

public sealed class Campaign : IHasTimestamps, IUserOwned
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public string Name { get; set; } = "";
    public string Topic { get; set; } = "";
    public string Audience { get; set; } = "";
    public SocialPlatform Platform { get; set; }
    /// <summary>friendly | professional | playful | urgent</summary>
    public string Tone { get; set; } = "friendly";
    public string? Objective { get; set; }
    public bool IsSample { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public List<Post> Posts { get; set; } = [];
}

public sealed class Post : IHasTimestamps, IUserOwned
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public Guid? CampaignId { get; set; }
    public Campaign? Campaign { get; set; }

    public SocialPlatform Platform { get; set; }
    public string Caption { get; set; } = "";
    public List<string> Hashtags { get; set; } = [];
    public string? Hook { get; set; }
    public string? CallToAction { get; set; }

    /// <summary>
    /// The name of the post's picture (a file in the user's upload folder). For a post with a video this is the video's
    /// cover picture, so calendars, previews and analytics keep working with a picture.
    /// </summary>
    public string? ImagePath { get; set; }
    public string? ImageAltText { get; set; }

    /// <summary>The name of the post's video (an MP4 or MOV in the user's upload folder), or null for a post without one.</summary>
    public string? VideoPath { get; set; }

    public PostStatus Status { get; set; } = PostStatus.Draft;

    /// <summary>Exact instant of the schedule, stored in UTC.</summary>
    public DateTime? ScheduledAtUtc { get; set; }
    /// <summary>The IANA zone the user picked the time in. Kept so the time is shown back exactly as chosen.</summary>
    public string? ScheduledTimeZone { get; set; }

    public DateTime? PublishedAtUtc { get; set; }
    public ContentSource Source { get; set; } = ContentSource.Manual;
    public bool IsSample { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public List<AnalyticsRecord> Analytics { get; set; } = [];
}

/// <summary>
/// A multi-slide story (the vertical, full-screen format Instagram and Facebook stories use). It is a saved draft
/// inside SocialSphere: it is planned, previewed and refined with the AI here, and it is not published from here.
/// The slides are stored as one block of JSON, checked by the server (<c>StoryValidator</c>) every time they are saved.
/// </summary>
public sealed class Story : IHasTimestamps, IUserOwned
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public string Title { get; set; } = "";
    public SocialPlatform Platform { get; set; }

    /// <summary>What the story is about, who it is for and in what voice, so the AI can keep refining it later.</summary>
    public string Topic { get; set; } = "";
    public string Audience { get; set; } = "";
    /// <summary>friendly | professional | playful | urgent</summary>
    public string Tone { get; set; } = "friendly";
    public string? Objective { get; set; }

    public ContentSource Source { get; set; } = ContentSource.Manual;

    /// <summary>The slides, as JSON written by <c>StoryValidator</c>: backgrounds, text and interactive stickers.</summary>
    public string SlidesJson { get; set; } = "[]";

    public bool IsSample { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

/// <summary>
/// One day of performance metrics for a platform, optionally for a single post.
/// Seeded rows have IsSample = true and are always labeled "sample analytics" in the UI.
/// </summary>
public sealed class AnalyticsRecord : IUserOwned
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public Guid? PostId { get; set; }
    public Post? Post { get; set; }

    public SocialPlatform Platform { get; set; }
    public DateOnly Date { get; set; }

    public int Reach { get; set; }
    public int Impressions { get; set; }
    public int Engagements { get; set; }
    public int Likes { get; set; }
    public int Comments { get; set; }
    public int Shares { get; set; }
    public int Saves { get; set; }
    public int Clicks { get; set; }
    public int FollowersGained { get; set; }

    public bool IsSample { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>A user's connected Instagram or Facebook account. The token is stored only in encrypted form.</summary>
public sealed class SocialAccount : IHasTimestamps, IUserOwned
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public SocialPlatform Platform { get; set; }
    public string DisplayName { get; set; } = "";
    /// <summary>Facebook Page ID or Instagram professional account ID.</summary>
    public string ExternalAccountId { get; set; } = "";
    /// <summary>ASP.NET Core Data Protection ciphertext. Never returned by the API.</summary>
    public string? ProtectedAccessToken { get; set; }
    /// <summary>The long-lived user token the Page token came from (ciphertext), kept so the Page token can be renewed. Never returned by the API.</summary>
    public string? ProtectedUserToken { get; set; }
    public DateTime? TokenUpdatedAtUtc { get; set; }
    /// <summary>When Meta says the saved token stops working. Null when Meta reported no end date.</summary>
    public DateTime? TokenExpiresAtUtc { get; set; }

    public VerificationState VerificationState { get; set; } = VerificationState.NotVerified;
    public DateTime? VerifiedAtUtc { get; set; }
    public string? RemoteName { get; set; }
    public List<string> GrantedPermissions { get; set; } = [];
    public bool PermissionsConfirmed { get; set; }
    public string? VerificationError { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

/// <summary>Every publish attempt, simulated or live.</summary>
public sealed class PublishRecord : IUserOwned
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public Guid? PostId { get; set; }
    public Post? Post { get; set; }

    public SocialPlatform Platform { get; set; }
    public PublishMode Mode { get; set; }
    public bool Success { get; set; }
    public bool Simulated { get; set; }
    public string? ExternalPostId { get; set; }
    public string Message { get; set; } = "";
    public List<string> Reasons { get; set; } = [];
    public string TextPreview { get; set; } = "";
    public bool IsDemoContent { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
