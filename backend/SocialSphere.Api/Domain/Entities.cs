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
    Published,
    /// <summary>Being sent right now. A video can take a few minutes, so this is saved while the work goes on in the background.</summary>
    Publishing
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

    /// <summary>The pictures after the first one, in order, as JSON (see <c>PostGallery</c>). Null for a post with one picture or none.</summary>
    public string? GalleryJson { get; set; }

    /// <summary>A comment SocialSphere adds under the post as soon as it is live (often used for hashtags or a link).</summary>
    public string? FirstComment { get; set; }
    /// <summary>Instagram accounts invited to share the post on their own profile (at most three, without the @).</summary>
    public List<string> Collaborators { get; set; } = [];
    /// <summary>Instagram: switch comments off once the post is live.</summary>
    public bool CommentsOff { get; set; }
    /// <summary>Instagram: show a Reel only on the Reels tab, not in the main feed.</summary>
    public bool ReelOnly { get; set; }

    /// <summary>Shared by the Facebook and the Instagram version of one post, so they can be edited and sent together. Null for a post on one channel.</summary>
    public Guid? PairId { get; set; }

    // ---------- What happened on the real account ----------

    /// <summary>The post's ID on Facebook or Instagram once it is live. Needed to change or delete it there later.</summary>
    public string? ExternalId { get; set; }
    /// <summary>The post's web address on Facebook or Instagram.</summary>
    public string? Permalink { get; set; }
    /// <summary>While a video is being sent: Meta's ID for the upload, so an interrupted publish can be picked up instead of posted twice.</summary>
    public string? RemoteUploadId { get; set; }
    /// <summary>When the live post's text was last changed from here.</summary>
    public DateTime? EditedLiveAtUtc { get; set; }
    /// <summary>When the post was deleted from Facebook or Instagram from here. The post itself is kept as a record.</summary>
    public DateTime? RemovedLiveAtUtc { get; set; }

    public PostStatus Status { get; set; } = PostStatus.Draft;

    /// <summary>Exact instant of the schedule, stored in UTC.</summary>
    public DateTime? ScheduledAtUtc { get; set; }
    /// <summary>The IANA zone the user picked the time in. Kept so the time is shown back exactly as chosen.</summary>
    public string? ScheduledTimeZone { get; set; }

    public DateTime? PublishedAtUtc { get; set; }
    public ContentSource Source { get; set; } = ContentSource.Manual;
    public bool IsSample { get; set; }
    /// <summary>"I've read this text and want it posted live", for scheduled text from the sample writer. Without it such a post is only practised.</summary>
    public bool LiveConfirmed { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public List<AnalyticsRecord> Analytics { get; set; } = [];
}

/// <summary>
/// A multi-slide story (the vertical, full-screen format Instagram and Facebook stories use). It is planned, previewed and
/// refined with the AI here, and can be published from here too: each slide is drawn as a full-size picture in the browser
/// (<see cref="FramesJson"/>) and sent as one story. The slides are stored as one block of JSON, checked by the server
/// (<c>StoryValidator</c>) every time they are saved.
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

    public PostStatus Status { get; set; } = PostStatus.Draft;
    /// <summary>Where the story goes: Instagram, Facebook or both. Empty until it is published or scheduled.</summary>
    public List<string> Channels { get; set; } = [];
    /// <summary>What is sent for each slide, in order, as JSON (see <c>StoryFrames</c>): the drawn picture, or the slide's video.</summary>
    public string? FramesJson { get; set; }
    /// <summary>What happened to each slide on each channel, as JSON (see <c>StorySends</c>), so a retry never sends a slide twice.</summary>
    public string? SendsJson { get; set; }
    public DateTime? ScheduledAtUtc { get; set; }
    public string? ScheduledTimeZone { get; set; }
    public DateTime? PublishedAtUtc { get; set; }

    public bool IsSample { get; set; }
    /// <summary>"I've read this story and want it posted live", for a scheduled story from the sample writer. Without it the story is only practised.</summary>
    public bool LiveConfirmed { get; set; }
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

    // ---------- Instagram profile text the person is about to put in place ----------
    // Instagram doesn't let any app change a profile, so SocialSphere keeps the new text here while the person pastes it
    // into Instagram, and then checks the live profile against it.
    public string? PlannedName { get; set; }
    public string? PlannedBio { get; set; }
    public string? PlannedWebsite { get; set; }
    public DateTime? PlannedAtUtc { get; set; }

    // ---------- Statistics ----------
    /// <summary>Followers when the numbers were last fetched. Null until they have been.</summary>
    public int? Followers { get; set; }
    public DateTime? StatsSyncedAtUtc { get; set; }
    /// <summary>Why the last fetch of the numbers didn't work, in plain words, or null when it did.</summary>
    public string? StatsError { get; set; }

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
    /// <summary>The connection was lost while it was going up, so it may be live although <see cref="Success"/> is false.</summary>
    public bool Unsure { get; set; }
    public string? ExternalPostId { get; set; }
    public string Message { get; set; } = "";
    public List<string> Reasons { get; set; } = [];
    public string TextPreview { get; set; } = "";
    public bool IsDemoContent { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>
/// One change to a connected Facebook Page made from the Profiles page (its description, phone, picture, a setting and so
/// on). The value from before is kept, so any change can be undone later.
/// </summary>
public sealed class ProfileChange : IUserOwned
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public SocialPlatform Platform { get; set; }
    /// <summary>The Page the change was made on, so an undo can never land on a Page connected later.</summary>
    public string AccountId { get; set; } = "";
    /// <summary>Which detail changed (see <c>PageFields</c>), for example "about" or "setting:USERS_CAN_POST".</summary>
    public string Field { get; set; } = "";
    /// <summary>The detail's name as people see it, for example "Short description".</summary>
    public string Label { get; set; } = "";
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    /// <summary>True for an undo of an earlier change.</summary>
    public bool IsUndo { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>
/// "I've dealt with this one": a comment or conversation the person marked as done in the Inbox. Only Meta's ID is kept.
/// The comments and messages themselves are never stored; they are read from Facebook and Instagram each time.
/// </summary>
public sealed class InboxMark : IUserOwned
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public SocialPlatform Platform { get; set; }
    /// <summary>comment | conversation</summary>
    public string Kind { get; set; } = "comment";
    public string ExternalId { get; set; } = "";
    /// <summary>For a conversation: when its newest message was sent, so a new message brings it back.</summary>
    public DateTime? UpToUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>
/// A post on the connected Page or Instagram account with its latest numbers, whether it was made here or in the Facebook
/// or Instagram app. Refreshed when the statistics are fetched.
/// </summary>
public sealed class RemotePost : IUserOwned
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public SocialPlatform Platform { get; set; }
    /// <summary>The Page or Instagram account it is on.</summary>
    public string AccountId { get; set; } = "";
    public string ExternalId { get; set; } = "";
    /// <summary>The SocialSphere post it came from, when it was published from here.</summary>
    public Guid? PostId { get; set; }

    /// <summary>photo | album | video | reel | story | text</summary>
    public string Kind { get; set; } = "photo";
    public string Text { get; set; } = "";
    public string? Permalink { get; set; }
    public DateTime PublishedAtUtc { get; set; }

    public int Reach { get; set; }
    public int Views { get; set; }
    public int Likes { get; set; }
    public int Comments { get; set; }
    public int Shares { get; set; }
    public int Saves { get; set; }
    public int Clicks { get; set; }
    /// <summary>False when Meta gave no numbers for it yet (too new, or too few people).</summary>
    public bool HasNumbers { get; set; }

    public DateTime SyncedAtUtc { get; set; }
}
