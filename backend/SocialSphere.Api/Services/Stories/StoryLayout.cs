using SocialSphere.Api.Models;

namespace SocialSphere.Api.Services.Stories;

/// <summary>
/// Turns a writer's words into a laid-out slide, and applies a revision to a slide that already exists without
/// disturbing what the person arranged by hand. Positions are shares of the slide (see <see cref="StorySlideDto"/>).
/// Text is kept out of the top and bottom strips that Instagram covers with its own buttons.
/// </summary>
public static class StoryLayout
{
    private const double SafeTop = 0.14;
    private const double SafeBottom = 0.84;
    private const double AspectHeightOverWidth = 16.0 / 9.0;

    // ---------------------------------------------------------------- new slides

    public static StorySlideDto BuildSlide(SlideCopy copy, string fallbackTheme)
    {
        var theme = StoryThemes.Find(copy.Theme) ?? StoryThemes.Find(fallbackTheme) ?? StoryThemes.At(0);
        var slide = new StorySlideDto { Id = NewId("s"), ImageIdea = copy.ImageIdea, Background = ThemeBackground(theme) };

        var headline = copy.Headline.Trim();
        var body = string.IsNullOrWhiteSpace(copy.Body) ? null : copy.Body.Trim();
        var headSize = HeadlineSize(headline.Length);
        var headHeight = TextHeight(headline, headSize, 0.84);
        var bodySize = BodySize(body?.Length ?? 0);
        var bodyHeight = body is null ? 0 : TextHeight(body, bodySize, 0.84);
        var gap = body is null ? 0 : 0.025;
        var total = headHeight + gap + bodyHeight;

        var stickerHeight = copy.Sticker is null ? 0 : StickerHeight(copy.Sticker);
        var top = copy.Sticker is null
            ? Math.Clamp(0.47 - total / 2, SafeTop + 0.02, 0.6)
            : SafeTop + 0.01;

        slide.Elements.Add(Text(headline, 0.08, top, 0.84, headSize, theme.Text, 800));
        var bottom = top + headHeight;
        if (body is not null)
        {
            slide.Elements.Add(Text(body, 0.08, bottom + gap, 0.84, bodySize, theme.Text, 500));
            bottom += gap + bodyHeight;
        }
        if (copy.Sticker is { } sticker)
            slide.Elements.Add(Sticker(sticker, FreeY(bottom, stickerHeight)));
        return slide;
    }

    public static StoryBackgroundDto ThemeBackground(StoryTheme t) =>
        new() { Type = "gradient", From = t.From, To = t.To, Angle = t.Angle, Color = t.From, Dim = 0, Theme = t.Name };

    // ---------------------------------------------------------------- reading a slide as words

    /// <summary>The words, theme and sticker of a slide, as the writer sees them.</summary>
    public static SlideCopy ToCopy(StorySlideDto slide, int? from = null)
    {
        var (head, bodies) = SplitText(slide);
        var sticker = slide.Elements.FirstOrDefault(e => e.Type == "sticker");
        return new SlideCopy(
            Headline: head?.Text ?? "",
            Body: bodies.Count == 0 ? null : string.Join("\n", bodies.Select(b => b.Text)),
            Theme: slide.Background.Theme ?? "custom",
            Sticker: sticker is null ? null : new StickerCopy(sticker.Kind ?? "poll", sticker.Question, sticker.Options, sticker.CorrectIndex, sticker.Emoji, sticker.Label, sticker.Url),
            ImageIdea: slide.ImageIdea,
            From: from);
    }

    /// <summary>The biggest text on the slide is its headline; the rest, top to bottom, is its body.</summary>
    private static (StoryElementDto? Head, List<StoryElementDto> Bodies) SplitText(StorySlideDto slide)
    {
        var texts = slide.Elements.Where(e => e.Type == "text").ToList();
        var head = texts.OrderByDescending(e => e.FontSize ?? 0).ThenBy(e => e.Y).FirstOrDefault();
        return (head, texts.Where(e => e != head).OrderBy(e => e.Y).ToList());
    }

    // ---------------------------------------------------------------- applying a revision

    /// <summary>
    /// A copy of <paramref name="existing"/> with the writer's changes applied. Only what actually changed is touched, so
    /// text the person moved or resized stays where they put it, and a slide with a picture or video behind it keeps it.
    /// </summary>
    public static StorySlideDto Apply(StorySlideDto existing, SlideCopy copy, string? defaultLink)
    {
        var slide = StoryJson.Read(StoryJson.Write([existing])).First();
        var before = ToCopy(existing);
        var (head, bodies) = SplitText(slide);

        // Colour theme (only for plain colour or gradient backgrounds; a picture or video is never replaced).
        var newTheme = StoryThemes.Find(copy.Theme);
        if (newTheme is not null && !string.Equals(newTheme.Name, before.Theme, StringComparison.OrdinalIgnoreCase)
            && slide.Background.Type is "gradient" or "color")
        {
            var old = StoryThemes.Find(before.Theme);
            slide.Background = ThemeBackground(newTheme);
            // Text that still had the old theme's colour follows the new one; text the person coloured themselves is left alone.
            foreach (var e in slide.Elements.Where(e => e.Type == "text" && old is not null && string.Equals(e.Color, old.Text, StringComparison.OrdinalIgnoreCase)))
                e.Color = newTheme.Text;
        }

        // Headline.
        var newHead = copy.Headline.Trim();
        if (newHead.Length > 0 && newHead != before.Headline)
        {
            if (head is not null) head.Text = newHead;
            else
            {
                head = Text(newHead, 0.08, SafeTop + 0.02, 0.84, HeadlineSize(newHead.Length), (newTheme ?? StoryThemes.Find(before.Theme) ?? StoryThemes.At(0)).Text, 800);
                slide.Elements.Insert(0, head);
            }
        }

        // Body.
        var newBody = string.IsNullOrWhiteSpace(copy.Body) ? null : copy.Body.Trim();
        if (newBody != before.Body)
        {
            if (newBody is null)
            {
                foreach (var b in bodies) slide.Elements.Remove(b);
            }
            else if (bodies.Count > 0)
            {
                bodies[0].Text = newBody;
                foreach (var extra in bodies.Skip(1)) slide.Elements.Remove(extra);
            }
            else
            {
                var y = head is null ? 0.4 : head.Y + TextHeight(head.Text ?? "", head.FontSize ?? 0.07, head.W) + 0.025;
                var color = head?.Color ?? "#ffffff";
                slide.Elements.Add(Text(newBody, head?.X ?? 0.08, Math.Min(y, SafeBottom - 0.1), head?.W ?? 0.84, BodySize(newBody.Length), color, 500));
            }
        }

        // Sticker.
        var current = slide.Elements.FirstOrDefault(e => e.Type == "sticker");
        var wanted = copy.Sticker is null ? null : Fill(copy.Sticker, current, defaultLink);
        if (!SameSticker(before.Sticker, wanted))
        {
            if (wanted is null)
            {
                if (current is not null) slide.Elements.Remove(current);
            }
            else if (current is null)
            {
                var bottom = slide.Elements.Where(e => e.Type == "text").Select(e => e.Y + TextHeight(e.Text ?? "", e.FontSize ?? 0.06, e.W)).DefaultIfEmpty(SafeTop).Max();
                slide.Elements.Add(Sticker(wanted, FreeY(bottom, StickerHeight(wanted))));
            }
            else
            {
                var made = Sticker(wanted, current.Y);
                made.Id = current.Id;
                if (current.Kind == wanted.Kind) { made.X = current.X; made.W = current.W; }
                slide.Elements[slide.Elements.IndexOf(current)] = made;
            }
        }

        if (copy.ImageIdea is not null) slide.ImageIdea = copy.ImageIdea;
        return slide;
    }

    /// <summary>A link sticker's address is never the writer's to choose: it keeps the existing one, or uses the link from the brief.</summary>
    private static StickerCopy? Fill(StickerCopy s, StoryElementDto? current, string? defaultLink)
    {
        if (s.Kind != "link") return s;
        var url = current is { Kind: "link", Url: { } u } ? u : defaultLink;
        return url is null ? null : s with { Url = url };
    }

    private static bool SameSticker(StickerCopy? a, StickerCopy? b)
    {
        if (a is null || b is null) return a is null && b is null;
        return a.Kind == b.Kind && a.Question == b.Question && a.CorrectIndex == b.CorrectIndex && a.Emoji == b.Emoji
               && a.Label == b.Label && a.Url == b.Url && (a.Options ?? []).SequenceEqual(b.Options ?? []);
    }

    // ---------------------------------------------------------------- pieces

    public static StoryElementDto Text(string text, double x, double y, double w, double size, string color, int weight) => new()
    {
        Id = NewId("e"), Type = "text", Text = text, X = x, Y = Math.Round(y, 4), W = w, FontSize = size, Color = color, Weight = weight, Align = "center", Style = "plain",
    };

    public static StoryElementDto Sticker(StickerCopy s, double y)
    {
        var link = s.Kind == "link";
        return new StoryElementDto
        {
            Id = NewId("e"), Type = "sticker", Kind = s.Kind,
            X = link ? 0.2 : 0.1, W = link ? 0.6 : 0.8, Y = Math.Round(y, 4),
            Question = s.Question, Options = s.Options?.ToList(), CorrectIndex = s.CorrectIndex,
            Emoji = s.Emoji, Label = s.Label, Url = s.Url,
        };
    }

    /// <summary>Where a sticker goes: below the text, but low enough to leave the headline room, and clear of the bottom strip.</summary>
    private static double FreeY(double textBottom, double stickerHeight) =>
        Math.Clamp(Math.Max(textBottom + 0.04, 0.56), SafeTop, Math.Max(SafeTop, SafeBottom - stickerHeight));

    private static double HeadlineSize(int length) => length switch { <= 18 => 0.1, <= 36 => 0.085, <= 64 => 0.07, _ => 0.058 };

    private static double BodySize(int length) => length switch { 0 => 0.05, <= 90 => 0.05, <= 160 => 0.045, _ => 0.04 };

    /// <summary>
    /// A rough height (as a share of the slide's height) for text of a given size and width. It only has to be close
    /// enough to stack the pieces without overlapping: the player draws the real thing.
    /// </summary>
    public static double TextHeight(string text, double fontSize, double width)
    {
        var charsPerLine = Math.Max(4, (int)Math.Floor(width / (fontSize * 0.56)));
        var lines = 0;
        foreach (var paragraph in text.Split('\n'))
            lines += Math.Max(1, (int)Math.Ceiling(paragraph.Length / (double)charsPerLine));
        return lines * fontSize * 1.22 / AspectHeightOverWidth;
    }

    public static double StickerHeight(StickerCopy s) => s.Kind switch
    {
        "poll" => 0.17,
        "quiz" => 0.14 + 0.055 * (s.Options?.Count ?? 2),
        "link" => 0.06,
        _ => 0.15,
    };

    private static string NewId(string prefix) => prefix + Guid.NewGuid().ToString("N")[..8];
}
