using SocialSphere.Api.Models;

namespace SocialSphere.Api.Services;

/// <summary>
/// Whether a post's pictures and videos are something Facebook or Instagram accepts from an app, checked before anything is
/// sent. The composer fixes most of these by itself (it turns pictures into JPEGs of the right shape), so this is the
/// safety net that explains the rest in plain words.
/// </summary>
public static class PostFit
{
    public const long MaxPictureBytes = 8 * 1024 * 1024;
    public const double MinRatio = 0.8;     // 4:5
    public const double MaxRatio = 1.91;    // 1.91:1

    /// <summary>What is wrong, and a second line with the general rule.</summary>
    public sealed record Issue(string Message, string? Hint = null);

    public static Issue? Problem(SocialPlatform platform, IReadOnlyList<SendItem> items) =>
        platform == SocialPlatform.Instagram ? Instagram(items) : Facebook(items);

    private static Issue? Instagram(IReadOnlyList<SendItem> items)
    {
        if (items.Count == 0)
            return new Issue("Instagram posts need a picture or a video. Add one in the composer.", "Text-only posts aren't possible on Instagram.");
        if (items.Count > PostGallery.Max)
            return new Issue($"Instagram takes up to {PostGallery.Max} pictures and videos in one post. This one has {items.Count}.");

        for (var i = 0; i < items.Count; i++)
        {
            var which = items.Count == 1 ? "" : $" (number {i + 1})";
            var it = items[i];
            if (it.IsVideo)
            {
                if (it.Seconds is < 3) return new Issue($"This video{which} is too short. Instagram needs at least 3 seconds.");
                if (items.Count > 1 && it.Seconds is > 60) return new Issue($"This video{which} is longer than 60 seconds, which is the most Instagram allows next to pictures. Post it on its own as a Reel, or make it shorter.");
                if (it.Seconds is > 900) return new Issue($"This video{which} is longer than 15 minutes, the most Instagram takes from an app.");
                if (it.Width > 1920) return new Issue($"This video{which} is {it.Width} pixels wide. Instagram takes up to 1920 from an app. Export it in 1080p and upload it again.");
                if (Codec(it) is { } codec) return new Issue($"This video{which} is saved in a format Instagram doesn't accept ({codec}). Export it as an MP4 (H.264) and upload it again.");
                continue;
            }

            if (it.Path is null) continue;      // a picture given by its web address: Instagram checks it
            if (it.ContentType != "image/jpeg")
                return new Issue($"Instagram only accepts JPEG pictures, and this one{which} is {(it.ContentType == "image/png" ? "a PNG" : "a WebP")}. Open the post and choose “Fix for Instagram”.",
                    "The composer can turn it into a JPEG for you.");
            if (Size(it) > MaxPictureBytes)
                return new Issue($"Instagram only accepts pictures up to 8 MB. This one{which} is bigger. Open the post and choose “Fix for Instagram”.");
            if (it.Height > 0)
            {
                var ratio = (double)it.Width / it.Height;
                if (ratio < MinRatio - 0.001 || ratio > MaxRatio + 0.001)
                    return new Issue($"Instagram pictures must be between 4:5 (tall) and 1.91:1 (wide). This one{which} is {it.Width} × {it.Height}. Open the post and choose “Fix for Instagram”.",
                        "The composer can crop it, or fit all of it on a background.");
            }
        }
        return null;
    }

    private static Issue? Facebook(IReadOnlyList<SendItem> items)
    {
        if (items.Count > PostGallery.Max)
            return new Issue($"A Facebook post from here can have up to {PostGallery.Max} pictures. This one has {items.Count}.");
        if (items.Count > 1 && items.Any(i => i.IsVideo))
            return new Issue("Facebook doesn't let any app put pictures and a video in one post. Keep the video or keep the pictures, then publish.", "Instagram does allow both together.");
        if (items.Count == 1 && items[0].IsVideo && Codec(items[0]) is { } codec)
            return new Issue($"This video is saved in a format Facebook may not play ({codec}). Export it as an MP4 (H.264) and upload it again.");
        return null;
    }

    /// <summary>The video's codec when it is one neither platform takes, otherwise null.</summary>
    private static string? Codec(SendItem v) =>
        v.Codec is null or "avc1" or "avc3" or "hvc1" or "hev1" ? null : v.Codec.Trim();

    private static long Size(SendItem i)
    {
        try { return new FileInfo(i.Path!).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }
}
