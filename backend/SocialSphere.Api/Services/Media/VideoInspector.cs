using System.Text;

namespace SocialSphere.Api.Services.Media;

/// <summary>What the server learned about an uploaded MP4 or MOV by reading its headers.</summary>
public sealed record VideoInfo(bool IsQuickTime, int Width, int Height, double? DurationSeconds, string? Codec, bool FastStart, bool Fragmented)
{
    public string Extension => IsQuickTime ? ".mov" : ".mp4";
    public string ContentType => IsQuickTime ? "video/quicktime" : "video/mp4";
}

/// <summary>
/// Either the video details (plus advice for the person), or a reason in plain words why the file was refused.
/// Warnings never block an upload: the person may know better, and Instagram has the final say when publishing.
/// </summary>
public sealed record VideoInspectResult(VideoInfo? Info, string? Error, bool UnsupportedType = false, IReadOnlyList<string>? Warnings = null)
{
    public bool Ok => Info is not null;
}

/// <summary>
/// Decides whether an uploaded file really is an MP4 or MOV by reading its structure, never by trusting the file
/// name or the type the browser sent. Only the "boxes" (the file's table of contents) are read: the video itself is
/// never decoded and nothing external is run, so a hostile file cannot make the server do heavy work. The one
/// box that is read in full, "moov", is capped.
///
/// What it reports: the container (MP4 or QuickTime), the picture size (turned the right way round for phone
/// videos that store a rotation), the length in seconds, the video codec, whether the "moov" box comes before the
/// picture data (the "fast start" layout Instagram needs to publish), and whether the file is fragmented.
/// </summary>
public static class VideoInspector
{
    public const int MaxDimension = 8_000;
    public const double StoryMinSeconds = 3;
    public const double StoryMaxSeconds = 60;

    private const int MaxMoovBytes = 32 * 1024 * 1024;
    private const int MaxTopLevelBoxes = 5_000;

    private static readonly HashSet<string> NotVideoBrands = new(StringComparer.Ordinal)
        { "heic", "heix", "hevc", "hevx", "mif1", "msf1", "avif", "avis", "M4A ", "M4B ", "M4P ", "crx " };

    private static readonly HashSet<string> AcceptedCodecs = new(StringComparer.Ordinal) { "avc1", "avc3", "hvc1", "hev1" };

    public static VideoInspectResult Inspect(Stream s)
    {
        var length = s.Length;
        var head = new byte[16];
        s.Position = 0;
        if (ReadFully(s, head) < 12) return NotSupported("This file is too small to be a video.");

        if (!Is(head, 4, "ftyp"))
        {
            if (head[0] == 0x1A && head[1] == 0x45 && head[2] == 0xDF && head[3] == 0xA3)
                return NotSupported("This looks like a WebM or MKV video. Only MP4 and MOV videos can be uploaded, because that is what Instagram accepts. Export it as MP4 (H.264) and try again.");
            if (Is(head, 0, "RIFF"))
                return NotSupported("This looks like an AVI video. Only MP4 and MOV videos can be uploaded. Export it as MP4 (H.264) and try again.");
            return NotSupported("Only MP4 and MOV videos can be uploaded. This file isn't one of those.");
        }

        var brand = Encoding.ASCII.GetString(head, 8, 4);
        if (NotVideoBrands.Contains(brand))
            return NotSupported("This file is an image or an audio file in an MP4-style wrapper, not a video. Only MP4 and MOV videos can be uploaded.");
        var quickTime = brand == "qt  ";

        // Walk the top-level boxes: remember where "moov" (the movie header) and "mdat" (the picture data) are.
        long pos = 0, moovPayload = -1, moovEnd = -1, mdatAt = -1;
        var fragmented = false;
        var box = new byte[16];
        for (var guard = 0; pos + 8 <= length && guard < MaxTopLevelBoxes; guard++)
        {
            s.Position = pos;
            var n = ReadFully(s, box);
            if (n < 8) break;

            long size = Be32U(box, 0);
            long header = 8;
            if (size == 1)
            {
                if (n < 16) break;
                size = Be64(box, 8);
                header = 16;
            }
            else if (size == 0) size = length - pos;      // "to the end of the file"

            if (size < header || pos + size > length)
                return Damaged();

            if (Is(box, 4, "moov") && moovPayload < 0) { moovPayload = pos + header; moovEnd = pos + size; }
            else if (Is(box, 4, "mdat") && mdatAt < 0) mdatAt = pos;
            else if (Is(box, 4, "moof")) fragmented = true;

            pos += size;
        }

        if (moovPayload < 0) return Damaged();
        var moovLength = moovEnd - moovPayload;
        if (moovLength > MaxMoovBytes) return Damaged();

        var moov = new byte[moovLength];
        s.Position = moovPayload;
        if (ReadFully(s, moov) != moovLength) return Damaged();

        var parsed = ParseMovie(moov);
        if (parsed is null) return Damaged();
        var (width, height, seconds, codec, hasMvex) = parsed.Value;
        fragmented |= hasMvex;

        if (width <= 0 || height <= 0)
            return new VideoInspectResult(null, "This file has no video picture, only sound. Upload a video.");
        if (width > MaxDimension || height > MaxDimension)
            return new VideoInspectResult(null, $"This video is {width:N0} × {height:N0} pixels. The largest allowed is {MaxDimension:N0} × {MaxDimension:N0}.");

        var fastStart = mdatAt < 0 || moovPayload < mdatAt;
        var info = new VideoInfo(quickTime, width, height, seconds, codec, fastStart, fragmented);
        return new VideoInspectResult(info, null, Warnings: Advice(info));
    }

    /// <summary>Things Instagram is known to care about. Advice only.</summary>
    public static IReadOnlyList<string> Advice(VideoInfo v)
    {
        var tips = new List<string>();
        if (v.DurationSeconds is { } d)
        {
            if (d < StoryMinSeconds)
                tips.Add($"This video is {d:0.#} seconds. Instagram Stories need at least {StoryMinSeconds:0} seconds.");
            else if (d > StoryMaxSeconds)
                tips.Add($"This video is {d:0.#} seconds. Instagram Stories allow up to {StoryMaxSeconds:0} seconds.");
        }

        var ratio = (double)v.Width / v.Height;
        if (Math.Abs(ratio - 9.0 / 16) / (9.0 / 16) > 0.05)
            tips.Add($"This video is {v.Width} × {v.Height}. Stories and Reels are 9:16 (for example 1080 × 1920), so Instagram would crop it or add bars.");

        if (v.Codec is { } codec && !AcceptedCodecs.Contains(codec))
            tips.Add($"This video uses the \"{codec.Trim()}\" codec. Instagram needs H.264 or HEVC video, and most browsers only preview H.264.");

        if (v.Fragmented)
            tips.Add("This is a fragmented MP4. Instagram may refuse it. Export a standard MP4 instead.");
        else if (!v.FastStart)
            tips.Add("The file isn't \"web optimized\" (its index comes after the picture data). Instagram needs the index at the front to publish, so export it with \"fast start\" or \"web optimized\" turned on.");
        return tips;
    }

    // ---------------------------------------------------------------- the movie header

    private static (int Width, int Height, double? Seconds, string? Codec, bool HasMvex)? ParseMovie(byte[] d)
    {
        double? seconds = null;
        if (Boxes(d, 0, d.Length, "mvhd").FirstOrDefault() is { End: > 0 } mvhd)
        {
            var p = mvhd.Start;
            var v = d[p];
            if (v == 1 && mvhd.End - p >= 32)
            {
                var scale = Be32U(d, p + 20);
                var dur = Be64(d, p + 24);
                if (scale > 0 && dur > 0 && dur != -1) seconds = (double)dur / scale;
            }
            else if (v == 0 && mvhd.End - p >= 20)
            {
                var scale = Be32U(d, p + 12);
                var dur = Be32U(d, p + 16);
                if (scale > 0 && dur > 0 && dur != 0xFFFFFFFFL) seconds = (double)dur / scale;
            }
        }
        var hasMvex = Boxes(d, 0, d.Length, "mvex").Count > 0;

        // The first track that has a picture size is the video track (sound tracks have a size of zero).
        foreach (var trak in Boxes(d, 0, d.Length, "trak"))
        {
            if (Boxes(d, trak.Start, trak.End, "tkhd").FirstOrDefault() is not { End: > 0 } tkhd) continue;
            if (ReadTrackSize(d, tkhd) is not { } size || size.W <= 0 || size.H <= 0) continue;
            return (size.W, size.H, seconds, ReadCodec(d, trak), hasMvex);
        }
        return (0, 0, seconds, null, hasMvex);
    }

    private static (int W, int H)? ReadTrackSize(byte[] d, (int Start, int End) tkhd)
    {
        var p = tkhd.Start;
        if (p >= tkhd.End) return null;
        var v = d[p];
        var m = v == 1 ? p + 52 : p + 40;           // start of the 3x3 matrix
        var wAt = v == 1 ? p + 88 : p + 76;
        if (wAt + 8 > tkhd.End) return null;

        var w = (int)(Be32U(d, wAt) >> 16);
        var h = (int)(Be32U(d, wAt + 4) >> 16);
        // Phones record "turned sideways" as a rotation matrix. Swap so the size is the one people see.
        var a = Be32(d, m); var b = Be32(d, m + 4); var c = Be32(d, m + 12); var dd = Be32(d, m + 16);
        if (a == 0 && dd == 0 && b != 0 && c != 0) (w, h) = (h, w);
        return (w, h);
    }

    /// <summary>The four-letter name of the first video sample description, such as avc1 (H.264) or hvc1 (HEVC).</summary>
    private static string? ReadCodec(byte[] d, (int Start, int End) trak)
    {
        var range = trak;
        foreach (var name in new[] { "mdia", "minf", "stbl", "stsd" })
        {
            if (Boxes(d, range.Start, range.End, name).FirstOrDefault() is not { End: > 0 } next) return null;
            range = next;
        }
        // stsd: 4 bytes version/flags, 4 bytes entry count, then the first entry (4 bytes size, 4 bytes type).
        var at = range.Start + 8;
        if (at + 8 > range.End) return null;
        var code = Encoding.ASCII.GetString(d, at + 4, 4);
        return code.All(ch => ch is >= ' ' and <= '~') ? code : null;
    }

    /// <summary>The boxes of one type directly inside the range [start, end). Each result is the box's content, without its header.</summary>
    private static List<(int Start, int End)> Boxes(byte[] d, int start, int end, string type)
    {
        var found = new List<(int, int)>();
        var i = start;
        while (i + 8 <= end)
        {
            long size = Be32U(d, i);
            var header = 8;
            if (size == 1)
            {
                if (i + 16 > end) break;
                size = Be64(d, i + 8);
                header = 16;
            }
            else if (size == 0) size = end - i;
            if (size < header || i + size > end) break;

            if (Is(d, i + 4, type)) found.Add((i + header, (int)(i + size)));
            i += (int)size;
        }
        return found;
    }

    // ---------------------------------------------------------------- helpers

    private static VideoInspectResult NotSupported(string why) => new(null, why, UnsupportedType: true);

    private static VideoInspectResult Damaged() =>
        new(null, "This video looks damaged or incomplete. Try exporting it again as an MP4.");

    private static int ReadFully(Stream s, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = s.Read(buffer, total, buffer.Length - total);
            if (n <= 0) break;
            total += n;
        }
        return total;
    }

    private static bool Is(byte[] d, int at, string four) =>
        at + 4 <= d.Length && d[at] == four[0] && d[at + 1] == four[1] && d[at + 2] == four[2] && d[at + 3] == four[3];

    private static long Be32U(byte[] d, int i) => ((long)d[i] << 24) | ((long)d[i + 1] << 16) | ((long)d[i + 2] << 8) | d[i + 3];
    private static int Be32(byte[] d, int i) => (int)Be32U(d, i);
    private static long Be64(byte[] d, int i) => (Be32U(d, i) << 32) | Be32U(d, i + 4);
}
