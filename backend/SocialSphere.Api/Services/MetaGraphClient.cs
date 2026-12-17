using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Models;
using SocialSphere.Api.Options;

namespace SocialSphere.Api.Services;

/// <summary>
/// Thin wrapper over the Meta Graph API. Tokens are sent in the Authorization header (not the
/// query string) so they never end up in HttpClient request logs.
/// </summary>
public sealed class MetaGraphClient(HttpClient http, IOptions<MetaOptions> options, ILogger<MetaGraphClient> logger)
{
    private readonly MetaOptions _o = options.Value;

    /// <summary>Uploading a picture can take longer than a plain call, so it gets more time.</summary>
    private static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(120);

    /// <param name="Unreachable">True when the call failed because Meta couldn't be reached, not because Meta said no.</param>
    public sealed record GraphResult(bool Ok, JsonElement? Body, string? Error, bool Unreachable = false);

    /// <summary>What Meta says about a token. <c>Unknown</c> means we couldn't tell (offline, rate limited), which is not the same as expired.</summary>
    public enum TokenState { Valid, Invalid, Unknown }

    /// <param name="Type">"USER" or "PAGE" when Meta says (needs the app ID and secret), otherwise null.</param>
    /// <param name="ExpiresAt">When the token itself ends (a renewal can push this out), or null if it doesn't end.</param>
    /// <param name="DataAccessExpiresAt">When Meta's access to the person's data ends. A renewal does not extend this: the person has to sign in to Facebook again.</param>
    public sealed record TokenCheck(TokenState State, string? Type, DateTimeOffset? ExpiresAt, DateTimeOffset? DataAccessExpiresAt, string? Error)
    {
        /// <summary>The first of the two dates: the day the token stops being useful.</summary>
        public DateTimeOffset? EndsAt => ExpiresAt is null ? DataAccessExpiresAt : DataAccessExpiresAt is null ? ExpiresAt : ExpiresAt < DataAccessExpiresAt ? ExpiresAt : DataAccessExpiresAt;
    }

    public sealed record TokenResult(bool Ok, string? Token, string? Error, bool Unreachable);

    public bool HasAppCredentials => _o.HasAppCredentials;

    // ---------- Verification ----------

    public async Task<VerificationResult> VerifyAsync(SocialPlatform platform, string accountId, string token, CancellationToken ct)
    {
        var result = new VerificationResult { CheckedAt = DateTimeOffset.UtcNow };

        var fields = platform == SocialPlatform.Instagram ? "id,username,name" : "id,name";
        var lookup = await GetAsync($"{Uri.EscapeDataString(accountId)}?fields={fields}", token, ct);
        if (!lookup.Ok)
        {
            result.State = VerificationState.Failed;
            result.Error = lookup.Error;
            result.Unreachable = lookup.Unreachable;
            return result;
        }

        var body = lookup.Body!.Value;
        result.State = VerificationState.Verified;
        result.RemoteName = platform == SocialPlatform.Instagram && body.TryGetProperty("username", out var u)
            ? "@" + u.GetString()
            : body.TryGetProperty("name", out var n) ? n.GetString() : null;

        var (confirmed, granted) = await GetGrantedPermissionsAsync(token, ct);
        result.PermissionsConfirmed = confirmed;
        result.GrantedPermissions = granted;
        return result;
    }

    /// <summary>
    /// Prefers /debug_token (works for user and Page tokens, needs AppId+AppSecret).
    /// Falls back to /me/permissions (user tokens only). Otherwise permissions are unconfirmed.
    /// </summary>
    private async Task<(bool confirmed, List<string> granted)> GetGrantedPermissionsAsync(string token, CancellationToken ct)
    {
        if (_o.HasAppCredentials)
        {
            var appToken = $"{_o.AppId}|{_o.AppSecret}";
            // input_token has to go in the query string here; HttpClient request logging is
            // removed for this client in Program.cs so the URL is never logged.
            var req = new HttpRequestMessage(HttpMethod.Get, Url("debug_token") + "?input_token=" + Uri.EscapeDataString(token));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", appToken);
            var dbg = await SendAsync(req, ct);
            if (dbg.Ok && dbg.Body!.Value.TryGetProperty("data", out var data) &&
                data.TryGetProperty("scopes", out var scopes) && scopes.ValueKind == JsonValueKind.Array)
            {
                return (true, scopes.EnumerateArray().Select(s => s.GetString()!).Where(s => s is not null).ToList());
            }
        }

        var perms = await GetAsync("me/permissions", token, ct);
        if (perms.Ok && perms.Body!.Value.TryGetProperty("data", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            var granted = arr.EnumerateArray()
                .Where(p => p.TryGetProperty("status", out var st) && st.GetString() == "granted")
                .Select(p => p.GetProperty("permission").GetString()!)
                .ToList();
            return (true, granted);
        }

        return (false, []);
    }

    // ---------- Token health and renewal ----------

    /// <summary>
    /// Asks Meta whether a token still works and when it ends. Uses /debug_token when the app ID and secret are set (that
    /// also tells a user token from a Page token); otherwise a plain call to /me. A network problem is "Unknown", never "Invalid".
    /// </summary>
    public async Task<TokenCheck> CheckTokenAsync(string token, CancellationToken ct)
    {
        if (_o.HasAppCredentials)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, Url("debug_token") + "?input_token=" + Uri.EscapeDataString(token));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", $"{_o.AppId}|{_o.AppSecret}");
            var dbg = await SendAsync(req, ct);
            if (dbg.Unreachable) return new TokenCheck(TokenState.Unknown, null, null, null, dbg.Error);

            if (dbg.Ok && dbg.Body!.Value.TryGetProperty("data", out var data) &&
                data.TryGetProperty("is_valid", out var valid) && valid.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                var type = data.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()?.ToUpperInvariant() : null;
                var ends = UnixTime(data, "expires_at");
                var dataEnds = UnixTime(data, "data_access_expires_at");
                if (valid.ValueKind == JsonValueKind.True) return new TokenCheck(TokenState.Valid, type, ends, dataEnds, null);

                var why = data.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var m) ? m.GetString() : null;
                return new TokenCheck(TokenState.Invalid, type, ends, dataEnds, why ?? "Meta says this token is no longer valid.");
            }
            // debug_token itself failed (wrong app secret, say). Fall through and ask Meta about the token directly.
        }

        var me = await GetAsync("me?fields=id", token, ct);
        if (me.Ok) return new TokenCheck(TokenState.Valid, null, null, null, null);
        return new TokenCheck(me.Unreachable || !IsTokenError(me) ? TokenState.Unknown : TokenState.Invalid, null, null, null, me.Error);
    }

    /// <summary>A Facebook Page the person manages and shared with the app, with the Page token Meta gave for it.</summary>
    public sealed record FacebookPage(string Id, string Name, string Token);

    public sealed record PagesResult(bool Ok, IReadOnlyList<FacebookPage> Pages, string? Error, bool Unreachable);

    /// <summary>
    /// Step two of "Connect with Facebook": swaps the one-time code Facebook sent back for a user token. Meta checks the
    /// redirect address against the one used to open the dialog, so it must be passed unchanged.
    /// </summary>
    public async Task<TokenResult> ExchangeCodeAsync(string code, string redirectUri, CancellationToken ct)
    {
        if (!_o.HasAppCredentials)
            return new TokenResult(false, null, "The server has no Meta app ID and secret (Meta__AppId, Meta__AppSecret).", false);

        var url = Url("oauth/access_token") +
                  "?client_id=" + Uri.EscapeDataString(_o.AppId!) +
                  "&redirect_uri=" + Uri.EscapeDataString(redirectUri) +
                  "&client_secret=" + Uri.EscapeDataString(_o.AppSecret!) +
                  "&code=" + Uri.EscapeDataString(code);
        var res = await SendAsync(new HttpRequestMessage(HttpMethod.Get, url), ct);
        if (!res.Ok) return new TokenResult(false, null, res.Error, res.Unreachable);
        return res.Body!.Value.TryGetProperty("access_token", out var t) && t.GetString() is { Length: > 0 } token
            ? new TokenResult(true, token, null, false)
            : new TokenResult(false, null, "Meta didn't return an access token for that login.", false);
    }

    /// <summary>
    /// The Pages the person manages and allowed the app to use, each with its Page token. Made with a long-lived user token,
    /// these Page tokens don't expire. Only the first 100 Pages are read.
    /// </summary>
    public async Task<PagesResult> ListPagesAsync(string userToken, CancellationToken ct)
    {
        var res = await GetAsync("me/accounts?fields=id,name,access_token&limit=100", userToken, ct);
        if (!res.Ok) return new PagesResult(false, [], res.Error, res.Unreachable);

        var pages = new List<FacebookPage>();
        if (res.Body!.Value.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in data.EnumerateArray())
            {
                var id = p.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;
                var token = p.TryGetProperty("access_token", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(token)) continue;
                var name = p.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(n.GetString()) ? n.GetString()! : id;
                pages.Add(new FacebookPage(id, name, token));
            }
        }
        return new PagesResult(true, pages, null, false);
    }

    /// <summary>Swaps a user token (short or long-lived) for a long-lived one, about 60 days. Needs the app ID and secret.</summary>
    public async Task<TokenResult> ExchangeForLongLivedAsync(string userToken, CancellationToken ct)
    {
        if (!_o.HasAppCredentials)
            return new TokenResult(false, null, "The server has no Meta app ID and secret (Meta__AppId, Meta__AppSecret), so the token can't be renewed.", false);

        // Meta wants the app secret and the token as query parameters on this call. HttpClient request logging is turned
        // down in Program.cs, so the address is never written to a log.
        var url = Url("oauth/access_token") + "?grant_type=fb_exchange_token" +
                  "&client_id=" + Uri.EscapeDataString(_o.AppId!) +
                  "&client_secret=" + Uri.EscapeDataString(_o.AppSecret!) +
                  "&fb_exchange_token=" + Uri.EscapeDataString(userToken);
        var res = await SendAsync(new HttpRequestMessage(HttpMethod.Get, url), ct);
        if (!res.Ok) return new TokenResult(false, null, res.Error, res.Unreachable);
        return res.Body!.Value.TryGetProperty("access_token", out var t) && t.GetString() is { Length: > 0 } token
            ? new TokenResult(true, token, null, false)
            : new TokenResult(false, null, "Meta didn't return a long-lived token.", false);
    }

    /// <summary>
    /// Gets the Page access token for a Page from a user token. A Page token made from a long-lived user token does not
    /// expire. The user has to manage the Page and have allowed pages_show_list and pages_manage_posts.
    /// </summary>
    public async Task<TokenResult> GetPageTokenAsync(string pageId, string userToken, CancellationToken ct)
    {
        var res = await GetAsync($"{Uri.EscapeDataString(pageId)}?fields=access_token", userToken, ct);
        if (!res.Ok) return new TokenResult(false, null, res.Error, res.Unreachable);
        return res.Body!.Value.TryGetProperty("access_token", out var t) && t.GetString() is { Length: > 0 } token
            ? new TokenResult(true, token, null, false)
            : new TokenResult(false, null,
                "Meta didn't give a Page token for that Page. The person who made the token must manage the Page and allow pages_show_list and pages_manage_posts.", false);
    }

    /// <summary>Meta's error code 190 means the token itself is expired, revoked or malformed.</summary>
    private static bool IsTokenError(GraphResult r) =>
        r.Body is { } b && b.TryGetProperty("error", out var e) && e.TryGetProperty("code", out var c) &&
        c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var code) && code == 190;

    /// <summary>A Unix-seconds field from debug_token. Meta writes 0 for "never", which comes back as null.</summary>
    private static DateTimeOffset? UnixTime(JsonElement data, string name) =>
        data.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var s) && s > 0
            ? DateTimeOffset.FromUnixTimeSeconds(s)
            : null;

    // ---------- Publishing ----------

    public async Task<GraphResult> PublishFacebookAsync(string pageId, string token, string message, string? link, string? imageUrl, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(imageUrl))
        {
            var photoForm = new Dictionary<string, string> { ["url"] = imageUrl, ["caption"] = AppendLink(message, link) };
            return await PostFormAsync($"{Uri.EscapeDataString(pageId)}/photos", token, photoForm, ct);
        }

        var form = new Dictionary<string, string> { ["message"] = message };
        if (!string.IsNullOrWhiteSpace(link)) form["link"] = link;
        return await PostFormAsync($"{Uri.EscapeDataString(pageId)}/feed", token, form, ct);
    }

    /// <summary>
    /// Posts a picture stored by SocialSphere by uploading its bytes to the Page's photos edge (multipart form data), so
    /// Meta never has to fetch it from this machine and no public image address is needed.
    /// </summary>
    public async Task<GraphResult> PublishFacebookPhotoFileAsync(string pageId, string token, string message, string? link,
        string filePath, string contentType, CancellationToken ct)
    {
        FileStream stream;
        try { stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new GraphResult(false, null, "The picture couldn't be read from disk. Upload it again in the composer.");
        }

        var file = new StreamContent(stream);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        var form = new MultipartFormDataContent
        {
            { new StringContent(AppendLink(message, link), Encoding.UTF8), "caption" },
            { new StringContent("true"), "published" },
            { file, "source", Path.GetFileName(filePath) },
        };

        var req = new HttpRequestMessage(HttpMethod.Post, WithProof(Url($"{Uri.EscapeDataString(pageId)}/photos"), token)) { Content = form };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        // Disposing the request disposes the form and the open file with it.
        return await SendAsync(req, ct, UploadTimeout);
    }

    /// <summary>Two-step Instagram content publishing: create a media container, then publish it.</summary>
    public async Task<GraphResult> PublishInstagramAsync(string igUserId, string token, string caption, string imageUrl, CancellationToken ct)
    {
        var id = Uri.EscapeDataString(igUserId);
        var container = await PostFormAsync($"{id}/media",
            token, new Dictionary<string, string> { ["image_url"] = imageUrl, ["caption"] = caption }, ct);
        if (!container.Ok) return container;

        var creationId = container.Body!.Value.GetProperty("id").GetString()!;

        // Image containers are usually ready immediately; poll briefly just in case.
        for (var i = 0; i < 5; i++)
        {
            var status = await GetAsync($"{Uri.EscapeDataString(creationId)}?fields=status_code", token, ct);
            var code = status.Ok && status.Body!.Value.TryGetProperty("status_code", out var sc) ? sc.GetString() : null;
            if (code is "FINISHED" or null) break;
            if (code is "ERROR" or "EXPIRED") return new GraphResult(false, null, $"Instagram could not process the image (status {code}).");
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }

        return await PostFormAsync($"{id}/media_publish",
            token, new Dictionary<string, string> { ["creation_id"] = creationId }, ct);
    }

    private static string AppendLink(string message, string? link) =>
        string.IsNullOrWhiteSpace(link) || message.Contains(link) ? message : $"{message}\n\n{link}";

    // ---------- HTTP plumbing ----------

    private string Url(string path)
    {
        var url = $"{_o.GraphApiBaseUrl.TrimEnd('/')}/{_o.GraphApiVersion}/{path}";
        return url;
    }

    private Task<GraphResult> GetAsync(string path, string token, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, WithProof(Url(path), token));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return SendAsync(req, ct);
    }

    private Task<GraphResult> PostFormAsync(string path, string token, Dictionary<string, string> form, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, WithProof(Url(path), token)) { Content = new FormUrlEncodedContent(form) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return SendAsync(req, ct);
    }

    /// <summary>Adds appsecret_proof (an HMAC, not a secret) when the app secret is configured.</summary>
    private string WithProof(string url, string token)
    {
        if (string.IsNullOrWhiteSpace(_o.AppSecret)) return url;
        var proof = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(_o.AppSecret), Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
        return url + (url.Contains('?') ? "&" : "?") + "appsecret_proof=" + proof;
    }

    private async Task<GraphResult> SendAsync(HttpRequestMessage req, CancellationToken ct, TimeSpan? timeout = null)
    {
        // The HttpClient has no overall timeout (see Program.cs); every request is limited here instead.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout ?? TimeSpan.FromSeconds(Math.Max(1, _o.TimeoutSeconds)));
        try
        {
            using (req)
            using (var resp = await http.SendAsync(req, limit.Token))
            {
                var text = await resp.Content.ReadAsStringAsync(limit.Token);
                JsonElement? json = null;
                try { json = JsonDocument.Parse(text).RootElement.Clone(); } catch (JsonException) { }

                if (resp.IsSuccessStatusCode && json is not null) return new GraphResult(true, json, null);

                var msg = json is { } j && j.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var m)
                    ? m.GetString()
                    : $"HTTP {(int)resp.StatusCode}";
                return new GraphResult(false, json, $"Meta rejected the request: {msg}");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning("Could not reach the Meta Graph API: {Message}", ex.Message);
            return new GraphResult(false, null, "Couldn't reach Meta's Graph API (offline, blocked network or timeout).", Unreachable: true);
        }
    }
}
