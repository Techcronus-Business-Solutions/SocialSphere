using System.ComponentModel.DataAnnotations;
using SocialSphere.Api.Domain;

namespace SocialSphere.Api.Models;

/// <summary>The four tones the Content Studio understands.</summary>
public static class Tones
{
    public const string Pattern = "^(friendly|professional|playful|urgent)$";
    public static readonly IReadOnlyList<string> All = ["friendly", "professional", "playful", "urgent"];
}

// ---------- Campaigns ----------

public sealed class CampaignRequest
{
    [Required, StringLength(120, MinimumLength = 3)]
    public string Name { get; set; } = "";

    [Required, StringLength(300, MinimumLength = 3)]
    public string Topic { get; set; } = "";

    [Required, StringLength(200, MinimumLength = 3)]
    public string Audience { get; set; } = "";

    [Required]
    public SocialPlatform Platform { get; set; }

    [RegularExpression(Tones.Pattern, ErrorMessage = "Tone must be friendly, professional, playful or urgent.")]
    public string Tone { get; set; } = "friendly";

    [StringLength(1000)]
    public string? Objective { get; set; }
}

public sealed record CampaignDto(
    Guid Id,
    string Name,
    string Topic,
    string Audience,
    SocialPlatform Platform,
    string Tone,
    string? Objective,
    int PostCount,
    int DraftCount,
    bool IsSample,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

// ---------- Posts ----------

public sealed class PostRequest
{
    public Guid? CampaignId { get; set; }

    [Required]
    public SocialPlatform Platform { get; set; }

    [StringLength(300)]
    public string? Hook { get; set; }

    [StringLength(20_000)]
    public string Caption { get; set; } = "";

    [StringLength(200)]
    public string? CallToAction { get; set; }

    [MaxLength(60)]
    public List<string>? Hashtags { get; set; }

    [StringLength(500)]
    public string? ImageAltText { get; set; }

    /// <summary>
    /// Name of an image the user uploaded (the "name" returned by POST /api/media), or null for no image.
    /// An update replaces the whole post, so leaving this out removes the post's image.
    /// </summary>
    [RegularExpression(SocialSphere.Api.Services.Media.MediaStore.ImageNamePatternText, ErrorMessage = "That isn't a valid image name.")]
    public string? ImageName { get; set; }

    /// <summary>
    /// Name of a video the user uploaded (the "name" returned by POST /api/media/video), or null for no video.
    /// A post with a video also needs a cover picture (ImageName). An update replaces the whole post, so leaving
    /// this out removes the post's video.
    /// </summary>
    [RegularExpression(SocialSphere.Api.Services.Media.MediaStore.VideoNamePatternText, ErrorMessage = "That isn't a valid video name.")]
    public string? VideoName { get; set; }

    /// <summary>
    /// Pictures (and, for Instagram, videos) that follow the first one, in order. Together with the first a post can have ten.
    /// </summary>
    [MaxLength(9, ErrorMessage = "A post can have up to 10 pictures.")]
    public List<PostMediaInput>? More { get; set; }

    /// <summary>A comment to add under the post as soon as it is live.</summary>
    [StringLength(2_200)]
    public string? FirstComment { get; set; }

    /// <summary>Instagram usernames invited to share the post on their own profile (up to three).</summary>
    [MaxLength(3, ErrorMessage = "Invite at most 3 collaborators.")]
    public List<string>? Collaborators { get; set; }

    /// <summary>Instagram: switch comments off once the post is live.</summary>
    public bool CommentsOff { get; set; }

    /// <summary>Instagram: show a Reel only on the Reels tab, not in the main feed.</summary>
    public bool ReelOnly { get; set; }

    /// <summary>For a post that goes to both channels: make the same change to the other version too.</summary>
    public bool ApplyToPair { get; set; }

    /// <summary>When creating a post: also make a version of it for the other channel.</summary>
    public bool BothChannels { get; set; }

    /// <summary>
    /// Where the text came from: Manual, OpenAI or DemoFallback. Used when a post is created, and when sample text is changed:
    /// it says whether the new words are the person's own or another idea they picked.
    /// </summary>
    public ContentSource? Source { get; set; }
}

/// <summary>One picture or video after the first in a post.</summary>
public sealed class PostMediaInput
{
    [Required, RegularExpression(SocialSphere.Api.Services.Media.MediaStore.NamePatternText, ErrorMessage = "That isn't a valid picture or video name.")]
    public string Name { get; set; } = "";

    [StringLength(500)]
    public string? Alt { get; set; }

    /// <summary>For a video: the still picture shown for it here.</summary>
    [RegularExpression(SocialSphere.Api.Services.Media.MediaStore.ImageNamePatternText, ErrorMessage = "That isn't a valid image name.")]
    public string? Cover { get; set; }
}

public sealed record PostMediaDto(string Name, string? Alt, string? Cover);

/// <summary>The version of the same post on the other channel. Who wrote its words can differ, because each version can be changed on its own.</summary>
public sealed record PostPairDto(Guid Id, SocialPlatform Platform, PostStatus Status, bool SameContent, ContentSource Source, bool IsSample, bool LiveConfirmed);

/// <summary>What the person can still do with a post that is on Facebook or Instagram.</summary>
/// <param name="CanEdit">Its text can be changed from here (Facebook only; Instagram doesn't let any app do that).</param>
/// <param name="CanDelete">It can be deleted from here.</param>
/// <param name="CanSwitchComments">Comments can be turned on and off from here (Instagram only).</param>
public sealed record LivePostDto(string? Link, bool CanEdit, bool CanDelete, bool CanSwitchComments, bool CommentsOff, DateTimeOffset? EditedAtUtc, DateTimeOffset? RemovedAtUtc);

public sealed class LivePostEditRequest
{
    [StringLength(300)]
    public string? Hook { get; set; }

    [StringLength(20_000)]
    public string Caption { get; set; } = "";

    [StringLength(200)]
    public string? CallToAction { get; set; }

    [MaxLength(60)]
    public List<string>? Hashtags { get; set; }
}

public sealed class CommentsSwitchRequest
{
    public bool On { get; set; }
}

public sealed record PostDto(
    Guid Id,
    Guid? CampaignId,
    string? CampaignName,
    SocialPlatform Platform,
    string? Hook,
    string Caption,
    string? CallToAction,
    IReadOnlyList<string> Hashtags,
    string FullText,
    /// <summary>Address to fetch the image from (needs the sign-in token), or null.</summary>
    string? ImagePath,
    /// <summary>The image's name, to send back as ImageName when saving.</summary>
    string? ImageName,
    /// <summary>The video's name, to send back as VideoName when saving, or null. ImagePath is then the video's cover picture.</summary>
    string? VideoName,
    string? ImageAltText,
    PostStatus Status,
    DateTimeOffset? ScheduledAtUtc,
    string? ScheduledTimeZone,
    ContentSource Source,
    bool IsSample,
    /// <summary>The person has confirmed that this scheduled sample-writer text may go to the real account.</summary>
    bool LiveConfirmed,
    int CharacterCount,
    int CharacterLimit,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    /// <summary>The pictures and videos after the first one, in order.</summary>
    IReadOnlyList<PostMediaDto> More,
    string? FirstComment,
    IReadOnlyList<string> Collaborators,
    bool CommentsOff,
    bool ReelOnly,
    Guid? PairId,
    /// <summary>Filled in when one post is opened, not in lists.</summary>
    PostPairDto? Pair,
    DateTimeOffset? PublishedAtUtc,
    /// <summary>For a post that is really on Facebook or Instagram: its address and what can be done with it. Null otherwise.</summary>
    LivePostDto? Live);

/// <summary>
/// An uploaded picture or video. Fetch a picture from <see cref="Path"/> with the sign-in token. To play a video, ask
/// for a playback link (POST /api/media/{name}/ticket) instead.
/// </summary>
/// <param name="Kind">"image" or "video".</param>
/// <param name="DurationSeconds">The length of a video, when the file says (null for pictures).</param>
/// <param name="Warnings">Advice about a video (wrong shape, too long, not "web optimized"...). It never blocks the upload.</param>
public sealed record MediaDto(
    string Name, string Path, string ContentType, long SizeBytes, int Width, int Height,
    string Kind = "image", double? DurationSeconds = null, IReadOnlyList<string>? Warnings = null);

/// <summary>A short-lived link for playing one video.</summary>
public sealed record MediaTicketDto(string Url, DateTimeOffset ExpiresAtUtc);

// ---------- Scheduling and calendar ----------

public sealed class ScheduleRequest
{
    /// <summary>Wall-clock date and time in <see cref="TimeZone"/>, with no offset: "2026-12-10T09:30".</summary>
    [Required, StringLength(32)]
    public string ScheduledLocal { get; set; } = "";

    /// <summary>IANA time zone the time was chosen in, e.g. "Asia/Kolkata".</summary>
    [Required, StringLength(64)]
    public string TimeZone { get; set; } = "";

    /// <summary>
    /// "I've read this text and want it posted live", for text from the sample writer. True or false is remembered with the
    /// post; left out (a post that is only moved to another time), what was said before still counts.
    /// </summary>
    public bool? ConfirmDemoText { get; set; }
}

/// <summary>
/// One calendar window. <see cref="Items"/> are scheduled and published posts whose time falls on the days
/// <see cref="From"/> to <see cref="To"/> (inclusive) in <see cref="TimeZone"/>; <see cref="Drafts"/> have no date yet.
/// </summary>
public sealed record CalendarDto(
    string TimeZone,
    string From,
    string To,
    IReadOnlyList<PostDto> Items,
    IReadOnlyList<PostDto> Drafts,
    /// <summary>Scheduled and published stories on the same days.</summary>
    IReadOnlyList<CalendarStoryDto> Stories);

// ---------- Content Studio ----------

public class StudioGenerateRequest
{
    [Required, StringLength(300, MinimumLength = 3)]
    public string Topic { get; set; } = "";

    [StringLength(200)]
    public string? Audience { get; set; }

    [Required]
    public SocialPlatform Platform { get; set; }

    [RegularExpression(Tones.Pattern, ErrorMessage = "Tone must be friendly, professional, playful or urgent.")]
    public string Tone { get; set; } = "friendly";

    [StringLength(1000)]
    public string? Objective { get; set; }

    [StringLength(120)]
    public string? CallToAction { get; set; }

    [Url, StringLength(500)]
    public string? Link { get; set; }

    public bool IncludeEmojis { get; set; } = true;

    /// <summary>How many different ideas to write (1 to 4).</summary>
    [Range(1, 4)]
    public int Count { get; set; } = 3;

    /// <summary>Raise this to ask for a fresh set of ideas for the same brief.</summary>
    [Range(0, 10_000)]
    public int Round { get; set; }
}

/// <summary>An existing idea or post, sent back so the studio can rewrite it.</summary>
public sealed class StudioOptionInput
{
    [StringLength(300)]
    public string? Hook { get; set; }

    [Required, StringLength(5_000)]
    public string Caption { get; set; } = "";

    [StringLength(200)]
    public string? CallToAction { get; set; }

    [MaxLength(60)]
    public List<string>? Hashtags { get; set; }

    /// <summary>The angle label of the idea (for example "Story"), used to keep the same angle in a new tone.</summary>
    [StringLength(40)]
    public string? Angle { get; set; }
}

public sealed class StudioVariationRequest : StudioGenerateRequest
{
    [Required]
    public StudioOptionInput Base { get; set; } = new();

    /// <summary>different | shorter | friendly | professional | playful | urgent</summary>
    [Required, RegularExpression("^(different|shorter|friendly|professional|playful|urgent)$",
        ErrorMessage = "Style must be different, shorter, friendly, professional, playful or urgent.")]
    public string Style { get; set; } = "different";
}

public sealed record StudioOptionDto(
    string Angle,
    string? Hook,
    string Caption,
    string? CallToAction,
    IReadOnlyList<string> Hashtags,
    string FullText,
    string ImageIdea,
    string AltText,
    int CharacterCount,
    int CharacterLimit,
    IReadOnlyList<string> Warnings);

/// <summary>
/// What the studio produced and who wrote it. <see cref="Source"/> is OpenAI or DemoFallback, so the app can
/// label demo content honestly. <see cref="Notice"/> explains a fallback.
/// </summary>
public sealed record StudioResultDto(
    ContentSource Source,
    string SourceLabel,
    string? Notice,
    string? Model,
    SocialPlatform Platform,
    IReadOnlyList<StudioOptionDto> Options,
    DateTimeOffset GeneratedAt);

public sealed record StudioStatusDto(bool AiConfigured, string? Model, string ProviderLabel);
