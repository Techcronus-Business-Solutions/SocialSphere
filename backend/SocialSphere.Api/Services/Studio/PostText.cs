using System.Text;
using System.Text.RegularExpressions;

namespace SocialSphere.Api.Services.Studio;

/// <summary>
/// The one rule for turning a post's parts into the text that gets published: hook, caption, call to action
/// and hashtags, each separated by a blank line. The Angular composer uses the same rule for its preview.
/// </summary>
public static partial class PostText
{
    public const int MaxHashtagLength = 60;

    public static string Compose(string? hook, string? caption, string? callToAction, IEnumerable<string>? hashtags)
    {
        var parts = new List<string>(4);
        Add(parts, hook);
        Add(parts, caption);
        Add(parts, callToAction);
        Add(parts, string.Join(' ', hashtags ?? []));
        return string.Join("\n\n", parts);
    }

    private static void Add(List<string> parts, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) parts.Add(value.Trim());
    }

    /// <summary>
    /// Cleans hashtags typed by a person or written by an AI: one leading "#", letters, digits and underscores only,
    /// no duplicates (ignoring case), no blanks, limited in number and length.
    /// </summary>
    public static List<string> NormalizeHashtags(IEnumerable<string?>? tags, int max)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in tags ?? [])
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            // A single entry may hold several tags ("#a #b"), so split on whitespace and commas first.
            foreach (var piece in raw.Split(new[] { ' ', ',', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var core = HashtagCharsRegex().Replace(piece.TrimStart('#'), "");
                if (core.Length == 0) continue;
                if (core.Length > MaxHashtagLength) core = core[..MaxHashtagLength];
                var tag = "#" + core;
                if (seen.Add(tag)) result.Add(tag);
                if (result.Count >= max) return result;
            }
        }
        return result;
    }

    /// <summary>If the last line(s) of a caption are only hashtags, moves them out so they aren't published twice.</summary>
    public static (string Caption, List<string> Moved) SplitTrailingHashtags(string caption)
    {
        var lines = caption.Replace("\r\n", "\n").Split('\n').ToList();
        var moved = new List<string>();
        while (lines.Count > 0)
        {
            var last = lines[^1].Trim();
            if (last.Length == 0) { lines.RemoveAt(lines.Count - 1); continue; }
            var words = last.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.All(w => w.StartsWith('#') && w.Length > 1))
            {
                moved.InsertRange(0, words);
                lines.RemoveAt(lines.Count - 1);
                continue;
            }
            break;
        }
        return (string.Join('\n', lines).Trim(), moved);
    }

    /// <summary>Removes emoji and pictographs, then tidies the spaces they leave behind.</summary>
    public static string StripEmoji(string text)
    {
        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++; // emoji live in the supplementary planes
                continue;
            }
            // Misc technical (clocks), misc symbols and dingbats, stars, variation selector, zero-width joiner.
            if ((int)c is (>= 0x2300 and <= 0x23FF) or (>= 0x2600 and <= 0x27BF) or (>= 0x2B00 and <= 0x2BFF) or 0xFE0F or 0x200D) continue;
            sb.Append(c);
        }
        return DoubleSpaceRegex().Replace(sb.ToString(), " ").Trim();
    }

    [GeneratedRegex(@"[^\p{L}\p{N}_]")]
    private static partial Regex HashtagCharsRegex();

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex DoubleSpaceRegex();
}
