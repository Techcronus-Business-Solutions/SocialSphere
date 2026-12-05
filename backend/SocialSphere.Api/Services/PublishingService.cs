using SocialSphere.Api.Models;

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
            reasons.Add("This post is labeled demo content, so it was not sent to a real account.");

        var live = status.PublishMode == PublishMode.Live && !req.IsDemoContent;

        // Live video posting needs a separate, resumable upload that isn't built yet. Say so instead of quietly
        // posting only the cover picture.
        if (live && req.HasVideo)
        {
            return await Record(Result(req, PublishMode.Live, false, false, null, null,
                "Live video posting isn't supported yet, so nothing was posted. Remove the video to post the picture and text, or use a simulated account.",
                ["Pictures and text can be published live. Videos are simulated only."]));
        }

        if (live && req.Platform == SocialPlatform.Instagram && string.IsNullOrWhiteSpace(req.ImageUrl))
        {
            return await Record(Result(req, status.PublishMode, false, false, null, null,
                req.LocalImage is not null
                    ? "Instagram can't fetch pictures stored in SocialSphere. A live Instagram post needs a public image URL (JPEG). Facebook posts can use stored pictures."
                    : "Instagram posts need an image. Add a public image URL (JPEG) to publish live.",
                ["Instagram's API can't publish text-only posts."]));
        }

        if (!live)
        {
            if (reasons.Count == 0) reasons.AddRange(status.Notices);
            if (req.Platform == SocialPlatform.Instagram && string.IsNullOrWhiteSpace(req.ImageUrl))
                reasons.Add("Note: a live Instagram post would also need a public image URL.");
            var fakeId = $"sim_{req.Platform.ToString().ToLowerInvariant()}_{Guid.NewGuid():N}"[..28];
            var label = status.Configured ? status.DisplayName : "Demo account";
            return await Record(Result(req, status.Configured ? PublishMode.Simulated : PublishMode.Demo, true, true, fakeId, null,
                $"Simulated publish to {label} on {req.Platform}. Nothing was posted.", reasons));
        }

        var token = store.UnprotectToken(account!);
        if (token is null)
            return await Record(Result(req, PublishMode.Live, false, false, null, null, "The stored access token can't be used. Re-enter it on the Accounts page.", []));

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
            return await Record(Result(req, PublishMode.Live, false, false, null, null, res.Error ?? "Publishing failed.", []));
        }

        var body = res.Body!.Value;
        var postId = body.TryGetProperty("post_id", out var pid) ? pid.GetString()
                   : body.TryGetProperty("id", out var id) ? id.GetString() : null;
        var hint = req.Platform == SocialPlatform.Facebook && postId is not null ? $"https://www.facebook.com/{postId}" : null;

        return await Record(Result(req, PublishMode.Live, true, false, postId, hint,
            $"Published to {status.DisplayName} on {req.Platform}.", []));
    }

    private static PublishResultDto Result(PublishRequest req, PublishMode mode, bool success, bool simulated,
        string? postId, string? permalink, string message, IReadOnlyList<string> reasons) =>
        new(Guid.NewGuid(), req.Platform, mode, success, simulated, postId, permalink, message, reasons,
            req.Text.Length > 140 ? req.Text[..140] + "…" : req.Text, req.IsDemoContent, DateTimeOffset.UtcNow);
}
