using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Models;
using SocialSphere.Api.Options;
using SocialSphere.Api.Persistence;

namespace SocialSphere.Api.Services;

/// <summary>
/// The Inbox: comments and messages from both channels in one list. They are read from Facebook and Instagram every time and
/// never stored here; the only thing kept is which ones the person marked as done. Reading needs the feature to be turned on
/// for the account; answering, hiding and deleting also need the account to be live, like publishing.
/// </summary>
public sealed partial class InboxService(
    AppDbContext db,
    CurrentUser current,
    AccountStatusService accounts,
    AccountStore store,
    MetaGraphClient graph,
    IOptions<MetaOptions> options,
    TimeProvider time)
{
    /// <summary>What Meta's IDs look like. Anything else from the browser is refused before it gets near an address.</summary>
    public const string IdPattern = @"^[A-Za-z0-9_\-:.=]{3,190}$";

    [GeneratedRegex(IdPattern)]
    private static partial Regex IdRegex();

    private static readonly TimeSpan AnswerWindow = TimeSpan.FromHours(24);
    private static readonly SocialPlatform[] Both = [SocialPlatform.Facebook, SocialPlatform.Instagram];

    private sealed record Channel(SocialPlatform Platform, string AccountId, string Token, bool Live);

    // ================================================================== comments

    public async Task<InboxCommentsDto> CommentsAsync(CancellationToken ct)
    {
        var (channels, open) = await OpenAsync(MetaFeatures.Comments, ct);

        // Both channels are asked at the same time; neither waits for the other, and one failing doesn't hide the other.
        var answers = await Task.WhenAll(open.Select(async c => (c, list: await graph.ListCommentsAsync(c.Platform, c.AccountId, c.Token, ct))));
        var done = await DoneAsync("comment", ct);

        var comments = new List<InboxCommentDto>();
        foreach (var (c, list) in answers)
        {
            if (!list.Ok) { Fail(channels, c.Platform, list.Error, list.PermissionDenied); continue; }
            foreach (var thread in list.Items)
                foreach (var m in thread.Comments.Where(m => !m.ByUs))
                    comments.Add(new InboxCommentDto(c.Platform, m.Id, m.Text, m.AuthorName, m.At, m.Likes, m.Hidden, m.CanHide, CanLike: c.Platform == SocialPlatform.Facebook, m.LikedByUs,
                        // Somebody writing again under our answer needs an answer again, and brings back a comment marked as done.
                        Answered: m.Replies.OrderBy(r => r.At).LastOrDefault() is { ByUs: true },
                        Done: done.TryGetValue(m.Id, out var upTo) && upTo >= m.Replies.Where(r => !r.ByUs).Select(r => r.At).Append(m.At).Max().UtcDateTime.AddSeconds(-1),
                        Short(thread.PostText, 160), thread.Permalink,
                        [.. m.Replies.Select(r => new InboxReplyDto(r.Id, r.Text, r.AuthorName, r.At, r.ByUs, r.Hidden, r.CanHide))]));
        }
        return new InboxCommentsDto(channels, [.. comments.OrderByDescending(m => m.At)], time.GetUtcNow());
    }

    public async Task ReplyAsync(SocialPlatform platform, string commentId, string text, CancellationToken ct)
    {
        var c = await ToAnswerAsync(platform, MetaFeatures.Comments, commentId, ct);
        Need(await graph.ReplyToCommentAsync(platform, commentId, text.Trim(), c.Token, ct));
    }

    public async Task HideAsync(SocialPlatform platform, string commentId, bool hide, CancellationToken ct)
    {
        var c = await ToAnswerAsync(platform, MetaFeatures.Comments, commentId, ct);
        Need(await graph.HideCommentAsync(platform, commentId, hide, c.Token, ct));
    }

    public async Task LikeAsync(SocialPlatform platform, string commentId, bool like, CancellationToken ct)
    {
        if (platform != SocialPlatform.Facebook) throw new ProfileService.Refused("Instagram doesn't let apps like comments. You can do it in the Instagram app.", 400);
        var c = await ToAnswerAsync(platform, MetaFeatures.Comments, commentId, ct);
        Need(await graph.LikeCommentAsync(commentId, like, c.Token, ct));
    }

    public async Task DeleteAsync(SocialPlatform platform, string commentId, CancellationToken ct)
    {
        var c = await ToAnswerAsync(platform, MetaFeatures.Comments, commentId, ct);
        // The same call would delete a whole post if it were given a post's ID, so make sure this really is a comment.
        if (!await graph.IsCommentAsync(platform, commentId, c.Token, ct)) throw new ProfileService.Refused("That comment doesn't exist any more.", 404);
        Need(await graph.DeleteCommentAsync(platform, commentId, c.Token, ct));
    }

    // ================================================================== messages

    public async Task<InboxConversationsDto> ConversationsAsync(CancellationToken ct)
    {
        var (channels, open) = await OpenAsync(MetaFeatures.Messages, ct);
        var answers = await Task.WhenAll(open.Select(async c => (c, list: await graph.ListConversationsAsync(c.Platform, c.AccountId, c.Token, ct))));
        var done = await DoneAsync("conversation", ct);

        var all = new List<InboxConversationDto>();
        foreach (var (c, list) in answers)
        {
            if (!list.Ok) { Fail(channels, c.Platform, list.Error, list.PermissionDenied); continue; }
            // "Done" only counts up to the message that was the newest then; a new one brings the conversation back.
            all.AddRange(list.Items.Select(v => new InboxConversationDto(c.Platform, v.Id, v.PersonName ?? "Someone", Short(v.LastText, 120), v.LastByUs, v.UpdatedAt, v.Unread,
                Done: done.TryGetValue(v.Id, out var upTo) && upTo >= v.UpdatedAt.UtcDateTime.AddSeconds(-1))));
        }
        return new InboxConversationsDto(channels, [.. all.OrderByDescending(v => v.At)], time.GetUtcNow());
    }

    public async Task<InboxThreadDto> ThreadAsync(SocialPlatform platform, string conversationId, CancellationToken ct)
    {
        CheckId(conversationId);
        var c = await ToReadAsync(platform, MetaFeatures.Messages, ct);
        var list = await graph.ListMessagesAsync(platform, conversationId, c.AccountId, c.Token, ct);
        if (!list.Ok) throw new ProfileService.Refused(list.Error!, 502);
        return new InboxThreadDto(platform, conversationId, [.. list.Items.Select(m => new InboxMessageDto(m.Id, m.Text, m.ByUs, m.At, m.HasAttachment))], AnswerUntil(list.Items));
    }

    public async Task<InboxThreadDto> AnswerAsync(SocialPlatform platform, string conversationId, string text, CancellationToken ct)
    {
        var c = await ToAnswerAsync(platform, MetaFeatures.Messages, conversationId, ct);
        var list = await graph.ListMessagesAsync(platform, conversationId, c.AccountId, c.Token, ct);
        if (!list.Ok) throw new ProfileService.Refused(list.Error!, 502);
        if (AnswerUntil(list.Items) is null)
            throw new ProfileService.Refused($"{platform} only allows an answer within 24 hours of the person's last message. Answer from the {platform} app instead.");

        // Who to write to comes from the conversation itself, never from the browser.
        var person = await graph.GetConversationPersonAsync(platform, conversationId, c.AccountId, c.Token, ct) ?? throw new ProfileService.Refused("We couldn't see who this conversation is with. Answer from the app instead.", 502);
        Need(await graph.SendMessageAsync(platform, person, text.Trim(), c.Token, ct));
        return await ThreadAsync(platform, conversationId, ct);
    }

    private DateTimeOffset? AnswerUntil(IReadOnlyList<RemoteMessage> messages)
    {
        var last = messages.Where(m => !m.ByUs).Select(m => (DateTimeOffset?)m.At).Max();
        return last + AnswerWindow is { } until && until > time.GetUtcNow() ? until : null;
    }

    // ================================================================== done marks

    public async Task MarkAsync(InboxDoneRequest req, CancellationToken ct)
    {
        CheckId(req.Id);
        var uid = current.Id;
        var mark = await db.InboxMarks.FirstOrDefaultAsync(m => m.UserId == uid && m.ExternalId == req.Id, ct);
        if (!req.Done)
        {
            if (mark is null) return;
            db.InboxMarks.Remove(mark);
        }
        else if (mark is null)
            db.InboxMarks.Add(new InboxMark { Id = Guid.NewGuid(), UserId = uid, Platform = req.Platform, Kind = req.Kind, ExternalId = req.Id, UpToUtc = time.GetUtcNow().UtcDateTime });
        else mark.UpToUtc = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
    }

    private async Task<Dictionary<string, DateTime>> DoneAsync(string kind, CancellationToken ct)
    {
        var uid = current.Id;
        var rows = await db.InboxMarks.Where(m => m.UserId == uid && m.Kind == kind).Select(m => new { m.ExternalId, m.UpToUtc, m.CreatedAtUtc }).ToListAsync(ct);
        return rows.ToDictionary(m => m.ExternalId, m => DateTime.SpecifyKind(m.UpToUtc ?? m.CreatedAtUtc, DateTimeKind.Utc));
    }

    // ================================================================== accounts

    /// <summary>Which channels can be read, and for the others, why not.</summary>
    private async Task<(List<InboxChannelDto> Channels, List<Channel> Open)> OpenAsync(string feature, CancellationToken ct)
    {
        var channels = new List<InboxChannelDto>();
        var open = new List<Channel>();
        foreach (var platform in Both)
        {
            var (status, account) = await accounts.GetWithAccountAsync(platform, ct);
            var token = account is null ? null : store.UnprotectToken(account);
            var name = feature == MetaFeatures.Comments ? "comments" : "messages";
            if (account is null || token is null)
                channels.Add(new InboxChannelDto(platform, false, false, $"Connect {platform} to see its {name} here.", null));
            else if (account.Verification.State != VerificationState.Verified)
                channels.Add(new InboxChannelDto(platform, false, false, $"Your {platform} connection needs attention. Open Social accounts to check it.", null));
            else if (!MetaFeatures.IsOn(platform, feature, account.Verification))
                channels.Add(new InboxChannelDto(platform, false, false, $"Turn on {name} for {platform} to see them here.", options.Value.Offers(feature) ? feature : null));
            else
            {
                var live = status.PublishMode == PublishMode.Live;
                channels.Add(new InboxChannelDto(platform, true, live, live ? null : status.Notices.FirstOrDefault() ?? $"Your {platform} account isn't live right now, so answers can't be sent.", null));
                open.Add(new Channel(platform, account.AccountId, token, live));
            }
        }
        return (channels, open);
    }

    private void Fail(List<InboxChannelDto> channels, SocialPlatform platform, string? why, bool denied)
    {
        var i = channels.FindIndex(c => c.Platform == platform);
        channels[i] = channels[i] with { Ready = false, CanAnswer = false, Why = why ?? $"{platform} couldn't be read right now. Please try again in a moment.", TurnOn = null };
        _ = denied;
    }

    private async Task<Channel> ToReadAsync(SocialPlatform platform, string feature, CancellationToken ct)
    {
        var (channels, open) = await OpenAsync(feature, ct);
        return open.FirstOrDefault(c => c.Platform == platform) ?? throw new ProfileService.Refused(channels.First(c => c.Platform == platform).Why!);
    }

    private async Task<Channel> ToAnswerAsync(SocialPlatform platform, string feature, string id, CancellationToken ct)
    {
        CheckId(id);
        var (channels, open) = await OpenAsync(feature, ct);
        var c = open.FirstOrDefault(x => x.Platform == platform);
        if (c is not { Live: true }) throw new ProfileService.Refused(channels.First(x => x.Platform == platform).Why!);
        return c;
    }

    private static void CheckId(string id)
    {
        if (!IdRegex().IsMatch(id)) throw new ProfileService.Refused("That isn't a valid comment or conversation.", 400);
    }

    private static void Need(MetaGraphClient.GraphResult res)
    {
        if (!res.Ok) throw new ProfileService.Refused(res.Error!, 502);
    }

    private static string Short(string s, int max)
    {
        s = string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s.Length <= max ? s : s[..(max - 1)].TrimEnd() + "…";
    }
}
