using System.Text.RegularExpressions;
using SocialSphere.Api.Services.Studio;

namespace SocialSphere.Api.Services.Stories;

/// <summary>
/// The built-in writer's way of following a chat instruction. It looks for plain key words (shorter, funnier, "add a poll",
/// "remove slide 3", "no emojis", a colour name...) and applies them to the story's words. It does not understand
/// anything else: an instruction it cannot read changes nothing, and the reply says so and gives examples. It
/// never makes up facts (a quiz it adds is an empty template for the person to fill in).
/// </summary>
internal static partial class StoryDemoRefiner
{
    public const string Examples =
        "\"make slide 2 shorter\", \"make it funnier\", \"make it more urgent\", \"add a poll to slide 3\", \"add a question box\", " +
        "\"remove the poll\", \"no emojis\", \"use the ocean colours\", \"add a slide about opening hours\" or \"remove slide 4\"";

    [GeneratedRegex(@"\bslides?\s+((?:#?\d{1,2}\s*(?:,|and|&)?\s*)+)")]
    private static partial Regex SlideNumbers();

    [GeneratedRegex(@"\d{1,2}")]
    private static partial Regex Digits();

    private static readonly string[] Ordinals = ["first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth"];

    public static RefineCopy Run(IReadOnlyList<SlideCopy> current, StoryBrief b, string instruction, string scope, int? slideIndex, int maxSlides)
    {
        var slides = current.Select((s, i) => s with { From = i }).ToList();
        var lower = " " + instruction.ToLowerInvariant().Trim() + " ";
        var f = new StoryFiller(b);
        var notes = new List<string>();
        var recognised = false;

        // ---------------- which slides
        var named = new List<int>();
        string? problem = null;
        foreach (Match m in SlideNumbers().Matches(lower))
            foreach (Match d in Digits().Matches(m.Groups[1].Value))
            {
                var n = int.Parse(d.Value);
                if (n < 1 || n > slides.Count) problem ??= $"This story has {slides.Count} {(slides.Count == 1 ? "slide" : "slides")}, so there is no slide {n}.";
                else if (!named.Contains(n - 1)) named.Add(n - 1);
            }
        for (var i = 0; i < Ordinals.Length && i < slides.Count; i++)
            if (lower.Contains($" {Ordinals[i]} slide") && !named.Contains(i)) named.Add(i);
        if (lower.Contains(" last slide") && !named.Contains(slides.Count - 1)) named.Add(slides.Count - 1);
        if (problem is not null && named.Count == 0)
            return new RefineCopy(problem, slides);

        var wholeStory = Regex.IsMatch(lower, @"\b(all|every|each)\s+slides?\b|\b(whole|entire)\s+story\b|\bthe story\b");
        var targets = named.Count > 0 ? named
            : wholeStory ? Enumerable.Range(0, slides.Count).ToList()
            : scope == "slide" && slideIndex is { } si && si >= 0 && si < slides.Count ? [si]
            : Enumerable.Range(0, slides.Count).ToList();
        targets.Sort();

        // ---------------- structural changes first
        if (Regex.IsMatch(lower, @"\b(remove|delete|drop)\s+(the\s+)?(\w+\s+)?slide\b") && named.Count > 0
            && !Regex.IsMatch(lower, @"\b(remove|delete|drop)\b[^.]*\b(poll|quiz|slider|link|sticker|stickers|question box)\b"))
        {
            recognised = true;
            if (slides.Count - named.Count < 1) notes.Add("I can't remove every slide: a story needs at least one");
            else
            {
                foreach (var i in named.OrderByDescending(x => x)) slides.RemoveAt(i);
                notes.Add($"removed {Describe(named, slides.Count + named.Count)}");
                targets = [];
            }
        }
        else if (Regex.IsMatch(lower, @"\b(add|insert|create|append)\s+(a\s+|an\s+|one\s+)?(new\s+|another\s+|more\s+|extra\s+)?slide\b"))
        {
            recognised = true;
            if (slides.Count >= maxSlides) notes.Add($"I couldn't add a slide because your plan allows up to {maxSlides} slides in a story");
            else
            {
                var about = Regex.Match(instruction, @"\babout\s+(.{2,60}?)\s*[.!?]?\s*$", RegexOptions.IgnoreCase);
                var head = about.Success ? Upper(about.Groups[1].Value.Trim()) : "One more thing";
                var body = about.Success ? null : "Tell us what you'd like to see next.";
                var at = slides.Count >= 3 ? slides.Count - 1 : slides.Count;
                var theme = slides.Count > 0 ? slides[Math.Min(at, slides.Count - 1)].Theme : "sunset";
                slides.Insert(at, new SlideCopy(head, body, StoryThemes.Find(theme) is null ? StoryThemes.ForTone(b.Tone)[0] : theme, null, null, null));
                notes.Add($"added a new slide ({at + 1}){(about.Success ? " about \"" + head + "\"" : "")}");
                targets = [];
            }
        }

        // ---------------- stickers
        var add = Regex.Match(lower, @"\b(add|insert|put|include|use|give)\b[^.]*?\b(poll|quiz|question box|question|slider|link)\b");
        var remove = Regex.Match(lower, @"\b(remove|delete|drop|get rid of|take off|no more)\b[^.]*?\b(poll|quiz|question box|question|slider|link|stickers?)\b");
        if (remove.Success)
        {
            recognised = true;
            var kind = Kind(remove.Groups[2].Value);
            var removed = new List<int>();
            for (var i = 0; i < slides.Count; i++)
            {
                if (!(named.Count > 0 ? named.Contains(i) : targets.Contains(i) || wholeStory || scope == "story")) continue;
                if (slides[i].Sticker is { } st && (kind is null || st.Kind == kind))
                {
                    slides[i] = slides[i] with { Sticker = null };
                    removed.Add(i);
                }
            }
            notes.Add(removed.Count == 0 ? "found no matching sticker to remove" : $"removed the {(kind ?? "sticker")} from {Describe(removed, slides.Count)}");
        }
        else if (add.Success)
        {
            recognised = true;
            var kind = Kind(add.Groups[2].Value)!;
            var at = named.Count > 0 ? named[0]
                : scope == "slide" && slideIndex is { } s2 && s2 >= 0 && s2 < slides.Count ? s2
                : Pick(slides);
            if (kind == "link" && b.Link is null)
                notes.Add("I can't add a link sticker because no link was given in the brief (add one and ask again)");
            else
            {
                var replaced = slides[at].Sticker is not null;
                slides[at] = slides[at] with { Sticker = NewSticker(kind, b, f) };
                notes.Add($"{(replaced ? "replaced the sticker on" : "added a " + Label(kind) + " to")} slide {at + 1}" +
                          (kind == "quiz" ? " (it's an empty template: write the question and answers yourself, because I can't know the facts)" : ""));
            }
        }

        // ---------------- colours
        var theme2 = ThemeFrom(lower);
        if (theme2 is not null)
        {
            recognised = true;
            var changedThemes = new List<int>();
            foreach (var i in targets)
                if (!string.Equals(slides[i].Theme, theme2, StringComparison.OrdinalIgnoreCase)) { slides[i] = slides[i] with { Theme = theme2 }; changedThemes.Add(i); }
            notes.Add(changedThemes.Count == 0 ? $"those slides already use the {theme2} colours" : $"switched {Describe(changedThemes, slides.Count)} to the {theme2} colours");
        }

        // ---------------- words
        void Edit(string label, Func<SlideCopy, SlideCopy> change)
        {
            recognised = true;
            var changed = new List<int>();
            foreach (var i in targets)
            {
                var next = change(slides[i]);
                if (next != slides[i]) { slides[i] = next; changed.Add(i); }
            }
            notes.Add(changed.Count == 0 ? $"{Describe(targets, slides.Count)} {(targets.Count == 1 ? "is" : "are")} already {label}" : $"made {Describe(changed, slides.Count)} {label}");
        }

        if (targets.Count > 0)
        {
            if (Regex.IsMatch(lower, @"\b(shorter|shorten|trim|concise|tighten|less text|cut down)\b")) Edit("shorter", s => Shorter(s));
            if (Regex.IsMatch(lower, @"\b(longer|expand|elaborate|lengthen|more detail)\b")) Edit("longer", s => Longer(s));
            if (Regex.IsMatch(lower, @"\b(funnier|funny|humou?r|humorous|witty|jokes?|playful|more fun)\b")) Edit("more playful", s => Playful(s, b));
            if (Regex.IsMatch(lower, @"\b(urgent|urgency|hurry|rush|more pressing)\b")) Edit("more urgent", s => Urgent(s, b));
            if (Regex.IsMatch(lower, @"\b(professional|formal|serious|polished)\b")) Edit("more professional", s => Professional(s));
            if (Regex.IsMatch(lower, @"\b(friendlier|friendly|warmer|warm|chattier|more casual)\b")) Edit("friendlier", s => Friendly(s, b));
        }
        var emojiOff = Regex.IsMatch(lower, @"\b(no|without|remove|drop|fewer|lose)\s+(the\s+|any\s+|all\s+)?emojis?\b");
        var emojiOn = !emojiOff && Regex.IsMatch(lower, @"\b(add|more|use|include|with)\s+(some\s+)?emojis?\b");
        if (targets.Count > 0 && emojiOff) Edit("free of emojis", s => s with { Headline = Strip(s.Headline), Body = s.Body is null ? null : Strip(s.Body) });
        if (targets.Count > 0 && emojiOn) Edit("a bit livelier with emojis", s => AddEmoji(s, b.Tone));

        if (!recognised)
        {
            return new RefineCopy(problem ??
                $"I'm the built-in demo writer, not OpenAI, so I only understand simple instructions. Try {Examples}. I haven't changed anything.", slides);
        }

        var reply = "Done: " + string.Join(", ", notes) + ".";
        if (problem is not null) reply += " " + problem;
        return new RefineCopy(Capitalize(reply), slides);
    }

    // ---------------------------------------------------------------- stickers

    private static string? Kind(string word) => word switch
    {
        "poll" => "poll",
        "quiz" => "quiz",
        "question box" or "question" => "question",
        "slider" => "slider",
        "link" => "link",
        _ => null,
    };

    private static string Label(string kind) => kind switch { "question" => "question box", _ => kind + " sticker" };

    private static StickerCopy NewSticker(string kind, StoryBrief b, StoryFiller f) => kind switch
    {
        "poll" => new("poll", f.Fill("What do you think about {t}?"), b.Tone switch
            { "professional" => ["Interested", "Need more info"], "playful" => ["Yes please! 🙌", "Surprise me"], "urgent" => ["I'm in", "Remind me"], _ => ["Love it", "Tell me more"] }),
        "quiz" => new("quiz", "Write your question here", ["First answer (edit me)", "Second answer (edit me)"], 0),
        "question" => new("question", f.Fill("Ask us anything about {t}")),
        "slider" => new("slider", f.Fill("How excited are you about {t}?"), Emoji: StoryDemoWriter.SliderEmoji(b.Tone)),
        _ => new("link", Label: string.IsNullOrWhiteSpace(b.CallToAction) ? "Learn more" : Clip(b.CallToAction!.Trim(), 40)),
    };

    /// <summary>The slide that suits a new sticker: the first middle slide without one, else the first slide without one, else the first.</summary>
    private static int Pick(IReadOnlyList<SlideCopy> slides)
    {
        for (var i = 1; i < slides.Count - 1; i++) if (slides[i].Sticker is null) return i;
        for (var i = 0; i < slides.Count; i++) if (slides[i].Sticker is null) return i;
        return 0;
    }

    private static string? ThemeFrom(string lower)
    {
        foreach (var t in StoryThemes.All)
            if (Regex.IsMatch(lower, $@"\b{t.Name}\b")
                && (Regex.IsMatch(lower, @"\b(colou?rs?|theme|background)\b") || Regex.IsMatch(lower, $@"\b(use|switch to|change to|go with)\s+(the\s+)?{t.Name}\b")))
                return t.Name;
        if (!Regex.IsMatch(lower, @"\b(colou?rs?|theme|background|darker|lighter|brighter|make (it|them|the (slide|slides|story|background)))\b")) return null;
        if (Regex.IsMatch(lower, @"\b(blue|sea|sky)\b")) return "ocean";
        if (Regex.IsMatch(lower, @"\b(pink|purple|violet|magenta)\b")) return "berry";
        if (Regex.IsMatch(lower, @"\b(orange|warm|red)\b")) return "sunset";
        if (Regex.IsMatch(lower, @"\b(green|leaf|nature)\b")) return "forest";
        if (Regex.IsMatch(lower, @"\b(dark|darker|black|night)\b")) return "midnight";
        if (Regex.IsMatch(lower, @"\b(light|lighter|bright|brighter|pale|soft|yellow)\b")) return "cream";
        if (Regex.IsMatch(lower, @"\b(brown|chocolate)\b")) return "coffee";
        return null;
    }

    // ---------------------------------------------------------------- words

    private static SlideCopy Shorter(SlideCopy s)
    {
        var head = FirstWords(s.Headline, 6);
        var body = s.Body is null ? null : FirstSentence(s.Body, 70);
        return s with { Headline = head, Body = body };
    }

    private static SlideCopy Longer(SlideCopy s)
    {
        const string extra = "Tell us what you think. We read every reply.";
        if (s.Body is not null && s.Body.Contains(extra)) return s;
        var body = string.IsNullOrWhiteSpace(s.Body) ? extra : s.Body.TrimEnd() + (s.Body.TrimEnd().EndsWith('.') || s.Body.TrimEnd().EndsWith('!') || s.Body.TrimEnd().EndsWith('?') ? " " : ". ") + extra;
        return s.Sticker is not null || body.Length > 200 ? s : s with { Body = body };
    }

    private static SlideCopy Playful(SlideCopy s, StoryBrief b)
    {
        var head = s.Headline;
        if (b.IncludeEmojis && !HasEmoji(head)) head = head.TrimEnd() + " 😄";
        const string extra = "No pressure, just good vibes.";
        var body = s.Body;
        if (s.Sticker is null && (body is null || (body.Length < 100 && !body.Contains(extra))))
            body = string.IsNullOrWhiteSpace(body) ? extra : body.TrimEnd() + " " + extra;
        return s with { Headline = head, Body = body };
    }

    private static SlideCopy Urgent(SlideCopy s, StoryBrief b)
    {
        var head = s.Headline;
        if (!head.StartsWith("Don't", StringComparison.OrdinalIgnoreCase) && head.Length <= 45)
            head = "Don't wait: " + (head.Length > 1 && !char.IsUpper(head[1]) ? char.ToLowerInvariant(head[0]) + head[1..] : head);
        if (b.IncludeEmojis && !head.Contains('⏰')) head = "⏰ " + head;
        const string extra = "Make a plan today.";
        var body = s.Body;
        if (s.Sticker is null && (body is null || (body.Length < 100 && !body.Contains(extra))))
            body = string.IsNullOrWhiteSpace(body) ? extra : body.TrimEnd() + " " + extra;
        return s with { Headline = head, Body = body };
    }

    private static SlideCopy Professional(SlideCopy s)
    {
        string Fix(string t) => Strip(t).Replace("!", ".").Replace("Psst… ", "").Replace("Hey ", "").Replace(" (yes, you)", "").Replace("  ", " ").Trim();
        return s with { Headline = Fix(s.Headline), Body = s.Body is null ? null : Fix(s.Body) };
    }

    private static SlideCopy Friendly(SlideCopy s, StoryBrief b)
    {
        var head = s.Headline;
        if (b.IncludeEmojis && !HasEmoji(head)) head = head.TrimEnd() + " 😊";
        var body = s.Body;
        if (body is null && s.Sticker is null) body = "We'd love to see you there.";
        return s with { Headline = head, Body = body };
    }

    private static SlideCopy AddEmoji(SlideCopy s, string tone)
    {
        if (HasEmoji(s.Headline)) return s;
        var e = tone switch { "playful" => "🎉", "urgent" => "⏰", "professional" => "✨", _ => "😊" };
        return s with { Headline = s.Headline.TrimEnd() + " " + e };
    }

    // ---------------------------------------------------------------- small helpers

    private static string Strip(string s) => PostText.StripEmoji(s).Trim();

    private static bool HasEmoji(string s) => PostText.StripEmoji(s).Trim().Length != s.Trim().Length;

    private static string FirstWords(string s, int words)
    {
        var parts = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length <= words ? s : string.Join(' ', parts.Take(words)).TrimEnd(',', ';', ':', '-');
    }

    private static string FirstSentence(string s, int max)
    {
        var m = Regex.Match(s, @"^.*?[.!?](?=\s|$)", RegexOptions.Singleline);
        var first = m.Success ? m.Value.Trim() : s.Trim();
        if (first.Length <= max) return first;
        var cut = first[..max];
        var space = cut.LastIndexOf(' ');
        return (space > max / 2 ? cut[..space] : cut).TrimEnd(',', ';', ':', '-') + ".";
    }

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..max].TrimEnd();

    private static string Upper(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static string Capitalize(string s) => Upper(s);

    private static string Describe(IReadOnlyList<int> indexes, int total)
    {
        if (indexes.Count == total && total > 1) return "every slide";
        if (indexes.Count == 1) return $"slide {indexes[0] + 1}";
        var nums = indexes.OrderBy(i => i).Select(i => (i + 1).ToString()).ToList();
        return "slides " + string.Join(", ", nums.Take(nums.Count - 1)) + " and " + nums[^1];
    }
}
