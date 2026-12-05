using SocialSphere.Api.Models;

namespace SocialSphere.Api.Services.Studio;

/// <summary>Everything a writer (OpenAI or the built-in one) needs to know. Built from the request and the user's profile.</summary>
public sealed record StudioBrief(
    SocialPlatform Platform,
    string BusinessName,
    string Topic,
    string Audience,
    string Tone,
    string? Objective,
    string? CallToAction,
    string? Link,
    bool IncludeEmojis,
    int Count,
    int Round,
    StudioOptionInput? Base = null,
    string? Style = null);

/// <summary>One idea before it is checked and turned into a <see cref="StudioOptionDto"/>.</summary>
public sealed record RawOption(
    string Angle,
    string? Hook,
    string Caption,
    string? CallToAction,
    IReadOnlyList<string> Hashtags,
    string ImageIdea,
    string AltText);

/// <summary>Result of asking OpenAI: the text of the answer, or a short reason in plain words for why it could not be used.</summary>
public sealed record OpenAiOutcome(string? Content, string? Failure);
