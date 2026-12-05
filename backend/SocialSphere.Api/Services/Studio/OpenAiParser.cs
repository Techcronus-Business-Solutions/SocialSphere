using System.Text.Json;
using SocialSphere.Api.Models;

namespace SocialSphere.Api.Services.Studio;

/// <summary>
/// Turns OpenAI's JSON answer into checked <see cref="RawOption"/>s. The answer is untrusted text: every field is
/// type-checked, trimmed and limited, hashtags are cleaned, and anything unusable is dropped.
/// </summary>
public static class OpenAiParser
{
    /// <summary>Returns the usable options (possibly none) or null when the answer is not the expected JSON at all.</summary>
    public static List<RawOption>? Parse(string content, StudioBrief brief)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(content); }
        catch (JsonException) { return null; }

        using (doc)
        {
            var root = doc.RootElement;
            JsonElement items = default;
            var found = false;

            if (root.ValueKind == JsonValueKind.Array) { items = root; found = true; }
            else if (root.ValueKind == JsonValueKind.Object)
            {
                foreach (var name in new[] { "options", "posts", "ideas", "variations" })
                {
                    if (TryGet(root, name, out var arr) && arr.ValueKind == JsonValueKind.Array) { items = arr; found = true; break; }
                }
            }
            if (!found) return null;

            var isInstagram = brief.Platform == SocialPlatform.Instagram;
            var maxTags = isInstagram ? 12 : 4;
            var link = string.IsNullOrWhiteSpace(brief.Link) ? null : brief.Link.Trim();
            var result = new List<RawOption>();
            var index = 0;

            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                index++;

                var caption = Str(item, "caption") ?? Str(item, "body") ?? Str(item, "text") ?? "";
                var tags = new List<string>(Tags(item));
                var split = PostText.SplitTrailingHashtags(caption);
                caption = split.Caption;
                tags.AddRange(split.Moved);

                var hook = Clean(Str(item, "hook"), 200);
                var cta = Clean(Str(item, "callToAction") ?? Str(item, "cta"), 200);

                // The person's own call to action always wins over the model's.
                if (!string.IsNullOrWhiteSpace(brief.CallToAction)) cta = Clean(brief.CallToAction, 200);

                if (link is not null)
                {
                    if (isInstagram)
                    {
                        caption = caption.Replace(link, "the link in our bio");
                        cta = cta?.Replace(link, "the link in our bio");
                    }
                    else if (cta is null || !cta.Contains(link, StringComparison.OrdinalIgnoreCase))
                    {
                        var withLink = $"{cta} {link}".Trim();
                        cta = withLink.Length <= 200 ? withLink : cta;
                    }
                }

                if (!brief.IncludeEmojis)
                {
                    caption = PostText.StripEmoji(caption);
                    hook = hook is null ? null : PostText.StripEmoji(hook);
                    cta = cta is null ? null : PostText.StripEmoji(cta);
                }

                caption = caption.Trim();
                if (caption.Length == 0) continue;

                var angle = Clean(Str(item, "angle"), 40) ?? $"Option {index}";
                var image = Clean(Str(item, "imageIdea") ?? Str(item, "image"), 300)
                            ?? "A clear, well-lit photo that shows what the post is about.";
                var alt = Clean(Str(item, "altText") ?? Str(item, "alt"), 125) ?? "Photo that goes with this post.";

                result.Add(new RawOption(angle, hook, caption, cta, PostText.NormalizeHashtags(tags, maxTags), image, alt));
                if (result.Count >= brief.Count) break;
            }
            return result;
        }
    }

    private static bool TryGet(JsonElement obj, string name, out JsonElement value)
    {
        foreach (var p in obj.EnumerateObject())
        {
            if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) { value = p.Value; return true; }
        }
        value = default;
        return false;
    }

    private static string? Str(JsonElement obj, string name) =>
        TryGet(obj, name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static IEnumerable<string> Tags(JsonElement obj)
    {
        if (!TryGet(obj, "hashtags", out var v)) yield break;
        if (v.ValueKind == JsonValueKind.String)
        {
            if (v.GetString() is { } s) yield return s;
        }
        else if (v.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in v.EnumerateArray())
                if (e.ValueKind == JsonValueKind.String && e.GetString() is { } s) yield return s;
        }
    }

    private static string? Clean(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        return v.Length <= max ? v : v[..(max - 1)].TrimEnd() + "…";
    }
}
