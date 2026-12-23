using SocialSphere.Api.Models;
using SocialSphere.Api.Services.Media;

namespace SocialSphere.Api.Services;

/// <summary>
/// Publishes live only when the account is verified, has the needed permissions and live
/// publishing is switched on. Everything else becomes a clearly labeled simulated publish.
/// </summary>
public sealed class PublishingService(
    AccountStatusService statusService,
    AccountStore store,
    MetaGraphClient graph,
    PublishLog log,
    ILogger<PublishingService> logger)
{
    public async Task<PublishResultDto> PublishAsync(PublishRequest req, CancellationToken ct)
    {
        Task<PublishResultDto> Record(PublishResultDto r) => log.AddAsync(r, req.PostId, ct);

        var (status, account) = await statusService.GetWithAccountAsync(req.Platform, ct);
        var reasons = new List<string>();

        // Demo content is never published live, whatever the account state.
        if (req.IsDemoContent && status.PublishMode == PublishMode.Live)
            reasons.Add("This post is sample content, so it wasn't sent to your real account.");

        var live = status.PublishMode == PublishMode.Live && !req.IsDemoContent;

        // Live video posting needs a separate, resumable upload that isn't built yet. Say so instead of quietly
        // posting only the cover picture.
        if (live && req.HasVideo)
        {
            return await Record(Result(req, PublishMode.Live, false, false, null, null,
                "Videos can't be posted live yet, so nothing was posted. Remove the video to post the picture and text.",
                ["Pictures and text can be posted live. Videos can't yet."]));
        }

        if (live && req.Platform == SocialPlatform.Instagram && InstagramPictureProblem(req) is { } problem)
        {
            return await Record(Result(req, status.PublishMode, false, false, null, null, problem,
                ["Instagram posts need a JPEG picture. Text-only posts aren't possible on Instagram."]));
        }

        if (!live)
        {
            if (reasons.Count == 0) reasons.AddRange(status.Notices);
            if (req.Platform == SocialPlatform.Instagram && string.IsNullOrWhiteSpace(req.ImageUrl))
                reasons.Add("Note: live Instagram posts need a JPEG picture. Add one in the composer.");
            var fakeId = $"sim_{req.Platform.ToString().ToLowerInvariant()}_{Guid.NewGuid():N}"[..28];
            return await Record(Result(req, status.Configured ? PublishMode.Simulated : PublishMode.Demo, true, true, fakeId, null,
                $"Practice publish. Nothing was posted to {req.Platform}.", reasons));
        }

        var token = store.UnprotectToken(account!);
        if (token is null)
            return await Record(Result(req, PublishMode.Live, false, false, null, null, $"Your {req.Platform} connection needs to be set up again. Click Reconnect with {req.Platform} on the Social accounts page.", []));

        MetaGraphClient.GraphResult res;
        if (req.Platform == SocialPlatform.Instagram)
            res = await graph.PublishInstagramAsync(account!.AccountId, token, req.Text, req.ImageUrl!, ct);
        else if (req.LocalImage is { } local && string.IsNullOrWhiteSpace(req.ImageUrl))
            res = await graph.PublishFacebookPhotoFileAsync(account!.AccountId, token, req.Text, req.Link, local.Path, local.ContentType, ct);
        else
            res = await graph.PublishFacebookAsync(account!.AccountId, token, req.Text, req.Link, req.ImageUrl, ct);

        if (!res.Ok)
        {
            logger.LogWarning("Live publish to {Platform} failed: {Error}", req.Platform, res.Error);
            return await Record(Result(req, PublishMode.Live, false, false, null, null, res.Error ?? "Publishing failed. Please try again in a few minutes.", []));
        }

        var body = res.Body!.Value;
        var postId = body.TryGetProperty("post_id", out var pid) ? pid.GetString()
                   : body.TryGetProperty("id", out var id) ? id.GetString() : null;
        var hint = req.Platform == SocialPlatform.Facebook && postId is not null ? $"https://www.facebook.com/{postId}"
                 : req.Platform == SocialPlatform.Instagram && postId is not null ? await graph.GetInstagramPermalinkAsync(postId, token, ct)
                 : null;

        return await Record(Result(req, PublishMode.Live, true, false, postId, hint,
            $"Published to {status.DisplayName} on {req.Platform}.", []));
    }

    /// <summary>
    /// What stops a live Instagram post before anything is sent, in plain words, or null when it can go. Instagram feed
    /// posts need one JPEG picture, between 4:5 (tall) and 1.91:1 (wide), under 8 MB, that Instagram can download.
    /// </summary>
    private string? InstagramPictureProblem(PublishRequest req)
    {
        if (req.LocalImage is { } local)
        {
            if (local.ContentType != "image/jpeg")
                return $"Instagram only accepts JPEG pictures, and this one is {(local.ContentType == "image/png" ? "a PNG" : "a WebP")}. Upload it again as a .jpg (JPEG) file.";

            try
            {
                if (new FileInfo(local.Path).Length > InstagramMaxPictureBytes)
                    return "Instagram only accepts pictures up to 8 MB. Upload a smaller JPEG.";
                if (ImageInspector.Inspect(File.ReadAllBytes(local.Path)).Info is { } info)
                {
                    var ratio = (double)info.Width / info.Height;
                    if (ratio < InstagramMinRatio || ratio > InstagramMaxRatio)
                        return $"Instagram feed pictures must be between 4:5 (tall) and 1.91:1 (wide). This one is {info.Width} × {info.Height}. Crop it and upload it again.";
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return "We couldn't read the picture. Please upload it again in the composer.";
            }
        }

        if (!string.IsNullOrWhiteSpace(req.ImageUrl)) return null;
        if (req.LocalImage is null) return "Instagram posts need a picture. Add one in the composer.";
        logger.LogWarning("A live Instagram post couldn't be sent: Instagram downloads pictures from the internet and Meta__PublicBaseUrl isn't set. Set it to the public https address of this API (a tunnel, see the README) and restart.");
        return "Live Instagram posting isn't available right now, so this post wasn't sent. Facebook posts are not affected. Please try again later.";
    }

    private const long InstagramMaxPictureBytes = 8 * 1024 * 1024;
    private const double InstagramMinRatio = 0.8;     // 4:5
    private const double InstagramMaxRatio = 1.91;    // 1.91:1

    private static PublishResultDto Result(PublishRequest req, PublishMode mode, bool success, bool simulated,
        string? postId, string? permalink, string message, IReadOnlyList<string> reasons) =>
        new(Guid.NewGuid(), req.Platform, mode, success, simulated, postId, permalink, message, reasons,
            req.Text.Length > 140 ? req.Text[..140] + "…" : req.Text, req.IsDemoContent, DateTimeOffset.UtcNow);
}
