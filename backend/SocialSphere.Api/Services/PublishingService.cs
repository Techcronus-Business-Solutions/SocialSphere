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
    /// <summary>Whether a post to this platform would really be sent, going by the account, the plan and the live switch.</summary>
    public async Task<bool> IsLiveAsync(SocialPlatform platform, CancellationToken ct) =>
        (await statusService.GetStatusAsync(platform, ct)).PublishMode == PublishMode.Live;

    public async Task<PublishResultDto> PublishAsync(PublishRequest req, CancellationToken ct, SendHooks? hooks = null)
    {
        Task<PublishResultDto> Record(PublishResultDto r) => log.AddAsync(r, req.PostId, ct);

        var (status, account) = await statusService.GetWithAccountAsync(req.Platform, ct);
        var reasons = new List<string>();

        // Demo content nobody confirmed is never published live, whatever the account state.
        if (req.IsDemoContent && status.PublishMode == PublishMode.Live)
            reasons.Add(req.WhyDemo ?? "This post is sample content, so it wasn't sent to your real account.");

        var live = status.PublishMode == PublishMode.Live && !req.IsDemoContent;

        // A post built from a web address (no stored file) still works: Meta fetches the picture itself.
        IReadOnlyList<SendItem> items = req.Items.Count > 0 || string.IsNullOrWhiteSpace(req.ImageUrl)
            ? req.Items
            : [new SendItem(false, null, "image/jpeg", req.ImageUrl)];

        if (!live)
        {
            // Nobody is there to read "practice" when a scheduled post's time comes. If the connection stopped working since, say
            // that the post didn't go out: it is tried again and then handed back, instead of looking finished.
            if (req.Scheduled && !req.IsDemoContent && await statusService.BrokenConnectionAsync(req.Platform, ct) is { } broken)
                return await Record(Result(req, PublishMode.Live, false, false, null, null, broken, []));

            if (reasons.Count == 0) reasons.AddRange(status.Notices);
            if (req.Platform == SocialPlatform.Instagram && items.Count == 0)
                reasons.Add("Note: live Instagram posts need a picture or a video. Add one in the composer.");
            var fakeId = $"sim_{req.Platform.ToString().ToLowerInvariant()}_{Guid.NewGuid():N}"[..28];
            return await Record(Result(req, status.Configured ? PublishMode.Simulated : PublishMode.Demo, true, true, fakeId, null,
                $"Practice publish. Nothing was posted to {req.Platform}.", reasons));
        }

        if (PostFit.Problem(req.Platform, items) is { } problem)
            return await Record(Result(req, PublishMode.Live, false, false, null, null, problem.Message, problem.Hint is null ? [] : [problem.Hint]));

        if (req.Platform == SocialPlatform.Instagram && items.Any(i => !i.IsVideo && string.IsNullOrWhiteSpace(i.PublicUrl)))
        {
            logger.LogWarning("A live Instagram post couldn't be sent: Instagram downloads pictures from the internet and Meta__PublicBaseUrl isn't set. Set it to the public https address of this API (a tunnel, see the README) and restart.");
            return await Record(Result(req, PublishMode.Live, false, false, null, null,
                "Live Instagram posting isn't available right now, so this post wasn't sent. Facebook posts are not affected. Please try again later.",
                ["Instagram posts need a JPEG picture. Text-only posts aren't possible on Instagram."]));
        }

        var token = store.UnprotectToken(account!);
        if (token is null)
            return await Record(Result(req, PublishMode.Live, false, false, null, null, $"Your {req.Platform} connection needs to be set up again. Click Reconnect with {req.Platform} on the Social accounts page.", []));

        var sent = req.Platform == SocialPlatform.Instagram
            ? await graph.SendToInstagramAsync(account!.AccountId, token, req.Text, items, req.Collaborators, req.ReelOnly, hooks ?? SendHooks.None, ct)
            : await graph.SendToFacebookAsync(account!.AccountId, token, req.Text, req.Link, items, hooks ?? SendHooks.None, ct);

        return await Record(await FinishAsync(req, status.DisplayName, sent, token, hooks ?? SendHooks.None, ct));
    }

    /// <summary>Finishes a publish that was interrupted by a restart after Instagram had already prepared it.</summary>
    public async Task<PublishResultDto> FinishInterruptedAsync(PublishRequest req, string uploadId, CancellationToken ct, SendHooks hooks)
    {
        var (status, account) = await statusService.GetWithAccountAsync(req.Platform, ct);
        var token = account is null ? null : store.UnprotectToken(account);
        var sent = token is null
            ? SentPost.Failed($"Your {req.Platform} connection needs to be set up again.")
            : await graph.FinishInstagramAsync(account!.AccountId, token, uploadId, hooks, ct);
        return await log.AddAsync(await FinishAsync(req, status.DisplayName, sent, token ?? "", hooks, ct), req.PostId, ct);
    }

    /// <summary>The steps after a post is live (first comment, comments off) and the result to show. None of them can turn a live post into a failure.</summary>
    private async Task<PublishResultDto> FinishAsync(PublishRequest req, string? accountName, SentPost sent, string token, SendHooks hooks, CancellationToken ct)
    {
        if (!sent.Ok)
        {
            logger.LogWarning("Live publish to {Platform} failed: {Error}", req.Platform, sent.Error);
            return sent.Unsure
                ? Result(req, PublishMode.Live, false, false, null, null,
                    $"We lost the connection just as this was being posted, so it may already be on {req.Platform}. Look there before you publish it again.", [], unsure: true)
                : Result(req, PublishMode.Live, false, false, null, null, sent.Error ?? "Publishing failed. Please try again in a few minutes.", []);
        }

        var notes = new List<string>();
        if (sent.Note is not null) notes.Add(sent.Note);
        if (sent.Id is { } id)
        {
            if (!string.IsNullOrWhiteSpace(req.FirstComment))
            {
                hooks.Stage("finishing", null);
                var comment = await graph.AddCommentAsync(req.Platform, id, req.FirstComment.Trim(), token, ct);
                if (!comment.Ok) notes.Add($"The post is live, but the first comment wasn't added. {comment.Error}");
            }
            if (req.CommentsOff && req.Platform == SocialPlatform.Instagram)
            {
                hooks.Stage("finishing", null);
                var off = await graph.SetInstagramCommentsAsync(id, enabled: false, token, ct);
                if (!off.Ok) notes.Add($"The post is live, but comments are still on. {off.Error}");
            }
        }

        return Result(req, PublishMode.Live, true, false, sent.Id, sent.Permalink, $"Published to {accountName ?? req.Platform.ToString()} on {req.Platform}.", notes);
    }

    private static PublishResultDto Result(PublishRequest req, PublishMode mode, bool success, bool simulated,
        string? postId, string? permalink, string message, IReadOnlyList<string> reasons, bool unsure = false) =>
        new(Guid.NewGuid(), req.Platform, mode, success, simulated, postId, permalink, message, reasons,
            req.Text.Length > 140 ? req.Text[..140] + "…" : req.Text, req.IsDemoContent, DateTimeOffset.UtcNow, unsure);
}
