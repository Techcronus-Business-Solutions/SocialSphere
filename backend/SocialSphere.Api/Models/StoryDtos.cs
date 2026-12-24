using System.ComponentModel.DataAnnotations;
using SocialSphere.Api.Domain;

namespace SocialSphere.Api.Models;

// ---------- The slides themselves ----------
// Positions and sizes are shares of the slide (0 to 1): x and y are the left and top edges as a share of the slide's
// width and height, w is the width as a share of the slide's width, and fontSize is a share of the slide's width. That
// way a slide looks the same at any size, from a thumbnail to the full editor. Whatever the browser sends is cleaned
// by StoryValidator before it is saved, so these shapes are what the server accepts, not what it trusts.

/// <summary>What is behind the slide's text: a colour, a gradient, a picture or a video.</summary>
public sealed class StoryBackgroundDto
{
    /// <summary>color | gradient | image | video</summary>
    public string Type { get; set; } = "gradient";
    public string? Color { get; set; }
    public string? From { get; set; }
    public string? To { get; set; }
    /// <summary>Gradient direction in degrees (180 is top to bottom).</summary>
    public double? Angle { get; set; }
    /// <summary>Name of an uploaded picture (image) or video (video).</summary>
    public string? MediaName { get; set; }
    /// <summary>For a video background: the name of a still picture shown in thumbnails and before the video plays.</summary>
    public string? PosterName { get; set; }
    /// <summary>How much to darken a picture or video so the text stays readable (0 to 0.7).</summary>
    public double? Dim { get; set; }
    /// <summary>The name of the colour theme the AI picked, so a later change of theme knows what to replace.</summary>
    public string? Theme { get; set; }
}

/// <summary>One piece of text or one interactive sticker on a slide.</summary>
public sealed class StoryElementDto
{
    public string Id { get; set; } = "";
    /// <summary>text | sticker</summary>
    public string Type { get; set; } = "text";
    /// <summary>For a sticker: poll | quiz | question | slider | link</summary>
    public string? Kind { get; set; }

    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; } = 0.8;

    // Text
    public string? Text { get; set; }
    public double? FontSize { get; set; }
    public string? Color { get; set; }
    public int? Weight { get; set; }
    /// <summary>left | center | right</summary>
    public string? Align { get; set; }
    /// <summary>plain | highlight | outline | shadow</summary>
    public string? Style { get; set; }

    // Stickers
    /// <summary>The poll, quiz or slider question, or the prompt of a question box.</summary>
    public string? Question { get; set; }
    public List<string>? Options { get; set; }
    public int? CorrectIndex { get; set; }
    public string? Emoji { get; set; }
    public string? Label { get; set; }
    public string? Url { get; set; }
}

public sealed class StorySlideDto
{
    public string Id { get; set; } = "";
    public StoryBackgroundDto Background { get; set; } = new();
    public List<StoryElementDto> Elements { get; set; } = [];
    /// <summary>One sentence about a picture that would suit the slide (a suggestion from the writer).</summary>
    public string? ImageIdea { get; set; }
}

// ---------- Saved stories ----------

public sealed class StoryRequest
{
    [Required, StringLength(120, MinimumLength = 1)]
    public string Title { get; set; } = "";

    [Required]
    public SocialPlatform Platform { get; set; }

    [StringLength(300)]
    public string? Topic { get; set; }

    [StringLength(200)]
    public string? Audience { get; set; }

    [RegularExpression(Tones.Pattern, ErrorMessage = "Tone must be friendly, professional, playful or urgent.")]
    public string Tone { get; set; } = "friendly";

    [StringLength(1000)]
    public string? Objective { get; set; }

    /// <summary>Where the text came from. Only used when a story is created: Manual, OpenAI or DemoFallback.</summary>
    public ContentSource? Source { get; set; }

    [Required]
    public List<StorySlideDto>? Slides { get; set; }

    /// <summary>For a story that is scheduled: the slides drawn again after a change, so what goes up is what was saved.</summary>
    [MaxLength(12)]
    public List<string>? Frames { get; set; }
}

/// <summary>Publish a story now, or (with a time) schedule it.</summary>
public sealed class StoryPublishRequest
{
    /// <summary>Instagram, Facebook or both.</summary>
    [Required, MinLength(1, ErrorMessage = "Choose where the story goes."), MaxLength(2)]
    public List<SocialPlatform> Channels { get; set; } = [];

    /// <summary>One uploaded file per slide, in order: the slide drawn as a 1080 × 1920 JPEG, or the slide's video.</summary>
    [Required, MinLength(1, ErrorMessage = "The story has no slides to send."), MaxLength(12)]
    public List<string> Frames { get; set; } = [];

    /// <summary>"I've read this and want it posted live", for a story written by the sample writer. A scheduled story remembers it.</summary>
    public bool ConfirmDemoText { get; set; }

    /// <summary>Send only the slides that didn't go up last time.</summary>
    public bool OnlyMissing { get; set; }

    [StringLength(32)]
    public string? ScheduledLocal { get; set; }

    [StringLength(64)]
    public string? TimeZone { get; set; }
}

/// <summary>What happened to one slide on one channel.</summary>
public sealed record StorySendDto(SocialPlatform Channel, int Slide, bool Sent, bool Simulated, bool Unsure, string? Error);

/// <summary>A story being sent, or how it went.</summary>
public sealed record StoryPublishDto(StoryDto Story, PublishProgressDto? Progress, IReadOnlyList<PublishResultDto> Results);

/// <summary>A scheduled or published story on the calendar.</summary>
public sealed record CalendarStoryDto(Guid Id, string Title, IReadOnlyList<string> Channels, int SlideCount, PostStatus Status, DateTimeOffset AtUtc, string? TimeZone, string? FrameName,
    ContentSource Source, bool IsSample, bool LiveConfirmed);

public sealed record StoryDto(
    Guid Id,
    string Title,
    SocialPlatform Platform,
    string Topic,
    string Audience,
    string Tone,
    string? Objective,
    ContentSource Source,
    bool IsSample,
    /// <summary>The person has confirmed that this scheduled story from the sample writer may go to the real account.</summary>
    bool LiveConfirmed,
    IReadOnlyList<StorySlideDto> Slides,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    PostStatus Status,
    IReadOnlyList<string> Channels,
    DateTimeOffset? ScheduledAtUtc,
    string? ScheduledTimeZone,
    DateTimeOffset? PublishedAtUtc,
    /// <summary>For each slide and channel, whether it went up. Only filled in after a publish.</summary>
    IReadOnlyList<StorySendDto> Sends);

/// <summary>A story in the "My stories" list. The first slide is included so it can be drawn as a thumbnail.</summary>
public sealed record StorySummaryDto(
    Guid Id,
    string Title,
    SocialPlatform Platform,
    int SlideCount,
    ContentSource Source,
    bool IsSample,
    StorySlideDto? FirstSlide,
    DateTimeOffset UpdatedAtUtc,
    PostStatus Status,
    IReadOnlyList<string> Channels,
    DateTimeOffset? ScheduledAtUtc,
    DateTimeOffset? PublishedAtUtc);

// ---------- The AI story writer ----------

public sealed class StoryGenerateRequest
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

    [StringLength(500)]
    public string? Link { get; set; }

    public bool IncludeEmojis { get; set; } = true;

    /// <summary>How many slides to write. The user's plan sets the most.</summary>
    [Range(2, 10)]
    public int Slides { get; set; } = 4;

    /// <summary>Whether the writer may add interactive stickers (polls, question boxes, sliders, a link).</summary>
    public bool Stickers { get; set; } = true;

    /// <summary>0 for the first try; higher for "write it again differently".</summary>
    [Range(0, 50)]
    public int Round { get; set; }
}

public sealed record StoryResultDto(
    ContentSource Source,
    string Label,
    string? Notice,
    string? Model,
    string Title,
    IReadOnlyList<StorySlideDto> Slides,
    IReadOnlyList<string> Warnings,
    DateTimeOffset GeneratedAtUtc);

public sealed class StoryRefineRequest
{
    /// <summary>What the person asked for, in their own words ("make slide 2 funnier", "add a poll to slide 3").</summary>
    [Required, StringLength(300, MinimumLength = 2)]
    public string Instruction { get; set; } = "";

    /// <summary>slide (only the slide at SlideIndex may change) or story (any slide may).</summary>
    [RegularExpression("^(slide|story)$", ErrorMessage = "Scope must be slide or story.")]
    public string Scope { get; set; } = "story";

    /// <summary>The slide being looked at, counting from 0.</summary>
    [Range(0, 11)]
    public int? SlideIndex { get; set; }

    /// <summary>The story as it is on the screen now, including edits that are not saved yet.</summary>
    [Required]
    public List<StorySlideDto>? Slides { get; set; }

    [StringLength(300)]
    public string? Topic { get; set; }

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

    [StringLength(500)]
    public string? Link { get; set; }

    public bool IncludeEmojis { get; set; } = true;
}

public sealed record StoryRefineResultDto(
    ContentSource Source,
    string Label,
    string? Notice,
    string? Model,
    /// <summary>A short answer for the chat: what changed, or why nothing did.</summary>
    string Reply,
    /// <summary>The whole story after the change.</summary>
    IReadOnlyList<StorySlideDto> Slides,
    /// <summary>Which slides (counting from 0) are different from what was sent.</summary>
    IReadOnlyList<int> ChangedSlides,
    string? SuggestedTitle);
