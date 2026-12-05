using SocialSphere.Api.Models;

namespace SocialSphere.Api.Services.Stories;

/// <summary>Everything a story writer (OpenAI or the built-in one) needs to know. Built from the request and the user's profile.</summary>
public sealed record StoryBrief(
    SocialPlatform Platform,
    string BusinessName,
    string Topic,
    string Audience,
    string Tone,
    string? Objective,
    string? CallToAction,
    string? Link,
    bool IncludeEmojis,
    int Slides,
    bool Stickers,
    int Round);

/// <summary>An interactive sticker as the writer describes it, before it is given a place on the slide.</summary>
public sealed record StickerCopy(
    string Kind,
    string? Question = null,
    IReadOnlyList<string>? Options = null,
    int? CorrectIndex = null,
    string? Emoji = null,
    string? Label = null,
    string? Url = null);

/// <summary>
/// One slide as the writer sees it: words and a colour theme, but no positions. The server turns this into a laid-out
/// slide (<see cref="StoryLayout"/>), so the AI never has to choose coordinates. <see cref="From"/> says which existing slide
/// a revised slide comes from (counting from 0), or null for a new one.
/// </summary>
public sealed record SlideCopy(string Headline, string? Body, string Theme, StickerCopy? Sticker, string? ImageIdea, int? From = null);

public sealed record StoryCopy(string Title, IReadOnlyList<SlideCopy> Slides);

public sealed record RefineCopy(string Reply, IReadOnlyList<SlideCopy> Slides, string? Title = null);
