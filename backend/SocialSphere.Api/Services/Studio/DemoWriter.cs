using System.Text;
using System.Text.RegularExpressions;
using SocialSphere.Api.Models;

namespace SocialSphere.Api.Services.Studio;

/// <summary>
/// The built-in writer used when OpenAI is not configured or cannot be reached. It is deterministic (the same
/// brief and round always give the same ideas), works offline and never invents facts: it only rearranges what the
/// person typed into a handful of sentence templates. Everything it writes is labeled demo content by the caller.
///
/// Five angles (announcement, story, question, benefit, invitation) in four tones. Instagram gets short paragraphs,
/// a "link in bio" call to action and about ten hashtags. Facebook gets a conversational paragraph, a clickable link
/// and up to three hashtags.
/// </summary>
public static partial class DemoWriter
{
    public static readonly string[] Angles = ["Announcement", "Story", "Question", "Benefit", "Invitation"];
    private static readonly string[] ToneOrder = ["friendly", "professional", "playful", "urgent"];

    private sealed record Set(string[] Hooks, string[] Bodies);

    // [angle, tone]. {B} business, {T}/{t} topic (sentence start / mid-sentence), {A}/{a} audience (same idea).
    private static readonly Set[,] Table =
    {
        { // Announcement
            new(["Big news from {B}: {T}", "We're excited to share: {T}"],
                ["We've been working on this for a while, and we can't wait for {a} to try it.", "It's made with {a} in mind, and we'd love to hear what you think."]),
            new(["Introducing: {T}", "An update from {B}: {T}"],
                ["Designed with {a} in mind, it reflects our commitment to quality and service.", "We built this to serve {a} better, and we welcome your feedback."]),
            new(["Drumroll, please: {T} 🥁", "Plot twist: {T} 👀"],
                ["{A}, we made this one with you in mind. No pressure, but we think you'll love it.", "Consider this your official heads-up. You're welcome in advance."]),
            new(["Happening now: {T}", "Don't miss it: {T}"],
                ["This one's for {a}, so make a plan to see it for yourself.", "{A}, now is the time. Come and see what it's all about."]),
        },
        { // Story
            new(["The story behind {t}", "Here's how it started: {T}"],
                ["It began with a simple idea and plenty of conversations with people like {a}. Now it's here, and we couldn't be happier.", "Every detail was chosen with care, from the first idea to the final touch. That's what {B} is all about."]),
            new(["Behind the scenes: {T}", "How we approached {t}"],
                ["Our team took the time to listen to {a} and refine every detail. The result reflects what we care about at {B}.", "Quality is in the details, and this was no exception. Here is a look at the thinking behind it."]),
            new(["Let us tell you a story about {t} 📖", "Spoiler alert: {T} 🤫"],
                ["It began as a \"what if?\" at {B}. A few experiments later, here we are. {A}, you're going to want to see this.", "No drama, just a lot of enthusiasm and a few happy accidents along the way."]),
            new(["Don't scroll past this: {T}", "You need to hear about this: {T}"],
                ["We've put real care into this for {a}, and we don't want you to miss it. Read on and see why.", "Here's the short version, and why we think it's worth your time."]),
        },
        { // Question
            new(["Quick question for {a}", "Tell us: what do you think about {t}?"],
                ["We're curious what you think about {t}, and your answers help us make {B} even better.", "We love hearing from you, so we're asking you directly: {T}."]),
            new(["A question for {a}", "Your view on {t}"],
                ["We value your input on {t}. Please share your perspective below.", "Your feedback shapes what we do next at {B}, starting with {t}."]),
            new(["Settle a debate for us 👀", "Hot take time: {t}"],
                ["We're talking about {t}, and Team {B} can't agree. So we're asking you. Be honest, we can take it.", "Vote with your comments: {T}. Strong opinions are encouraged."]),
            new(["We need your vote: {T}", "Quick: what do you think of {t}?"],
                ["It takes a few seconds, and your answer helps us decide what to do next.", "Reply now and tell us where you stand on {t}."]),
        },
        { // Benefit
            new(["Why {a} will love this", "Here's why it's worth a look: {T}"],
                ["{T}. It's designed to make things a little easier and a lot more enjoyable.", "We think {a} will enjoy it, and we've done everything we can to make it worth your time."]),
            new(["Why this matters for {a}", "What this means for you: {T}"],
                ["{T}. It's a practical way for us to deliver more value and a better experience.", "We focused on what matters most to {a}: quality, clarity and consistency."]),
            new(["Reasons to love this (a short list) ✨", "That's the whole pitch 😄: {T}"],
                ["Reason one: {T}. Reason two: we're still thinking of more. Reason three: see reason one.", "{T}. That's it, that's the pitch. Pretty good, right?"]),
            new(["Here's why you shouldn't wait: {T}", "Why now: {T}"],
                ["The sooner you check it out, the sooner you get to enjoy it. {A}, this is worth acting on.", "{T}. Don't put this one off, it's made for {a}."]),
        },
        { // Invitation
            new(["You're invited: {T}", "Come and join us: {T}"],
                ["Bring a friend and say hello. We'd love to see {a} there.", "Drop by, take a look and let us know what you think."]),
            new(["We invite you to learn more: {T}", "Join us: {T}"],
                ["We welcome {a} to find out more and experience it first-hand.", "Our team will be glad to answer any questions you have."]),
            new(["Consider this your invitation 💌: {T}", "Come hang out with us 🎈: {T}"],
                ["Dress code: just be yourself. {A}, we saved you a spot.", "Bring friends, bring good vibes, bring your questions. We'll handle the rest."]),
            new(["Join us now: {T}", "Come and see it: {T}"],
                ["Don't leave it until later. {A}, make time to come and see it.", "Make a plan today and bring someone along."]),
        },
    };

    private static readonly string[][] Closers =
    [
        ["Thanks for being part of the {B} family.", "We can't wait to see you.", "Hope to see you soon."],
        ["Thank you for your continued support.", "We look forward to serving you.", "Thank you for choosing {B}."],
        ["That's all. Go be awesome ✨", "You're welcome in advance.", "Okay, back to work. See you soon! 🙌"],
        ["Make a plan to be there.", "Don't let this one pass you by.", "Take a moment to act today."],
    ];

    private static readonly string[][] Ctas =
    [
        ["Come say hello and see for yourself.", "Send us a message, we'd love to chat.", "Save this post so you don't forget."],
        ["Contact us to learn more.", "Visit us to find out more.", "Send us a message to get started."],
        ["Tag a friend who needs this 👇", "Drop a 🙌 if you're in.", "Go on, treat yourself."],
        ["Visit us soon so you don't miss out.", "Come by today.", "Don't wait, reach out today."],
    ];

    private static readonly string[] QuestionCtas = ["Tell us in the comments.", "Share your thoughts in the comments.", "Tell us in the comments, we read every one."];

    private static readonly string[] InstagramLinkCtas =
        ["Tap the link in our bio to learn more.", "Find out more via the link in our bio.", "Link in bio, go go go 🔗", "Tap the link in our bio now."];

    private static readonly string[] FacebookLinkCtas =
        ["Find out more", "Learn more", "Peek at the details here", "Get the details now"];

    private static readonly string[] ToneEmoji = ["😊", "", "", "⏰"];

    private static readonly string[] Stopwords =
    [
        "the", "and", "for", "with", "our", "your", "new", "this", "that", "from", "off", "get", "now", "only", "all", "its",
        "are", "was", "has", "have", "will", "you", "launching", "introducing", "every", "each", "per", "into", "about"
    ];

    private static readonly string[] GenericTags =
    [
        "#smallbusiness", "#supportlocal", "#shoplocal", "#community", "#newarrivals", "#behindthescenes",
        "#instagood", "#weekendvibes", "#thankyou", "#localbusiness"
    ];

    // Words that stay capitalized in the middle of a sentence.
    private static readonly HashSet<string> ProperFirstWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday",
        "january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december",
        "christmas", "easter", "diwali", "halloween", "thanksgiving", "valentine", "valentine's", "ramadan", "eid", "hanukkah"
    };

    // ------------------------------------------------------------------ public API

    /// <summary>Writes <see cref="StudioBrief.Count"/> ideas, or rewrites <see cref="StudioBrief.Base"/> when one is given.</summary>
    public static List<RawOption> Write(StudioBrief brief)
    {
        var count = Math.Clamp(brief.Count, 1, 4);

        if (brief.Base is { } baseIdea && brief.Style is { } style)
        {
            if (style == "shorter") return Shorter(brief, baseIdea);
            var baseAngle = Array.FindIndex(Angles, a => a.Equals(baseIdea.Angle, StringComparison.OrdinalIgnoreCase));
            if (style == "different")
                return WriteSet(brief, count, startAngle: (Math.Max(baseAngle, 0) + 1) % Angles.Length, forcedAngle: null, toneOverride: null, avoid: baseIdea);
            // A tone name: keep the angle, change the voice.
            return WriteSet(brief, count, startAngle: Math.Max(baseAngle, 0), forcedAngle: Math.Max(baseAngle, 0), toneOverride: style, avoid: baseIdea);
        }

        return WriteSet(brief, count, startAngle: brief.Round * count % Angles.Length, forcedAngle: null, toneOverride: null, avoid: null);
    }

    // ------------------------------------------------------------------ writing

    private static List<RawOption> WriteSet(StudioBrief b, int count, int startAngle, int? forcedAngle, string? toneOverride, StudioOptionInput? avoid)
    {
        var tone = ToneIndex(toneOverride ?? b.Tone);
        var results = new List<RawOption>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var n = b.Round; results.Count < count && n < b.Round + 24; n++)
        {
            var k = results.Count;
            var angle = forcedAngle ?? (startAngle + k) % Angles.Length;
            var option = WriteOne(b, angle, tone, n, k);

            var key = option.Hook + "|" + option.Caption;
            if (avoid is not null && option.Hook == avoid.Hook && option.Caption == avoid.Caption.Trim()) continue;
            if (!seen.Add(key)) continue;
            results.Add(option);
        }
        return results;
    }

    private static RawOption WriteOne(StudioBrief b, int angle, int tone, int n, int k)
    {
        var set = Table[angle, tone];
        var biz = b.BusinessName;
        var topic = CleanTopic(b.Topic);
        var audience = string.IsNullOrWhiteSpace(b.Audience) ? "our community" : b.Audience.Trim();

        string Fill(string s) => s
            .Replace("{B}", biz)
            .Replace("{T}", Sentence(topic))
            .Replace("{t}", MidSentence(topic))
            .Replace("{A}", Sentence(audience))
            .Replace("{a}", MidSentence(audience));

        var hook = Fill(set.Hooks[n % set.Hooks.Length]);
        var body = Fill(set.Bodies[(n / 2 + n) % set.Bodies.Length]);
        var closer = Fill(Closers[tone][n % Closers[tone].Length]);

        if (b.IncludeEmojis && ToneEmoji[tone].Length > 0 && !hook.Any(char.IsSurrogate))
            hook = $"{hook} {ToneEmoji[tone]}";

        var isInstagram = b.Platform == SocialPlatform.Instagram;
        var caption = isInstagram ? $"{body}\n\n{closer}" : $"{body} {closer}";

        // Call to action: the person's own wording wins; otherwise one that fits the tone, angle and platform.
        var link = string.IsNullOrWhiteSpace(b.Link) ? null : b.Link.Trim();
        string cta;
        if (!string.IsNullOrWhiteSpace(b.CallToAction))
        {
            cta = b.CallToAction.Trim();
        }
        else if (link is not null)
        {
            if (isInstagram)
            {
                cta = InstagramLinkCtas[tone];
            }
            else
            {
                var prefix = FacebookLinkCtas[tone];
                cta = $"{prefix}: {link}";
                if (cta.Length > 200) { caption = $"{caption}\n\n{link}"; cta = prefix + "."; }
            }
        }
        else
        {
            cta = angle == 2 ? QuestionCtas[(n + k) % QuestionCtas.Length] : Fill(Ctas[tone][(n + k) % Ctas[tone].Length]);
        }

        if (hook.Length > 280) hook = TrimAtWord(hook, 280);
        if (cta.Length > 200) cta = TrimAtWord(cta, 200);

        var tags = BuildHashtags(topic, biz, new Random(StableSeed($"{b.Platform}|{topic}|{tone}|{angle}|{n}")), isInstagram ? 10 : 3);

        var shortTopic = ShortTopic(topic);
        var alt = Angles[angle] switch
        {
            "Story" => $"Behind-the-scenes photo of the team at {biz} working on {shortTopic}.",
            "Question" => $"Simple graphic with a question about {shortTopic}.",
            "Benefit" => $"Close-up photo showing {shortTopic} at {biz}.",
            "Invitation" => $"Customers enjoying {shortTopic} together at {biz}.",
            _ => $"Photo of {shortTopic} at {biz}."
        };

        var imageIdea = Angles[angle] switch
        {
            "Story" => "A candid behind-the-scenes shot of your team preparing or making it. Natural light, real people, no stock photos.",
            "Question" => "A bold, simple graphic with the question in large friendly type on a brand-colored background.",
            "Benefit" => "A close-up detail shot that shows what makes it special, with space for a short text overlay.",
            "Invitation" => "A warm photo of people enjoying it together, taken at eye level.",
            _ => "A bright, uncluttered photo of it with natural light and room for a short text overlay."
        };

        if (!b.IncludeEmojis)
        {
            hook = PostText.StripEmoji(hook);
            caption = PostText.StripEmoji(caption);
            cta = PostText.StripEmoji(cta);
        }

        return new RawOption(Angles[angle], hook, caption.Trim(), cta, tags, imageIdea, alt);
    }

    /// <summary>
    /// "Shorter" keeps the point and drops the rest: a trimmed caption, and a hook-only version.
    /// Only ever shortens what the person already has, so it adds no new claims.
    /// </summary>
    private static List<RawOption> Shorter(StudioBrief b, StudioOptionInput idea)
    {
        var maxTags = b.Platform == SocialPlatform.Instagram ? 5 : 2;
        var tags = PostText.NormalizeHashtags(idea.Hashtags, 60);
        var angle = string.IsNullOrWhiteSpace(idea.Angle) ? "Shorter" : idea.Angle!;
        var alt = $"Photo related to {ShortTopic(CleanTopic(b.Topic))} at {b.BusinessName}.";
        const string image = "A single clear photo or graphic. Shorter posts work best with one strong image.";

        var firstSentence = FirstSentence(idea.Caption);
        var results = new List<RawOption>
        {
            new(angle, idea.Hook, firstSentence, idea.CallToAction, tags.Take(maxTags).ToList(), image, alt)
        };

        if (!string.IsNullOrWhiteSpace(idea.Hook))
            results.Add(new RawOption(angle, null, idea.Hook!.Trim(), idea.CallToAction, tags.Take(Math.Min(maxTags, 3)).ToList(), image, alt));

        // Drop a version that ended up identical to what the person started with.
        return results
            .Where(r => !(r.Hook == idea.Hook && r.Caption == idea.Caption.Trim() && r.CallToAction == idea.CallToAction))
            .Take(2)
            .ToList();
    }

    // ------------------------------------------------------------------ hashtags

    private static List<string> BuildHashtags(string topic, string biz, Random rng, int max)
    {
        var tags = new List<string>();
        var bizTag = NonWordRegex().Replace(biz, "");
        if (bizTag.Length > 2) tags.Add("#" + bizTag);

        var words = WordRegex().Matches(topic.ToLowerInvariant())
            .Select(m => m.Value)
            .Where(w => w.Length > 3 && !Stopwords.Contains(w) && !w.All(char.IsDigit))
            .Distinct()
            .Take(4)
            .ToList();

        if (words.Count >= 2) tags.Add("#" + string.Concat(words.Take(2).Select(Sentence)));
        tags.AddRange(words.Select(w => "#" + w));

        foreach (var g in GenericTags.OrderBy(_ => rng.Next()))
        {
            if (tags.Count >= max) break;
            tags.Add(g);
        }
        return PostText.NormalizeHashtags(tags, max);
    }

    // ------------------------------------------------------------------ text helpers

    private static int ToneIndex(string tone)
    {
        var i = Array.IndexOf(ToneOrder, (tone ?? "").ToLowerInvariant());
        return i < 0 ? 0 : i;
    }

    private static string CleanTopic(string topic) => topic.Trim().TrimEnd('.', '!', '?', ',', ';', ':', ' ');

    private static string Sentence(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>
    /// Lower-cases the first letter so the phrase reads naturally inside a sentence, unless it looks like a proper
    /// noun: an acronym, a day or month, something with digits, or a phrase with other capitalized words.
    /// </summary>
    private static string MidSentence(string s)
    {
        var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return s;
        var first = words[0];
        if (first.Length < 2 || !char.IsUpper(first[0])) return s;
        if (first.Skip(1).Any(char.IsUpper) || first.Any(char.IsDigit)) return s;
        if (ProperFirstWords.Contains(first.TrimEnd(',', ':', ';'))) return s;
        if (words.Skip(1).Any(w => char.IsUpper(w[0]) && w != "I")) return s;
        return char.ToLowerInvariant(s[0]) + s[1..];
    }

    private static string FirstSentence(string text)
    {
        var flat = text.Replace("\r\n", "\n").Trim();
        var end = SentenceEndRegex().Match(flat);
        var sentence = end.Success ? flat[..(end.Index + 1)] : flat;
        sentence = sentence.Replace('\n', ' ').Trim();
        return sentence.Length > 220 ? TrimAtWord(sentence, 220) : sentence;
    }

    private static string TrimAtWord(string s, int max)
    {
        if (s.Length <= max) return s;
        var cut = s.LastIndexOf(' ', max - 1);
        var trimmed = (cut > max / 2 ? s[..cut] : s[..(max - 1)]).TrimEnd(' ', ',', ';', ':', '-');
        return trimmed + "…";
    }

    /// <summary>A short, mid-sentence version of the topic for alt text, cut at a word boundary without an ellipsis.</summary>
    private static string ShortTopic(string topic)
    {
        var t = MidSentence(topic);
        if (t.Length <= 55) return t;
        var cut = t.LastIndexOf(' ', 54);
        return (cut > 20 ? t[..cut] : t[..55]).TrimEnd(' ', ',', ';', ':', '-');
    }

    private static int StableSeed(string s)
    {
        unchecked
        {
            var h = 17;
            foreach (var c in s) h = h * 31 + c;
            return h;
        }
    }

    [GeneratedRegex(@"[^\p{L}\p{N}]")]
    private static partial Regex NonWordRegex();

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex WordRegex();

    [GeneratedRegex(@"[.!?](?=\s|$)")]
    private static partial Regex SentenceEndRegex();
}
