using System.Text.Json;
using SocialSphere.Api.Services.Studio;

namespace SocialSphere.Api.Services.Stories;

/// <summary>
/// Turns OpenAI's JSON answer into <see cref="SlideCopy"/> values. The answer is untrusted text: every field is type-checked,
/// cleaned and limited, an unknown theme or sticker kind is dropped, and a link's address is never taken from it.
/// (Anything that survives is also rebuilt by <see cref="StoryValidator"/> when the slides are made.)
/// </summary>
public static class StoryParser
{
    private static readonly string[] Kinds = ["poll", "quiz", "question", "slider", "link"];

    public static StoryCopy? ParseStory(string content, StoryBrief brief)
    {
        if (!TryRoot(content, out var doc)) return null;
        using (doc)
        {
            var root = doc.RootElement;
            var slides = Slides(root, brief.Slides, brief.IncludeEmojis, existing: 0);
            if (slides is null || slides.Count == 0) return null;
            var title = Clean(Str(root, "title"), 60) ?? Fallback(brief.Topic);
            return new StoryCopy(title, slides);
        }
    }

    /// <param name="existing">How many slides the story had, so a "from" pointing outside it is treated as a new slide.</param>
    public static RefineCopy? ParseRefine(string content, StoryBrief brief, int existing, int maxSlides)
    {
        if (!TryRoot(content, out var doc)) return null;
        using (doc)
        {
            var root = doc.RootElement;
            // One more than the plan allows is read, so the caller can tell the writer went over and say so.
            var slides = Slides(root, maxSlides + 1, brief.IncludeEmojis, existing);
            if (slides is null || slides.Count == 0) return null;
            var reply = Clean(Str(root, "reply"), 300) ?? "Done.";
            return new RefineCopy(reply, slides, Clean(Str(root, "title"), 60));
        }
    }

    private static List<SlideCopy>? Slides(JsonElement root, int max, bool emojis, int existing)
    {
        JsonElement items;
        if (root.ValueKind == JsonValueKind.Array) items = root;
        else if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("slides", out items) || items.ValueKind != JsonValueKind.Array) return null;

        var result = new List<SlideCopy>();
        var usedFrom = new HashSet<int>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var headline = Clean(Str(item, "headline"), 100);
            if (string.IsNullOrEmpty(headline)) continue;
            var body = Clean(Str(item, "body"), 220);

            int? from = null;
            if (item.TryGetProperty("from", out var f) && f.ValueKind == JsonValueKind.Number && f.TryGetInt32(out var n)
                && n >= 0 && n < existing && usedFrom.Add(n))
                from = n;

            if (!emojis) { headline = StripEmoji(headline); body = body is null ? null : StripEmoji(body); }

            var theme = Str(item, "theme")?.Trim().ToLowerInvariant();
            theme = theme == "custom" || StoryThemes.Find(theme) is not null ? theme : (from is null ? "" : "custom");

            result.Add(new SlideCopy(headline, string.IsNullOrEmpty(body) ? null : body, theme ?? "", Sticker(item, emojis), Clean(Str(item, "imageIdea"), 200), from));
            if (result.Count == max) break;
        }
        return result;
    }

    private static StickerCopy? Sticker(JsonElement slide, bool emojis)
    {
        if (!slide.TryGetProperty("sticker", out var s) || s.ValueKind != JsonValueKind.Object) return null;
        var kind = Str(s, "kind")?.Trim().ToLowerInvariant();
        if (kind is null || !Kinds.Contains(kind)) return null;

        var question = Clean(Str(s, "question"), 120);
        var options = new List<string>();
        if (s.TryGetProperty("options", out var o) && o.ValueKind == JsonValueKind.Array)
            foreach (var x in o.EnumerateArray())
                if (x.ValueKind == JsonValueKind.String && Clean(x.GetString(), 40) is { Length: > 0 } opt)
                {
                    options.Add(emojis ? opt : StripEmoji(opt));
                    if (options.Count == 4) break;
                }

        int? correct = s.TryGetProperty("correctIndex", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var ci) ? ci : null;
        if (!emojis) question = question is null ? null : StripEmoji(question);

        switch (kind)
        {
            case "poll":
                return string.IsNullOrEmpty(question) || options.Count < 2 ? null : new StickerCopy("poll", question, options.Take(2).ToList());
            case "quiz":
                return string.IsNullOrEmpty(question) || options.Count < 2 || correct is not { } k || k < 0 || k >= options.Count
                    ? null : new StickerCopy("quiz", question, options, k);
            case "question":
                return new StickerCopy("question", string.IsNullOrEmpty(question) ? "Ask me anything" : question);
            case "slider":
                return string.IsNullOrEmpty(question) ? null : new StickerCopy("slider", question, Emoji: Clean(Str(s, "emoji"), 8));
            default:     // link: only the label; the address is added by the server from the brief
                return new StickerCopy("link", Label: Clean(Str(s, "label"), 40));
        }
    }

    // ---------------------------------------------------------------- helpers

    private static bool TryRoot(string content, out JsonDocument doc)
    {
        try { doc = JsonDocument.Parse(content); return true; }
        catch (JsonException) { doc = null!; return false; }
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string? Clean(string? s, int max) => StoryValidator.Clean(s, max, multiline: false) is { Length: > 0 } t ? t : null;

    private static string StripEmoji(string s) => PostText.StripEmoji(s).Trim();

    public static string Fallback(string topic)
    {
        var t = topic.Trim();
        if (t.Length <= 60) return t;
        var cut = t[..60];
        var space = cut.LastIndexOf(' ');
        return (space > 30 ? cut[..space] : cut).TrimEnd();
    }
}
