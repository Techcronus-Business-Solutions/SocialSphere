using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using SocialSphere.Api.Models;

namespace SocialSphere.Api.Services;

/// <summary>One comment, read from Facebook or Instagram.</summary>
/// <param name="ByUs">Written by the connected Page or account itself.</param>
/// <param name="CanHide">Facebook doesn't let a Page hide its own comments, for example.</param>
public sealed record RemoteComment(string Id, string Text, string? AuthorName, DateTimeOffset At, int Likes, bool Hidden, bool ByUs, bool CanHide, bool LikedByUs, string? ParentId, IReadOnlyList<RemoteComment> Replies);

/// <summary>A post with its newest comments, for the Inbox.</summary>
public sealed record RemoteThread(string PostId, string PostText, string? Permalink, DateTimeOffset PostedAt, int CommentCount, IReadOnlyList<RemoteComment> Comments);

public sealed record RemoteConversation(string Id, string? PersonName, string? PersonId, DateTimeOffset UpdatedAt, string LastText, bool LastByUs, int Unread);

public sealed record RemoteMessage(string Id, string Text, bool ByUs, DateTimeOffset At, bool HasAttachment);

/// <summary>A list from Meta, or why it couldn't be read.</summary>
public sealed record RemoteList<T>(bool Ok, IReadOnlyList<T> Items, string? Error, bool PermissionDenied = false)
{
    public static RemoteList<T> From(IReadOnlyList<T> items) => new(true, items, null);
    public static RemoteList<T> Failed(MetaGraphClient.GraphResult r) => new(false, [], r.Error, r.PermissionDenied);
}

public sealed partial class MetaGraphClient
{
    // ================================================================== Comments

    /// <summary>Adds a comment under a post, as the Page or the Instagram account.</summary>
    public Task<GraphResult> AddCommentAsync(SocialPlatform platform, string postId, string text, string token, CancellationToken ct) =>
        PostFormAsync($"{Uri.EscapeDataString(postId)}/comments", token, new Dictionary<string, string> { ["message"] = text }, ct, platform.ToString(), Act.Comment);

    /// <summary>The newest posts that have comments, each with its latest comments and the replies under them.</summary>
    public async Task<RemoteList<RemoteThread>> ListCommentsAsync(SocialPlatform platform, string accountId, string token, CancellationToken ct)
    {
        var account = Uri.EscapeDataString(accountId);
        var instagram = platform == SocialPlatform.Instagram;
        const string fb = "id,message,created_time,from{id,name},like_count,is_hidden,can_hide,user_likes";
        const string ig = "id,text,timestamp,username,from{id,username},like_count,hidden";
        var path = instagram
            ? $"{account}/media?limit=15&fields=id,caption,permalink,timestamp,comments_count,comments.limit(25){{{ig},replies.limit(25){{{ig}}}}}"
            : $"{account}/published_posts?limit=15&fields=id,message,permalink_url,created_time,comments.limit(25).order(reverse_chronological).summary(true){{{fb},comments.limit(25){{{fb}}}}}";
        var res = await GetAsync(path, token, ct, platform.ToString());
        if (!res.Ok) return RemoteList<RemoteThread>.Failed(res);

        var threads = new List<RemoteThread>();
        foreach (var p in Items(res.Body!.Value))
        {
            var comments = Under(p, "comments").Select(c => Comment(c, accountId, instagram, null)).ToList();
            if (comments.Count == 0) continue;
            var count = instagram ? Number(p, "comments_count") : p.TryGetProperty("comments", out var cs) && cs.TryGetProperty("summary", out var sum) ? Number(sum, "total_count") : comments.Count;
            threads.Add(new RemoteThread(Str(p, "id") ?? "", Str(p, instagram ? "caption" : "message") ?? "", Str(p, instagram ? "permalink" : "permalink_url"),
                When(p, instagram ? "timestamp" : "created_time"), Math.Max(count, comments.Count), comments));
        }
        return RemoteList<RemoteThread>.From(threads);
    }

    private static RemoteComment Comment(JsonElement c, string accountId, bool instagram, string? parent)
    {
        var id = Str(c, "id") ?? "";
        string? fromId = null, fromName = instagram ? Str(c, "username") : null;
        if (c.TryGetProperty("from", out var from) && from.ValueKind == JsonValueKind.Object)
        {
            fromId = Str(from, "id");
            fromName ??= Str(from, instagram ? "username" : "name");
        }
        var byUs = fromId == accountId;
        var replies = Under(c, instagram ? "replies" : "comments").Select(r => Comment(r, accountId, instagram, id)).OrderBy(r => r.At).ToList();
        return new RemoteComment(id, Str(c, instagram ? "text" : "message") ?? "", fromName, When(c, instagram ? "timestamp" : "created_time"),
            Number(c, "like_count"), Flag(c, instagram ? "hidden" : "is_hidden"), byUs,
            CanHide: !byUs && (instagram || !c.TryGetProperty("can_hide", out var can) || can.ValueKind != JsonValueKind.False),
            LikedByUs: Flag(c, "user_likes"), parent, replies);
    }

    /// <summary>Answers a comment. The answer appears under it, from the Page or the Instagram account.</summary>
    public Task<GraphResult> ReplyToCommentAsync(SocialPlatform platform, string commentId, string text, string token, CancellationToken ct) =>
        PostFormAsync($"{Uri.EscapeDataString(commentId)}/{(platform == SocialPlatform.Instagram ? "replies" : "comments")}", token,
            new Dictionary<string, string> { ["message"] = text }, ct, platform.ToString(), Act.Comment);

    public Task<GraphResult> HideCommentAsync(SocialPlatform platform, string commentId, bool hide, string token, CancellationToken ct) =>
        PostFormAsync(Uri.EscapeDataString(commentId), token,
            new Dictionary<string, string> { [platform == SocialPlatform.Instagram ? "hide" : "is_hidden"] = hide ? "true" : "false" }, ct, platform.ToString(), Act.Comment);

    public Task<GraphResult> DeleteCommentAsync(SocialPlatform platform, string commentId, string token, CancellationToken ct) =>
        DeleteAsync(Uri.EscapeDataString(commentId), token, ct, platform.ToString(), Act.Comment);

    /// <summary>Whether an ID belongs to a comment. A post has none of the fields asked for here, so Meta refuses.</summary>
    public async Task<bool> IsCommentAsync(SocialPlatform platform, string id, string token, CancellationToken ct) =>
        (await GetAsync($"{Uri.EscapeDataString(id)}?fields={(platform == SocialPlatform.Instagram ? "id,text,username" : "id,can_remove,comment_count")}", token, ct, platform.ToString(), Act.Comment)).Ok;

    /// <summary>Likes or unlikes a comment as the Page (Facebook only; Instagram doesn't let apps do this).</summary>
    public Task<GraphResult> LikeCommentAsync(string commentId, bool like, string token, CancellationToken ct) =>
        like ? PostFormAsync($"{Uri.EscapeDataString(commentId)}/likes", token, [], ct, act: Act.Comment)
             : DeleteAsync($"{Uri.EscapeDataString(commentId)}/likes", token, ct, act: Act.Comment);

    // ================================================================== Messages

    /// <summary>The most recent conversations. Instagram's are read through the Page its account is linked to, like everything else about it.</summary>
    public async Task<RemoteList<RemoteConversation>> ListConversationsAsync(SocialPlatform platform, string accountId, string token, CancellationToken ct)
    {
        var res = await GetAsync($"me/conversations?platform={(platform == SocialPlatform.Instagram ? "instagram" : "messenger")}&limit=25&fields=id,updated_time,unread_count,participants,messages.limit(1){{id,message,from,created_time}}", token, ct, platform.ToString());
        if (!res.Ok) return RemoteList<RemoteConversation>.Failed(res);

        var me = await GetPageIdAsync(token, ct);
        var list = new List<RemoteConversation>();
        foreach (var c in Items(res.Body!.Value))
        {
            var other = Under(c, "participants").FirstOrDefault(p => Str(p, "id") is { } id && id != accountId && id != me);
            var last = Under(c, "messages").FirstOrDefault();
            var by = last.ValueKind == JsonValueKind.Object && last.TryGetProperty("from", out var f) ? Str(f, "id") : null;
            list.Add(new RemoteConversation(Str(c, "id") ?? "", other.ValueKind == JsonValueKind.Object ? Str(other, "name") ?? Str(other, "username") : null,
                other.ValueKind == JsonValueKind.Object ? Str(other, "id") : null, When(c, "updated_time"),
                last.ValueKind == JsonValueKind.Object ? Str(last, "message") ?? "" : "", by is not null && (by == accountId || by == me), Number(c, "unread_count")));
        }
        return RemoteList<RemoteConversation>.From(list);
    }

    /// <summary>The newest messages of one conversation, oldest first. Meta only gives the text of the last 20.</summary>
    public async Task<RemoteList<RemoteMessage>> ListMessagesAsync(SocialPlatform platform, string conversationId, string accountId, string token, CancellationToken ct)
    {
        var res = await GetAsync($"{Uri.EscapeDataString(conversationId)}?fields=messages.limit(20){{id,message,from,created_time,attachments}}", token, ct, platform.ToString(), Act.Message);
        if (!res.Ok) return RemoteList<RemoteMessage>.Failed(res);
        var me = await GetPageIdAsync(token, ct);
        return RemoteList<RemoteMessage>.From([.. Under(res.Body!.Value, "messages")
            .Select(m =>
            {
                var by = m.TryGetProperty("from", out var f) ? Str(f, "id") : null;
                return new RemoteMessage(Str(m, "id") ?? "", Str(m, "message") ?? "", by == accountId || by == me, When(m, "created_time"), Under(m, "attachments").Any());
            })
            .OrderBy(m => m.At)]);
    }

    /// <summary>The ID of the person on the other side of a conversation, or null when Meta doesn't say.</summary>
    public async Task<string?> GetConversationPersonAsync(SocialPlatform platform, string conversationId, string accountId, string token, CancellationToken ct)
    {
        var res = await GetAsync($"{Uri.EscapeDataString(conversationId)}?fields=participants", token, ct, platform.ToString(), Act.Message);
        if (!res.Ok) return null;
        var me = await GetPageIdAsync(token, ct);
        return Under(res.Body!.Value, "participants").Select(p => Str(p, "id")).FirstOrDefault(id => id is not null && id != accountId && id != me);
    }

    /// <summary>Sends an answer to a person who wrote to the Page or the Instagram account within the last 24 hours.</summary>
    public async Task<GraphResult> SendMessageAsync(SocialPlatform platform, string personId, string text, string token, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, WithProof(Url("me/messages"), token))
        {
            Content = new StringContent(JsonSerializer.Serialize(new { recipient = new { id = personId }, messaging_type = "RESPONSE", message = new { text } }), Encoding.UTF8, "application/json")
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await SendAsync(req, ct, null, platform.ToString(), Act.Message);
    }

    /// <summary>The ID of the Page a Page token belongs to. Messages name the Page, not the Instagram account, as their sender.</summary>
    private async Task<string?> GetPageIdAsync(string token, CancellationToken ct) => (await GetAsync("me?fields=id", token, ct)).Text("id");

    // ================================================================== Reading Meta's JSON

    /// <summary>The rows of a list answer ({"data": [...]}).</summary>
    private static IEnumerable<JsonElement> Items(JsonElement body) =>
        body.ValueKind == JsonValueKind.Object && body.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array ? data.EnumerateArray() : [];

    /// <summary>The rows of a list nested in a field ({"comments": {"data": [...]}}).</summary>
    private static IEnumerable<JsonElement> Under(JsonElement e, string field) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(field, out var inner) ? Items(inner) : [];

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? AsText(v) : null;

    private static int Number(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? (int)Math.Clamp(d, 0, int.MaxValue) : 0;

    private static bool Flag(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    /// <summary>Meta writes times as "2026-12-23T06:10:00+0000", without the colon .NET expects in the offset.</summary>
    internal static DateTimeOffset When(JsonElement e, string name)
    {
        var text = Str(e, name);
        if (text is null) return DateTimeOffset.UnixEpoch;
        if (long.TryParse(text, out var unix)) return DateTimeOffset.FromUnixTimeSeconds(unix);
        if (text.Length > 5 && text[^5] is '+' or '-' && text[^3] != ':') text = text[..^2] + ":" + text[^2..];
        return DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at.ToUniversalTime() : DateTimeOffset.UnixEpoch;
    }
}
