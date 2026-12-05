using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using SocialSphere.Api.Models;
using SocialSphere.Api.Services.Media;

namespace SocialSphere.Api.Services.Stories;

/// <summary>How a story's slides are written to, and read back from, the database.</summary>
public static class StoryJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    public static string Write(IReadOnlyList<StorySlideDto> slides) => JsonSerializer.Serialize(slides, Options);

    /// <summary>The saved slides. Never throws: a story whose JSON cannot be read comes back with no slides.</summary>
    public static List<StorySlideDto> Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<StorySlideDto>>(json, Options) ?? []; }
        catch (JsonException) { return []; }
    }
}

public sealed record StoryCheck(List<StorySlideDto> Slides, Dictionary<string, string[]> Errors)
{
    public bool Ok => Errors.Count == 0;
}

/// <summary>
/// The server never saves slides exactly as the browser sent them. This rebuilds every slide from scratch out of the
/// parts it understands: numbers are limited to sensible ranges, colours must be #rrggbb, text is trimmed and
/// capped, only the five sticker kinds exist, links must be http or https, and a picture or video can only be one
/// that the user uploaded and that still exists. Nothing the browser adds beyond that is kept, so the stored story
/// can be drawn safely however it was made (by hand, or by the AI, whose answer goes through here as well).
///
/// Small style slips (a size out of range, an odd colour) are quietly corrected. Real problems (a missing
/// answer in a quiz, a link that isn't a web address, a picture that no longer exists) are reported in plain
/// words so the person can fix them.
/// </summary>
public static partial class StoryValidator
{
    public const int MaxSlides = 12;
    public const int MaxElementsPerSlide = 12;
    public const int MaxStickersPerSlide = 4;
    public const int MaxTextLength = 280;
    public const int MaxQuestionLength = 120;
    public const int MaxOptionLength = 40;
    public const int MaxLabelLength = 40;
    public const int MaxUrlLength = 500;

    private static readonly string[] BackgroundTypes = ["color", "gradient", "image", "video"];
    private static readonly string[] StickerKinds = ["poll", "quiz", "question", "slider", "link"];
    private static readonly string[] Aligns = ["left", "center", "right"];
    private static readonly string[] Styles = ["plain", "highlight", "outline", "shadow"];
    private static readonly int[] Weights = [400, 500, 600, 700, 800, 900];

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex HexColor();

    [GeneratedRegex("^[A-Za-z0-9_-]{1,24}$")]
    private static partial Regex SafeId();

    public static StoryCheck Check(IReadOnlyList<StorySlideDto>? input, Guid uid, MediaStore media)
    {
        var errors = new Dictionary<string, string[]>();
        var slides = new List<StorySlideDto>();

        if (input is null || input.Count == 0)
        {
            errors["slides"] = ["A story needs at least one slide."];
            return new StoryCheck(slides, errors);
        }
        if (input.Count > MaxSlides)
        {
            errors["slides"] = [$"A story can have at most {MaxSlides} slides."];
            return new StoryCheck(slides, errors);
        }

        var problems = new List<string>();
        var usedSlideIds = new HashSet<string>();
        for (var i = 0; i < input.Count; i++)
        {
            var slide = Slide(input[i], i + 1, uid, media, problems);
            slide.Id = Unique(slide.Id, "s", usedSlideIds);
            slides.Add(slide);
        }
        if (problems.Count > 0) errors["slides"] = [.. problems];
        return new StoryCheck(slides, errors);
    }

    private static StorySlideDto Slide(StorySlideDto? s, int number, Guid uid, MediaStore media, List<string> problems)
    {
        s ??= new StorySlideDto();
        var label = $"Slide {number}";
        var outSlide = new StorySlideDto
        {
            Id = SafeId().IsMatch(s.Id ?? "") ? s.Id! : "",
            Background = Background(s.Background, label, uid, media, problems),
            ImageIdea = Clean(s.ImageIdea, 200, multiline: false),
        };

        var elements = s.Elements ?? [];
        if (elements.Count > MaxElementsPerSlide)
        {
            problems.Add($"{label}: at most {MaxElementsPerSlide} items fit on a slide. Remove some.");
            elements = elements.Take(MaxElementsPerSlide).ToList();
        }

        var ids = new HashSet<string>();
        var stickers = 0;
        foreach (var e in elements)
        {
            if (e is null) continue;
            var clean = Element(e, label, problems);
            if (clean is null) continue;
            if (clean.Type == "sticker" && ++stickers > MaxStickersPerSlide)
            {
                problems.Add($"{label}: at most {MaxStickersPerSlide} stickers fit on a slide.");
                continue;
            }
            clean.Id = Unique(clean.Id, "e", ids);
            outSlide.Elements.Add(clean);
        }
        return outSlide;
    }

    private static StoryBackgroundDto Background(StoryBackgroundDto? b, string label, Guid uid, MediaStore media, List<string> problems)
    {
        b ??= new StoryBackgroundDto();
        var type = BackgroundTypes.Contains(b.Type) ? b.Type : "gradient";
        var outBg = new StoryBackgroundDto
        {
            Type = type,
            Color = Hex(b.Color, "#7c3aed"),
            From = Hex(b.From, "#7c3aed"),
            To = Hex(b.To, "#db2777"),
            Angle = Math.Round(Clamp(b.Angle ?? 160, 0, 360), 1),
            Dim = Math.Round(Clamp(b.Dim ?? 0, 0, 0.7), 2),
            Theme = StoryThemes.Find(b.Theme)?.Name,
        };

        if (type == "image")
        {
            if (!MediaStore.IsImageName(b.MediaName) || !media.Exists(uid, b.MediaName!))
            {
                problems.Add($"{label}: the background picture isn't available any more. Choose another one.");
                outBg.Type = "gradient";
            }
            else outBg.MediaName = b.MediaName;
        }
        else if (type == "video")
        {
            if (!MediaStore.IsVideoName(b.MediaName) || !media.Exists(uid, b.MediaName!))
            {
                problems.Add($"{label}: the background video isn't available any more. Choose another one.");
                outBg.Type = "gradient";
            }
            else
            {
                outBg.MediaName = b.MediaName;
                // The still picture is optional, but if one is named it has to be a real picture of this user's.
                if (b.PosterName is not null)
                {
                    if (MediaStore.IsImageName(b.PosterName) && media.Exists(uid, b.PosterName)) outBg.PosterName = b.PosterName;
                    else problems.Add($"{label}: the video's cover picture isn't available any more.");
                }
            }
        }
        return outBg;
    }

    private static StoryElementDto? Element(StoryElementDto e, string label, List<string> problems)
    {
        var w = Clamp(e.W, 0.1, 1);
        var clean = new StoryElementDto
        {
            Id = SafeId().IsMatch(e.Id ?? "") ? e.Id! : "",
            Type = e.Type,
            W = Math.Round(w, 4),
            X = Math.Round(Clamp(e.X, 0, 1 - w), 4),
            Y = Math.Round(Clamp(e.Y, 0, 0.98), 4),
        };

        switch (e.Type)
        {
            case "text":
            {
                var text = Clean(e.Text, int.MaxValue, multiline: true);
                if (string.IsNullOrEmpty(text)) return null;            // an empty text box is nothing: drop it
                if (text.Length > MaxTextLength)
                {
                    problems.Add($"{label}: a piece of text is {text.Length} characters long. The limit is {MaxTextLength}.");
                    text = text[..MaxTextLength];
                }
                clean.Text = text;
                clean.FontSize = Math.Round(Clamp(e.FontSize ?? 0.06, 0.02, 0.2), 4);
                clean.Color = Hex(e.Color, "#ffffff");
                clean.Weight = Weights.OrderBy(x => Math.Abs(x - (e.Weight ?? 700))).First();
                clean.Align = e.Align is not null && Aligns.Contains(e.Align) ? e.Align : "center";
                clean.Style = e.Style is not null && Styles.Contains(e.Style) ? e.Style : "plain";
                return clean;
            }
            case "sticker":
                return Sticker(e, clean, label, problems);
            default:
                problems.Add($"{label}: an item of type \"{Clean(e.Type, 20, false)}\" isn't supported.");
                return null;
        }
    }

    private static StoryElementDto? Sticker(StoryElementDto e, StoryElementDto clean, string label, List<string> problems)
    {
        if (e.Kind is null || !StickerKinds.Contains(e.Kind))
        {
            problems.Add($"{label}: a sticker of kind \"{Clean(e.Kind, 20, false)}\" isn't supported. Use a poll, quiz, question box, slider or link.");
            return null;
        }
        clean.Kind = e.Kind;
        var question = Clean(e.Question, MaxQuestionLength + 1, false);
        if (question is not null && question.Length > MaxQuestionLength)
        {
            problems.Add($"{label}: a sticker's question is longer than {MaxQuestionLength} characters.");
            question = question[..MaxQuestionLength];
        }

        switch (e.Kind)
        {
            case "poll":
            {
                var options = Options(e.Options, label, problems);
                if (string.IsNullOrEmpty(question)) { problems.Add($"{label}: the poll needs a question."); return null; }
                if (options.Count != 2) { problems.Add($"{label}: a poll needs exactly two answers."); return null; }
                clean.Question = question;
                clean.Options = options;
                return clean;
            }
            case "quiz":
            {
                var options = Options(e.Options, label, problems);
                if (string.IsNullOrEmpty(question)) { problems.Add($"{label}: the quiz needs a question."); return null; }
                if (options.Count is < 2 or > 4) { problems.Add($"{label}: a quiz needs two to four answers."); return null; }
                if (e.CorrectIndex is not { } correct || correct < 0 || correct >= options.Count)
                {
                    problems.Add($"{label}: mark which quiz answer is the right one.");
                    return null;
                }
                clean.Question = question;
                clean.Options = options;
                clean.CorrectIndex = correct;
                return clean;
            }
            case "question":
                clean.Question = string.IsNullOrEmpty(question) ? "Ask me anything" : question;
                return clean;
            case "slider":
            {
                if (string.IsNullOrEmpty(question)) { problems.Add($"{label}: the slider needs a question."); return null; }
                clean.Question = question;
                var emoji = Clean(e.Emoji, 16, false);
                clean.Emoji = string.IsNullOrEmpty(emoji) || emoji.Length > 8 ? "😍" : emoji;
                return clean;
            }
            default:     // link
            {
                var url = Clean(e.Url, MaxUrlLength + 1, false);
                if (!IsHttpUrl(url))
                {
                    problems.Add($"{label}: the link sticker needs a web address that starts with http:// or https://.");
                    return null;
                }
                var text = Clean(e.Label, MaxLabelLength + 1, false);
                clean.Url = url;
                clean.Label = string.IsNullOrEmpty(text) ? "Learn more" : text.Length > MaxLabelLength ? text[..MaxLabelLength] : text;
                return clean;
            }
        }
    }

    private static List<string> Options(IReadOnlyList<string>? options, string label, List<string> problems)
    {
        var result = new List<string>();
        foreach (var raw in options ?? [])
        {
            var text = Clean(raw, MaxOptionLength + 1, false);
            if (string.IsNullOrEmpty(text)) continue;
            if (text.Length > MaxOptionLength)
            {
                problems.Add($"{label}: an answer is longer than {MaxOptionLength} characters.");
                text = text[..MaxOptionLength];
            }
            result.Add(text);
            if (result.Count == 4) break;
        }
        return result;
    }

    /// <summary>A web address a person could open: http or https, a host, no spaces, a sensible length.</summary>
    public static bool IsHttpUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) && url.Length <= MaxUrlLength && !url.Any(char.IsWhiteSpace)
        && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && !string.IsNullOrEmpty(uri.Host) && string.IsNullOrEmpty(uri.UserInfo);

    // ---------------------------------------------------------------- helpers

    /// <summary>Trims, removes control characters (new lines are kept for multi-line text) and limits the length. Null stays null.</summary>
    public static string? Clean(string? s, int max, bool multiline)
    {
        if (s is null) return null;
        var sb = new StringBuilder(Math.Min(s.Length, 1024));
        foreach (var ch in s.Replace("\r\n", "\n").Replace('\r', '\n'))
        {
            if (ch == '\n') { if (multiline) sb.Append('\n'); else sb.Append(' '); }
            else if (ch == '\t') sb.Append(' ');
            else if (!char.IsControl(ch)) sb.Append(ch);
        }
        var text = sb.ToString().Trim();
        return text.Length > max ? text[..max] : text;
    }

    private static string Hex(string? value, string fallback) => value is not null && HexColor().IsMatch(value) ? value.ToLowerInvariant() : fallback;

    private static double Clamp(double v, double min, double max) =>
        double.IsNaN(v) || double.IsInfinity(v) ? min : Math.Min(Math.Max(v, min), max);

    /// <summary>Keeps ids unique within a slide or story, making a new one when an id is missing or already taken.</summary>
    private static string Unique(string? id, string prefix, HashSet<string> taken)
    {
        if (!string.IsNullOrEmpty(id) && taken.Add(id)) return id;
        string next;
        do { next = prefix + Guid.NewGuid().ToString("N")[..8]; } while (!taken.Add(next));
        return next;
    }
}
