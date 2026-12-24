using Microsoft.EntityFrameworkCore;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Models;
using SocialSphere.Api.Persistence;
using SocialSphere.Api.Services.Studio;

namespace SocialSphere.Api.Services;

/// <summary>How a change to a live post went. <paramref name="Error"/> is a sentence for the person.</summary>
public sealed record LiveChange(bool Ok, string? Error = null, Post? Post = null, int Status = 400);

/// <summary>
/// What can be done with a post once it is on Facebook or Instagram: change its text (Facebook), delete it, or turn its
/// comments on and off (Instagram). Instagram doesn't let any app change a caption, so the nearest thing there is to delete
/// the post and publish it again. Every change goes through the same gate as publishing, and is written to the publish log.
/// </summary>
public sealed class LivePostService(
    AppDbContext db,
    CurrentUser current,
    AccountStatusService accounts,
    AccountStore store,
    MetaGraphClient graph,
    PublishLog log,
    TimeProvider time)
{
    /// <summary>What the page may offer for this post. Null when it was never really posted.</summary>
    public static LivePostDto? Describe(Post p)
    {
        if (p.Status != PostStatus.Published || p.ExternalId is null) return null;
        var there = p.RemovedLiveAtUtc is null;
        return new LivePostDto(there ? p.Permalink : null,
            CanEdit: there && p.Platform == SocialPlatform.Facebook,
            CanDelete: there,
            CanSwitchComments: there && p.Platform == SocialPlatform.Instagram,
            p.CommentsOff, Utc(p.EditedLiveAtUtc), Utc(p.RemovedLiveAtUtc));
    }

    public async Task<LiveChange> EditAsync(Guid id, LivePostEditRequest req, CancellationToken ct)
    {
        var (post, account, token, problem) = await OpenAsync(id, ct);
        if (problem is not null) return problem;
        if (post!.Platform == SocialPlatform.Instagram)
            return new LiveChange(false, "Instagram doesn't let any app change a caption after posting. Change it in the Instagram app, or delete the post and publish it again.");

        var tags = PostText.NormalizeHashtags(req.Hashtags, 30);
        var text = PostText.Compose(req.Hook, req.Caption, req.CallToAction, tags);
        if (text.Length == 0) return new LiveChange(false, "The post can't be empty.");
        if (PlatformRules.ValidateText(post.Platform, text) is [var first, ..]) return new LiveChange(false, first);
        if (text == PostText.Compose(post.Hook, post.Caption, post.CallToAction, post.Hashtags)) return new LiveChange(true, Post: post);

        var res = await graph.EditFacebookPostAsync(post.ExternalId!, post.VideoPath is not null, text, token!, ct);
        await RecordAsync(post, res.Ok, res.Ok ? $"The text was changed on {account!.DisplayName}." : $"The text couldn't be changed on Facebook. {res.Error}", text, ct);
        if (!res.Ok) return new LiveChange(false, res.Error, Status: 502);

        var words = SampleText.Words(post);
        post.Hook = Blank(req.Hook);
        post.Caption = req.Caption.Trim();
        post.CallToAction = Blank(req.CallToAction);
        post.Hashtags = tags;
        SampleText.NoteRewrite(post, words, null);
        post.EditedLiveAtUtc = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return new LiveChange(true, Post: post);
    }

    /// <summary>
    /// Deletes the post from Facebook or Instagram. The post stays here as a record, or with <paramref name="reopen"/> it
    /// becomes a draft again, ready to be changed and published once more.
    /// </summary>
    public async Task<LiveChange> DeleteAsync(Guid id, bool reopen, CancellationToken ct)
    {
        var (post, account, token, problem) = await OpenAsync(id, ct);
        if (problem is not null) return problem;

        // Instagram only accepts a deletion from the person who manages the account, not from the Page.
        if (post!.Platform == SocialPlatform.Instagram)
        {
            token = store.UnprotectUserToken((await store.GetAsync(post.Platform, ct))!);
            if (token is null) return new LiveChange(false, "Reconnect Instagram on the Social accounts page first, then delete the post.", Status: 409);
        }

        var res = await graph.DeletePostAsync(post.Platform, post.ExternalId!, token!, ct);
        // Already gone counts as done: the person wanted it off the account, and it is.
        var gone = res.Ok || (res.Code == 100 && !res.Unreachable);
        await RecordAsync(post, gone, gone ? $"Deleted from {account!.DisplayName} on {post.Platform}." : $"The post couldn't be deleted from {post.Platform}. {res.Error}", null, ct);
        if (!gone) return new LiveChange(false, res.Error, Status: 502);

        if (reopen)
        {
            post.Status = PostStatus.Draft;
            post.ExternalId = null;
            post.Permalink = null;
            post.PublishedAtUtc = null;
            post.ScheduledAtUtc = null;
            post.ScheduledTimeZone = null;
            post.EditedLiveAtUtc = null;
        }
        else post.RemovedLiveAtUtc = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return new LiveChange(true, Post: post);
    }

    public async Task<LiveChange> SwitchCommentsAsync(Guid id, bool on, CancellationToken ct)
    {
        var (post, account, token, problem) = await OpenAsync(id, ct);
        if (problem is not null) return problem;
        if (post!.Platform != SocialPlatform.Instagram)
            return new LiveChange(false, "Facebook doesn't let apps turn comments off for one post. You can do it on Facebook, or hide single comments in the Inbox.");

        var res = await graph.SetInstagramCommentsAsync(post.ExternalId!, on, token!, ct);
        await RecordAsync(post, res.Ok, res.Ok ? $"Comments were turned {(on ? "on" : "off")} on {account!.DisplayName}." : $"Comments couldn't be turned {(on ? "on" : "off")}. {res.Error}", null, ct);
        if (!res.Ok) return new LiveChange(false, res.Error, Status: 502);
        post.CommentsOff = !on;
        await db.SaveChangesAsync(ct);
        return new LiveChange(true, Post: post);
    }

    /// <summary>Finds the post and the account it is on, and makes sure a change may really be sent.</summary>
    private async Task<(Post? Post, AccountStatusDto? Account, string? Token, LiveChange? Problem)> OpenAsync(Guid id, CancellationToken ct)
    {
        var uid = current.Id;
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == uid, ct);
        if (post is null) return (null, null, null, new LiveChange(false, "That post doesn't exist.", Status: 404));
        if (post.Status != PostStatus.Published || post.ExternalId is null)
            return (null, null, null, new LiveChange(false, "This post isn't on a real account, so there is nothing to change there.", Status: 409));
        if (post.RemovedLiveAtUtc is not null)
            return (null, null, null, new LiveChange(false, $"This post was already deleted from {post.Platform}.", Status: 409));

        var (status, account) = await accounts.GetWithAccountAsync(post.Platform, ct);
        var token = account is null ? null : store.UnprotectToken(account);
        if (status.PublishMode != PublishMode.Live || token is null)
            return (null, null, null, new LiveChange(false, $"Your {post.Platform} account isn't live right now, so the post can't be changed from here. Check it on the Social accounts page.", Status: 409));
        return (post, status, token, null);
    }

    private Task RecordAsync(Post post, bool ok, string message, string? text, CancellationToken ct)
    {
        var shown = text ?? PostText.Compose(post.Hook, post.Caption, post.CallToAction, post.Hashtags);
        return log.AddAsync(new PublishResultDto(Guid.NewGuid(), post.Platform, PublishMode.Live, ok, false, post.ExternalId, post.Permalink, message, [],
            shown.Length > 140 ? shown[..140] + "…" : shown, false, time.GetUtcNow()), post.Id, ct);
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static DateTimeOffset? Utc(DateTime? value) => value is { } v ? new DateTimeOffset(DateTime.SpecifyKind(v, DateTimeKind.Utc)) : null;
}
