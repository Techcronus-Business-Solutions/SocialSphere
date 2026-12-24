using System.Text.RegularExpressions;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Services.Studio;

namespace SocialSphere.Api.Services;

/// <summary>
/// The rules for words nobody has made their own yet. They are labeled as sample content everywhere, and what happens to them on
/// a real account depends on where they came from:
/// <list type="bullet">
/// <item>Text from the built-in sample writer is the person's own brief run through a template. It goes live once the person has
/// said "I've read this text and want it posted live", when they publish it or when they schedule it. Otherwise it is practised.</item>
/// <item>The sample posts and stories of a new workspace were written by nobody. They are never sent. Rewriting or duplicating
/// one makes it the person's own.</item>
/// </list>
/// </summary>
public static partial class SampleText
{
    public static bool Is(bool isSample, ContentSource source) => isSample || source is ContentSource.DemoFallback or ContentSource.Seed;

    /// <summary>Whether a person may confirm this text for a real account.</summary>
    public static bool CanConfirm(bool isSample, ContentSource source) => !isSample && source == ContentSource.DemoFallback;

    /// <summary>True when this is only ever practised, whatever the account allows.</summary>
    public static bool OnlyPractice(bool isSample, ContentSource source, bool confirmed) =>
        Is(isSample, source) && !(confirmed && CanConfirm(isSample, source));

    /// <summary>What the publish log says about it. <paramref name="what"/> is "post" or "story".</summary>
    public static string WhyNotSent(bool isSample, ContentSource source, string what) => CanConfirm(isSample, source)
        ? $"This {what} is sample content from our sample writer and nobody confirmed it, so it wasn't sent to your real account. To post it for real, duplicate it and tick “I've read this {(what == "story" ? "story" : "text")}” when you publish or schedule it."
        : $"This is one of the sample {(what == "story" ? "stories" : "posts")}, so it wasn't sent to your real account. Duplicate it to make it your own.";

    /// <summary>A post's words without its line breaks, to tell a real change from a change of layout.</summary>
    public static string Words(Post post) => Spaces().Replace(PostText.Compose(post.Hook, post.Caption, post.CallToAction, post.Hashtags), " ").Trim();

    /// <summary>
    /// Sample text that somebody has rewritten is their own text from then on. <paramref name="writtenBy"/> says when the new
    /// words came from the sample writer or the AI instead, because "Use this" was chosen on one of their suggestions.
    /// </summary>
    public static void NoteRewrite(Post post, string wordsBefore, ContentSource? writtenBy)
    {
        if (!Is(post.IsSample, post.Source) || Words(post) == wordsBefore) return;
        post.Source = writtenBy is ContentSource.DemoFallback or ContentSource.OpenAI ? writtenBy.Value : ContentSource.Manual;
        post.IsSample = false;
    }

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();
}
