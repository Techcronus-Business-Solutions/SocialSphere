using System.Text;
using SocialSphere.Api.Services.Studio;

namespace SocialSphere.Api.Services.Stories;

/// <summary>
/// The built-in story writer, used when OpenAI is not configured or cannot be reached. It is deterministic (the same brief
/// and round always give the same story), works offline and never invents facts: it only rearranges what the person typed
/// into short templates in four tones. It never writes a quiz (a quiz needs a true answer, and only the person knows
/// the facts). Whatever it writes is labeled as demo content by the caller.
///
/// Shape of a story: slide 1 hooks, the middle slides carry one idea each (some with a poll, a slider or a question
/// box when stickers are on), and the last slide is the call to action, with a link sticker when a link was given.
/// </summary>
public static class StoryDemoWriter
{
    private static readonly string[] Tones = ["friendly", "professional", "playful", "urgent"];

    private sealed record Pair(string Headline, string? Body);

    // [tone] -> options for the first slide
    private static readonly Dictionary<string, Pair[]> Hooks = new()
    {
        ["friendly"] = [new("{T}", "We have something to share with {a}."), new("Guess what: {t}", "Here's what's new at {B}.")],
        ["professional"] = [new("{T}", "Here is what {a} should know."), new("An update from {B}", "A brief look at {t}.")],
        ["playful"] = [new("Psst… {t} 👀", "{A}, this one's for you."), new("{T}! 🎉", "Grab a snack, this will be quick.")],
        ["urgent"] = [new("Don't miss this: {t}", "{A}, here's what you need to know."), new("Happening now: {t}", "Take a look before you scroll on.")],
    };

    private static Pair Idea(string kind, string tone, int variant)
    {
        var v = variant % 2;
        return (kind, tone) switch
        {
            ("benefit", "friendly") => v == 0 ? new("Why {a} will love it", "We made it with you in mind.") : new("Made for {a}", "Every detail is chosen with you in mind."),
            ("benefit", "professional") => v == 0 ? new("Why it matters", "Designed to serve {a} better.") : new("What this means for you", "Quality and clarity, from {B}."),
            ("benefit", "playful") => v == 0 ? new("Why you'll love it ✨", "It was made for {a} (yes, you).") : new("Here's the pitch 😄", "It's made for {a}. That's it, that's the pitch."),
            ("benefit", _) => v == 0 ? new("Why now", "{A}, this is worth acting on.") : new("Why wait?", "The sooner you look, the sooner you enjoy it."),
            ("story", "friendly") => v == 0 ? new("How it came together", "It started with a simple idea at {B}.") : new("The story so far", "A little care, a lot of conversations with people like {a}."),
            ("story", "professional") => v == 0 ? new("Behind the scenes", "Our team focused on quality at every step.") : new("Our approach", "Listening to {a} and refining every detail."),
            ("story", "playful") => v == 0 ? new("The (short) backstory 📖", "A few experiments at {B}, and here we are.") : new("Plot twist 🤫", "It began as a \"what if?\" at {B}."),
            ("story", _) => v == 0 ? new("Here's the short version", "Everything you need, in one tap.") : new("The quick story", "What it is, who it's for, and why it's here."),
            ("invite", "friendly") => v == 0 ? new("Come and see for yourself", "Bring a friend and say hello.") : new("We'd love to see you", "Drop by {B} and tell us what you think."),
            ("invite", "professional") => v == 0 ? new("We welcome you", "Visit {B} to find out more.") : new("Learn more", "Our team will be glad to answer your questions."),
            ("invite", "playful") => v == 0 ? new("Bring a friend 🎈", "We'll save you a spot.") : new("Come hang out 🙌", "Bring good vibes and your questions."),
            ("invite", _) => v == 0 ? new("Make a plan today", "Don't leave it until later.") : new("Come and see it", "Make time for it, and bring someone along."),
            _ => new("{T}", null),
        };
    }

    private static string[] PollOptions(string tone) => tone switch
    {
        "professional" => ["Interested", "Need more info"],
        "playful" => ["Yes please! 🙌", "Surprise me"],
        "urgent" => ["I'm in", "Remind me"],
        _ => ["Love it", "Tell me more"],
    };

    public static string SliderEmoji(string tone) => tone switch { "professional" => "⭐", "playful" => "😄", "urgent" => "🔥", _ => "😍" };

    public static StoryCopy Write(StoryBrief b)
    {
        var tone = Tones.Contains(b.Tone) ? b.Tone : "friendly";
        var n = Math.Clamp(b.Slides, 2, 10);
        var themes = StoryThemes.ForTone(tone);
        string Theme(int i) => themes[((i == n - 1 ? 0 : i) + b.Round) % themes.Count];
        var f = new StoryFiller(b);

        // The ideas for the middle slides, in order.
        var middle = new List<string>();
        if (b.Stickers) middle.AddRange(["poll", "benefit", "story", "slider", "invite", "question", "benefit", "story"]);
        else middle.AddRange(["benefit", "story", "invite", "benefit", "story", "invite", "benefit", "story"]);

        var slides = new List<SlideCopy>();
        var hook = Hooks[tone][b.Round % 2];
        slides.Add(new SlideCopy(f.Fill(hook.Headline), f.FillOrNull(hook.Body), Theme(0), null,
            $"A bright, eye-catching photo or short video about {f.TopicLower}."));

        for (var i = 1; i < n - 1; i++)
        {
            var kind = middle[i - 1];
            slides.Add(Middle(kind, tone, i + b.Round, f, b, Theme(i)));
        }

        slides.Add(Closing(tone, f, b, Theme(n - 1)));

        if (!b.IncludeEmojis)
            slides = slides.Select(s => s with { Headline = Strip(s.Headline), Body = s.Body is null ? null : Strip(s.Body) }).ToList();

        return new StoryCopy(StoryParser.Fallback(b.Topic), slides);
    }

    private static SlideCopy Middle(string kind, string tone, int variant, StoryFiller f, StoryBrief b, string theme)
    {
        var image = $"A candid, behind-the-scenes shot related to {f.TopicLower}.";
        switch (kind)
        {
            case "poll":
            {
                var head = tone switch { "playful" => "Settle this for us 👀", "urgent" => "Quick vote", _ => "Quick question" };
                return new SlideCopy(head, null, theme, new StickerCopy("poll", f.Fill("What do you think about {t}?"), PollOptions(tone)), image);
            }
            case "slider":
                return new SlideCopy("Let's see how you feel", null, theme,
                    new StickerCopy("slider", f.Fill("How excited are you about {t}?"), Emoji: SliderEmoji(tone)), image);
            case "question":
                return new SlideCopy("Your turn", null, theme, new StickerCopy("question", f.Fill("Ask us anything about {t}")), image);
            default:
            {
                var p = Idea(kind, tone, variant);
                return new SlideCopy(f.Fill(p.Headline), f.FillOrNull(p.Body), theme, null, image);
            }
        }
    }

    private static SlideCopy Closing(string tone, StoryFiller f, StoryBrief b, string theme)
    {
        var cta = string.IsNullOrWhiteSpace(b.CallToAction) ? null : b.CallToAction.Trim();
        var headline = cta ?? tone switch
        {
            "professional" => "Learn more",
            "playful" => "Your move 😄",
            "urgent" => "Don't wait",
            _ => "Come say hi",
        };
        if (headline.Length > 80) headline = headline[..80].TrimEnd();
        var body = b.Link is not null && b.Stickers ? "Tap the link below." : f.Fill("From all of us at {B}.");
        var sticker = b.Link is not null && b.Stickers ? new StickerCopy("link", Label: "Learn more") : null;
        return new SlideCopy(headline, body, theme, sticker, "Your logo or storefront, with space left for the button.");
    }

    private static string Strip(string s) => PostText.StripEmoji(s).Trim();

    // ================================================================== revising

    /// <summary>
    /// Understands a handful of plain instructions ("make slide 2 shorter", "add a poll to slide 3", "no emojis"...) by looking for
    /// key words. It cannot read between the lines: an instruction it does not recognise changes nothing, and says so.
    /// </summary>
    public static RefineCopy Refine(IReadOnlyList<SlideCopy> current, StoryBrief b, string instruction, string scope, int? slideIndex, int maxSlides) =>
        StoryDemoRefiner.Run(current, b, instruction, scope, slideIndex, maxSlides);
}

/// <summary>Fills {B}, {T}, {t}, {A}, {a} in a template from the brief.</summary>
internal sealed class StoryFiller(StoryBrief b)
{
    private static string Sentence(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    // Lower-case the first letter of the topic unless it looks like a name or an acronym ("Instagram", "UPI", "iPhone 16").
    private static string Lower(string s) =>
        s.Length > 1 && (char.IsUpper(s[1]) || s.Take(10).Any(char.IsDigit)) ? s : s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];

    private readonly string _topic = b.Topic.Trim().TrimEnd('.', '!', '?', ' ');
    public string TopicLower => Lower(_topic);

    public string Fill(string template) => template
        .Replace("{B}", b.BusinessName)
        .Replace("{T}", Sentence(_topic))
        .Replace("{t}", Lower(_topic))
        .Replace("{A}", Sentence(b.Audience))
        .Replace("{a}", Lower(b.Audience));

    public string? FillOrNull(string? template) => template is null ? null : Fill(template);
}
