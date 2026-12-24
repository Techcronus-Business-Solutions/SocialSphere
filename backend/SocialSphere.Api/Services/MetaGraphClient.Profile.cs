using System.Net.Http.Headers;
using System.Text.Json;

namespace SocialSphere.Api.Services;

/// <summary>An Instagram account's public profile, as Instagram reports it. Apps can read it but not change it.</summary>
public sealed record InstagramProfile(string Id, string Username, string? Name, string? Bio, string? Website, string? PictureUrl, int Followers, int Following, int Posts);

/// <summary>One of the account's posts, for the list of comment switches.</summary>
public sealed record InstagramPostRow(string Id, string Text, string? Permalink, DateTimeOffset At, int Likes, int Comments, bool CommentsOn);

public sealed partial class MetaGraphClient
{
    private const string PageCore = "id,name,username,link,about,description,phone,emails,website,location,single_line_address,hours,is_always_open,category,followers_count,fan_count,verification_status,cover,picture.width(480).height(480){url,is_silhouette}";
    private const string PageExtra = ",temporary_status,price_range,company_overview,mission,general_info,impressum,is_published";

    /// <summary>
    /// Everything about a Page that can be shown or edited. A few details don't exist on every kind of Page, and asking for one
    /// that doesn't makes the whole call fail, so on that error it asks again for the basics only.
    /// </summary>
    public async Task<GraphResult> GetPageDetailsAsync(string pageId, string token, CancellationToken ct)
    {
        var page = Uri.EscapeDataString(pageId);
        var all = await GetAsync($"{page}?fields={PageCore}{PageExtra}", token, ct);
        return all.Ok || all.Code != 100 ? all : await GetAsync($"{page}?fields={PageCore}", token, ct);
    }

    /// <summary>Changes one or more details of a Page.</summary>
    public Task<GraphResult> UpdatePageAsync(string pageId, IReadOnlyDictionary<string, string> values, string token, CancellationToken ct) =>
        PostFormAsync(Uri.EscapeDataString(pageId), token, new Dictionary<string, string>(values), ct, act: Act.Change);

    /// <summary>
    /// Changes the Page's profile picture. The picture is uploaded to the Page without being shown, then chosen as the profile
    /// picture; if Facebook won't take it that way, it is given a short-lived link to the picture instead.
    /// </summary>
    public async Task<GraphResult> SetPagePictureAsync(string pageId, SendItem picture, string token, CancellationToken ct)
    {
        var page = Uri.EscapeDataString(pageId);
        var up = await PostPhotoAsync(page, token, picture, null, published: false, ct, Act.Change);
        if (up.Ok && up.Text("id") is { Length: > 0 } id)
        {
            var set = await PostFormAsync($"{page}/picture", token, new Dictionary<string, string> { ["photo"] = id }, ct, act: Act.Change);
            if (set.Ok || picture.PublicUrl is null || set.Code != 100) return set;
        }
        else if (picture.PublicUrl is null) return up;
        return await PostFormAsync($"{page}/picture", token, new Dictionary<string, string> { ["picture"] = picture.PublicUrl! }, ct, act: Act.Change);
    }

    /// <summary>Changes the cover photo. Returns the photo's ID in the result's "cover", so the change can be undone later.</summary>
    public async Task<(GraphResult Result, string? PhotoId)> SetPageCoverAsync(string pageId, SendItem picture, string token, CancellationToken ct)
    {
        var page = Uri.EscapeDataString(pageId);
        var up = await PostPhotoAsync(page, token, picture, null, published: false, ct, Act.Change);
        if (!up.Ok || up.Text("id") is not { Length: > 0 } id) return (up, null);
        return (await UpdatePageAsync(pageId, new Dictionary<string, string> { ["cover"] = id, ["no_feed_story"] = "true" }, token, ct), id);
    }

    /// <summary>The Page's settings by name, for those Facebook reports. Different kinds of Page have different ones.</summary>
    public async Task<(GraphResult Result, IReadOnlyDictionary<string, JsonElement> Settings)> GetPageSettingsAsync(string pageId, string token, CancellationToken ct)
    {
        var res = await GetAsync($"{Uri.EscapeDataString(pageId)}/settings", token, ct);
        var found = new Dictionary<string, JsonElement>();
        if (res.Ok)
            foreach (var s in Items(res.Body!.Value))
                if (Str(s, "setting") is { Length: > 0 } name && s.TryGetProperty("value", out var v)) found[name] = v;
        return (res, found);
    }

    /// <summary>Changes one setting. Facebook applies only one per call.</summary>
    public Task<GraphResult> SetPageSettingAsync(string pageId, string name, object value, string token, CancellationToken ct) =>
        PostFormAsync($"{Uri.EscapeDataString(pageId)}/settings", token,
            new Dictionary<string, string> { ["option"] = JsonSerializer.Serialize(new Dictionary<string, object> { [name] = value }) }, ct, act: Act.Change);

    public async Task<(GraphResult Result, InstagramProfile? Profile)> GetInstagramProfileAsync(string igUserId, string token, CancellationToken ct)
    {
        var res = await GetAsync($"{Uri.EscapeDataString(igUserId)}?fields=id,username,name,biography,website,profile_picture_url,followers_count,follows_count,media_count", token, ct, "Instagram");
        if (!res.Ok) return (res, null);
        var b = res.Body!.Value;
        return (res, new InstagramProfile(Str(b, "id") ?? igUserId, Str(b, "username") ?? "", Str(b, "name"), Str(b, "biography"), Str(b, "website"), Str(b, "profile_picture_url"),
            Number(b, "followers_count"), Number(b, "follows_count"), Number(b, "media_count")));
    }

    /// <summary>The account's newest posts with whether people can comment on each.</summary>
    public async Task<RemoteList<InstagramPostRow>> ListInstagramPostsAsync(string igUserId, string token, CancellationToken ct)
    {
        var res = await GetAsync($"{Uri.EscapeDataString(igUserId)}/media?fields=id,caption,permalink,timestamp,like_count,comments_count,is_comment_enabled&limit=12", token, ct, "Instagram");
        return res.Ok
            ? RemoteList<InstagramPostRow>.From([.. Items(res.Body!.Value).Select(m => new InstagramPostRow(Str(m, "id") ?? "", Str(m, "caption") ?? "", Str(m, "permalink"),
                When(m, "timestamp"), Number(m, "like_count"), Number(m, "comments_count"), !m.TryGetProperty("is_comment_enabled", out var on) || on.ValueKind != JsonValueKind.False))])
            : RemoteList<InstagramPostRow>.Failed(res);
    }

    // ------------------------------------------------------------------ profile pictures and covers, for showing here

    /// <summary>Meta's own picture servers. Nothing is ever downloaded from anywhere else.</summary>
    private static readonly string[] PictureHosts = [".fbcdn.net", ".cdninstagram.com", ".fbsbx.com"];
    private const int MaxPictureBytes = 6 * 1024 * 1024;

    /// <summary>
    /// Downloads a profile picture or cover from Meta's picture servers so the browser can show it without contacting Meta itself.
    /// The address comes from Meta, but it is still checked: only Meta's picture hosts, only pictures, and not too big.
    /// </summary>
    public async Task<(byte[] Bytes, string ContentType)?> DownloadPictureAsync(string? address, CancellationToken ct)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var u)) return null;
        var test = Uri.TryCreate(_o.GraphApiBaseUrl, UriKind.Absolute, out var graph) && graph.IsLoopback && u.IsLoopback;     // the local stand-in used in tests
        if (!test && (u.Scheme != Uri.UriSchemeHttps || !PictureHosts.Any(h => u.Host.EndsWith(h, StringComparison.OrdinalIgnoreCase)))) return null;

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            using var resp = await http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            var type = resp.Content.Headers.ContentType?.MediaType;
            if (!resp.IsSuccessStatusCode || type is not ("image/jpeg" or "image/png" or "image/webp") || resp.Content.Headers.ContentLength > MaxPictureBytes) return null;
            await using var body = await resp.Content.ReadAsStreamAsync(limit.Token);
            using var kept = new MemoryStream();
            var buffer = new byte[64 * 1024];
            int n;
            while ((n = await body.ReadAsync(buffer, limit.Token)) > 0)
            {
                if (kept.Length + n > MaxPictureBytes) return null;
                kept.Write(buffer, 0, n);
            }
            return (kept.ToArray(), type);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }
}
