namespace SocialSphere.Api.Services.Media;

public enum ImageKind { Jpeg, Png, WebP }

public sealed record ImageInfo(ImageKind Kind, int Width, int Height)
{
    public string Extension => Kind switch { ImageKind.Jpeg => ".jpg", ImageKind.Png => ".png", _ => ".webp" };
    public string ContentType => Kind switch { ImageKind.Jpeg => "image/jpeg", ImageKind.Png => "image/png", _ => "image/webp" };
}

/// <summary>Either the image details, or a reason (in plain words) why the file was refused.</summary>
public sealed record InspectResult(ImageInfo? Info, string? Error, bool UnsupportedType = false)
{
    public bool Ok => Info is not null;
}

/// <summary>
/// Decides what an uploaded file really is by reading its first bytes, never by trusting the file name or the
/// Content-Type the browser sent. Only JPEG, PNG and still WebP are accepted. The image is not decoded: just its
/// header is read for the size, so a hostile file cannot make the server do heavy work.
/// </summary>
public static class ImageInspector
{
    public const int MaxDimension = 8_000;

    public static InspectResult Inspect(ReadOnlySpan<byte> d)
    {
        if (d.Length >= 8 && d[0] == 0x89 && d[1] == 0x50 && d[2] == 0x4E && d[3] == 0x47 && d[4] == 0x0D && d[5] == 0x0A && d[6] == 0x1A && d[7] == 0x0A)
            return Validate(ImageKind.Png, Png(d));
        if (d.Length >= 3 && d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF)
            return Validate(ImageKind.Jpeg, Jpeg(d));
        if (d.Length >= 12 && d[0] == (byte)'R' && d[1] == (byte)'I' && d[2] == (byte)'F' && d[3] == (byte)'F'
            && d[8] == (byte)'W' && d[9] == (byte)'E' && d[10] == (byte)'B' && d[11] == (byte)'P')
        {
            var (size, animated) = WebP(d);
            if (animated) return new InspectResult(null, "Animated images aren't supported. Upload a still JPEG, PNG or WebP.");
            return Validate(ImageKind.WebP, size);
        }
        return new InspectResult(null, "Only JPEG, PNG and WebP images can be uploaded. This file isn't one of those.", UnsupportedType: true);
    }

    private static InspectResult Validate(ImageKind kind, (int W, int H)? size)
    {
        if (size is not { } s || s.W <= 0 || s.H <= 0)
            return new InspectResult(null, "This image looks damaged or incomplete. Try exporting it again.");
        if (s.W > MaxDimension || s.H > MaxDimension)
            return new InspectResult(null, $"This image is {s.W:N0} × {s.H:N0} pixels. The largest allowed is {MaxDimension:N0} × {MaxDimension:N0}.");
        return new InspectResult(new ImageInfo(kind, s.W, s.H), null);
    }

    private static int Be32(ReadOnlySpan<byte> d, int i) => (d[i] << 24) | (d[i + 1] << 16) | (d[i + 2] << 8) | d[i + 3];
    private static int Be16(ReadOnlySpan<byte> d, int i) => (d[i] << 8) | d[i + 1];
    private static int Le16(ReadOnlySpan<byte> d, int i) => d[i] | (d[i + 1] << 8);
    private static int Le24(ReadOnlySpan<byte> d, int i) => d[i] | (d[i + 1] << 8) | (d[i + 2] << 16);

    /// <summary>PNG: the first chunk must be IHDR, which holds the width and height.</summary>
    private static (int, int)? Png(ReadOnlySpan<byte> d)
    {
        if (d.Length < 33) return null;
        if (Be32(d, 8) != 13 || d[12] != (byte)'I' || d[13] != (byte)'H' || d[14] != (byte)'D' || d[15] != (byte)'R') return null;
        var w = Be32(d, 16);
        var h = Be32(d, 20);
        return w > 0 && h > 0 ? (w, h) : null;
    }

    /// <summary>
    /// JPEG: walk the marker segments until the start-of-frame segment, which holds the size. Phones often store a photo
    /// sideways and add an "orientation" note; viewers (and Instagram) turn the picture by it, so the size returned is
    /// the size as it will be seen: width and height swap when the note says the picture is turned a quarter.
    /// </summary>
    private static (int, int)? Jpeg(ReadOnlySpan<byte> d)
    {
        var i = 2;
        var orientation = 1;
        while (i + 3 < d.Length)
        {
            if (d[i] != 0xFF) return null;
            while (i < d.Length && d[i] == 0xFF) i++;      // fill bytes
            if (i >= d.Length) return null;
            var marker = d[i++];

            if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD8)) continue;   // standalone markers
            if (marker == 0xD9 || marker == 0xDA) return null;                    // end of image / start of scan before any frame header

            if (i + 1 >= d.Length) return null;
            var len = Be16(d, i);
            if (len < 2) return null;

            if (marker == 0xE1 && orientation == 1 && len > 8 && i + len <= d.Length)
                orientation = ExifOrientation(d.Slice(i + 2, len - 2));

            var isFrame = marker is >= 0xC0 and <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC;
            if (isFrame)
            {
                if (i + 6 >= d.Length) return null;
                var h = Be16(d, i + 3);
                var w = Be16(d, i + 5);
                if (w <= 0 || h <= 0) return null;
                return orientation >= 5 ? (h, w) : (w, h);
            }
            i += len;
        }
        return null;
    }

    private static int Tiff16(ReadOnlySpan<byte> t, int o, bool little) => little ? t[o] | (t[o + 1] << 8) : (t[o] << 8) | t[o + 1];
    private static long Tiff32(ReadOnlySpan<byte> t, int o, bool little) =>
        little ? (long)t[o] | ((long)t[o + 1] << 8) | ((long)t[o + 2] << 16) | ((long)t[o + 3] << 24)
               : ((long)t[o] << 24) | ((long)t[o + 1] << 16) | ((long)t[o + 2] << 8) | t[o + 3];

    /// <summary>
    /// The EXIF orientation note (1 to 8) from the data of a JPEG's APP1 segment, or 1 ("as stored") when there is none
    /// or it can't be read. 5 to 8 mean the picture is turned a quarter. Every read is checked against the data's length.
    /// </summary>
    private static int ExifOrientation(ReadOnlySpan<byte> seg)
    {
        if (seg.Length < 14 || seg[0] != (byte)'E' || seg[1] != (byte)'x' || seg[2] != (byte)'i' || seg[3] != (byte)'f' || seg[4] != 0 || seg[5] != 0) return 1;
        var t = seg[6..];
        var little = t[0] == (byte)'I' && t[1] == (byte)'I';
        if (!little && !(t[0] == (byte)'M' && t[1] == (byte)'M')) return 1;
        if (t.Length < 8 || Tiff16(t, 2, little) != 0x002A) return 1;
        var ifd = Tiff32(t, 4, little);
        if (ifd < 8 || ifd + 2 > t.Length) return 1;
        var count = Tiff16(t, (int)ifd, little);
        for (var k = 0; k < count; k++)
        {
            var e = ifd + 2 + 12L * k;
            if (e + 12 > t.Length) return 1;
            if (Tiff16(t, (int)e, little) == 0x0112)
            {
                var v = Tiff16(t, (int)e + 8, little);
                return v is >= 1 and <= 8 ? v : 1;
            }
        }
        return 1;
    }

    /// <summary>WebP: lossy (VP8), lossless (VP8L) or extended (VP8X) header. Animated files are reported so they can be refused.</summary>
    private static ((int, int)?, bool) WebP(ReadOnlySpan<byte> d)
    {
        if (d.Length < 30) return (null, false);
        var fourCc = System.Text.Encoding.ASCII.GetString(d.Slice(12, 4));
        switch (fourCc)
        {
            case "VP8 ":
                if (d[23] != 0x9D || d[24] != 0x01 || d[25] != 0x2A) return (null, false);
                return ((Le16(d, 26) & 0x3FFF, Le16(d, 28) & 0x3FFF), false);
            case "VP8L":
                if (d[20] != 0x2F) return (null, false);
                var bits = (uint)(d[21] | (d[22] << 8) | (d[23] << 16) | (d[24] << 24));
                return ((((int)(bits & 0x3FFF)) + 1, ((int)((bits >> 14) & 0x3FFF)) + 1), false);
            case "VP8X":
                var animated = (d[20] & 0x02) != 0;
                return ((Le24(d, 24) + 1, Le24(d, 27) + 1), animated);
            default:
                return (null, false);
        }
    }
}
