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
/// query string) so they never end up in HttpClient request logs. This file holds signing in, tokens and the plumbing; posting is in
/// MetaGraphClient.Publishing.cs, Page details in .Profile.cs, comments and messages in .Inbox.cs and numbers in .Insights.cs.
/// </summary>
public sealed partial class MetaGraphClient(HttpClient http, IOptions<MetaOptions> options, ILogger<MetaGraphClient> logger)
{
    private readonly MetaOptions _o = options.Value;

    /// <summary>Uploading a picture can take longer than a plain call, so it gets more time.</summary>
    private static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(120);

    /// <param name="Unreachable">True when the call failed because Meta couldn't be reached, not because Meta said no.</param>
    /// <param name="MaybeSent">True when the connection was lost after the request may already have arrived, so Meta may have acted on it.</param>
    /// <param name="Code">Meta's error code, or 0.</param>
    /// <param name="Subcode">Meta's error subcode, or 0.</param>
    public sealed record GraphResult(bool Ok, JsonElement? Body, string? Error, bool Unreachable = false, bool MaybeSent = false, int Code = 0, int Subcode = 0)
    {
        /// <summary>Meta's error code 10, and the 200s: the login didn't grant a permission this call needs.</summary>
        public bool PermissionDenied => !Ok && (Code == 10 || Code is >= 200 and <= 299);

        public string? Text(string name) => Body is { ValueKind: JsonValueKind.Object } b && b.TryGetProperty(name, out var v) ? AsText(v) : null;
    }

    /// <summary>What a request is trying to do, so an error can be explained in the right words.</summary>
    public enum Act { Read, Post, Change, Delete, Comment, Message, Numbers }

    /// <summary>A text or number value as text, or null for anything else.</summary>
    internal static string? AsText(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => v.GetString(),
        JsonValueKind.Number => v.GetRawText(),
        _ => null
    };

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
        var lookup = await GetAsync($"{Uri.EscapeDataString(accountId)}?fields={fields}", token, ct, platform.ToString());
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
                if (why is not null) logger.LogInformation("Meta says a saved token is no longer valid: {Reason}", why);
                return new TokenCheck(TokenState.Invalid, type, ends, dataEnds, "Your connection to Facebook has ended. Open Social accounts and choose Reconnect.");
            }
            // debug_token itself failed (wrong app secret, say). Fall through and ask Meta about the token directly.
        }

        var me = await GetAsync("me?fields=id", token, ct);
        if (me.Ok) return new TokenCheck(TokenState.Valid, null, null, null, null);
        return new TokenCheck(me.Unreachable || !IsTokenError(me) ? TokenState.Unknown : TokenState.Invalid, null, null, null, me.Error);
    }

    /// <summary>
    /// A Facebook Page the person manages and shared with the app, with the Page token Meta gave for it. When the Page has
    /// an Instagram professional account linked to it (and Instagram was asked for), that account's ID and username too.
    /// </summary>
    public sealed record FacebookPage(string Id, string Name, string Token, string? InstagramId = null, string? InstagramUsername = null);

    /// <param name="PermissionDenied">True when Meta refused because the login didn't include a permission the request needed.</param>
    public sealed record PagesResult(bool Ok, IReadOnlyList<FacebookPage> Pages, string? Error, bool Unreachable, bool PermissionDenied = false);

    /// <summary>
    /// Step two of "Connect with Facebook": swaps the one-time code Facebook sent back for a user token. Meta checks the
    /// redirect address against the one used to open the dialog, so it must be passed unchanged.
    /// </summary>
    public async Task<TokenResult> ExchangeCodeAsync(string code, string redirectUri, CancellationToken ct)
    {
        if (!_o.HasAppCredentials)
            return new TokenResult(false, null, "Connecting to Facebook isn't available right now. Please try again later.", false);

        var url = Url("oauth/access_token") +
                  "?client_id=" + Uri.EscapeDataString(_o.AppId!) +
                  "&redirect_uri=" + Uri.EscapeDataString(redirectUri) +
                  "&client_secret=" + Uri.EscapeDataString(_o.AppSecret!) +
                  "&code=" + Uri.EscapeDataString(code);
        var res = await SendAsync(new HttpRequestMessage(HttpMethod.Get, url), ct);
        if (!res.Ok) return new TokenResult(false, null, res.Error, res.Unreachable);
        return res.Body!.Value.TryGetProperty("access_token", out var t) && t.GetString() is { Length: > 0 } token
            ? new TokenResult(true, token, null, false)
            : new TokenResult(false, null, "Facebook didn't finish the login. Please try again.", false);
    }

    /// <summary>
    /// The Pages the person manages and allowed the app to use, each with its Page token. Made with a long-lived user token,
    /// these Page tokens don't expire. Only the first 100 Pages are read. With <paramref name="includeInstagram"/> each Page
    /// also reports the Instagram professional account linked to it; that needs the instagram_basic permission, so it is
    /// asked for only when Instagram is being connected and never when Facebook is. Meta sometimes leaves the Instagram
    /// account out of the list even though it is linked, so a Page that came back without one is asked about directly
    /// (the Page's own lookup, as Meta's Instagram documentation describes) before it is written off.
    /// </summary>
    public async Task<PagesResult> ListPagesAsync(string userToken, CancellationToken ct, bool includeInstagram = false)
    {
        var fields = includeInstagram ? "id,name,access_token,instagram_business_account{id,username}" : "id,name,access_token";
        var res = await GetAsync($"me/accounts?fields={fields}&limit=100", userToken, ct);
        if (!res.Ok) return new PagesResult(false, [], res.Error, res.Unreachable, res.PermissionDenied);

        var pages = new List<FacebookPage>();
        if (res.Body!.Value.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in data.EnumerateArray())
            {
                var id = p.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;
                var token = p.TryGetProperty("access_token", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(token)) continue;
                var name = p.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(n.GetString()) ? n.GetString()! : id;

                string? igId = null, igName = null;
                if (includeInstagram && p.TryGetProperty("instagram_business_account", out var ig) && ig.ValueKind == JsonValueKind.Object)
                {
                    igId = ig.TryGetProperty("id", out var gi) && gi.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(gi.GetString()) ? gi.GetString() : null;
                    igName = ig.TryGetProperty("username", out var gu) && gu.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(gu.GetString()) ? gu.GetString() : null;
                }
                pages.Add(new FacebookPage(id, name, token, igId, igName));
            }
        }

        if (includeInstagram)
        {
            for (var i = 0; i < pages.Count && i < MaxPageLookups; i++)
            {
                if (pages[i].InstagramId is not null) continue;
                var (igId, igName) = await GetPageInstagramAsync(pages[i].Id, userToken, ct);
                if (igId is not null) pages[i] = pages[i] with { InstagramId = igId, InstagramUsername = igName };
            }
        }
        return new PagesResult(true, pages, null, false);
    }

    private const int MaxPageLookups = 25;

    /// <summary>The Instagram professional account linked to one Page, asked of the Page itself. (null, null) when there is none or Meta says no.</summary>
    private async Task<(string? Id, string? Username)> GetPageInstagramAsync(string pageId, string userToken, CancellationToken ct)
    {
        var res = await GetAsync($"{Uri.EscapeDataString(pageId)}?fields=instagram_business_account{{id,username}}", userToken, ct);
        if (!res.Ok || res.Body is not { } body || !body.TryGetProperty("instagram_business_account", out var ig) || ig.ValueKind != JsonValueKind.Object)
            return (null, null);
        var id = ig.TryGetProperty("id", out var gi) && gi.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(gi.GetString()) ? gi.GetString() : null;
        var name = ig.TryGetProperty("username", out var gu) && gu.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(gu.GetString()) ? gu.GetString() : null;
        return (id, name);
    }

    /// <summary>Swaps a user token (short or long-lived) for a long-lived one, about 60 days. Needs the app ID and secret.</summary>
    public async Task<TokenResult> ExchangeForLongLivedAsync(string userToken, CancellationToken ct)
    {
        if (!_o.HasAppCredentials)
            return new TokenResult(false, null, "This connection can't be renewed automatically right now. Please reconnect when asked.", false);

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
            : new TokenResult(false, null, "Facebook didn't renew the connection. Please reconnect.", false);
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
                "Facebook didn't give SocialSphere access to that Page. Make sure you manage the Page, then reconnect and keep every permission switched on.", false);
    }

    /// <summary>Meta's error code 190 means the token itself is expired, revoked or malformed.</summary>
    private static bool IsTokenError(GraphResult r) => r.Code == 190;

    /// <summary>A Unix-seconds field from debug_token. Meta writes 0 for "never", which comes back as null.</summary>
    private static DateTimeOffset? UnixTime(JsonElement data, string name) =>
        data.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var s) && s > 0
            ? DateTimeOffset.FromUnixTimeSeconds(s)
            : null;

    /// <summary>What a customer is told when Meta refuses a request: a plain sentence and, where there is one, the next step.</summary>
    private static string FriendlyError(string platform, Act act, int httpStatus, int code, int sub)
    {
        if (code == 190)
            return $"Your connection to {platform} has ended. Open Social accounts and choose Reconnect.";
        if (platform == "Instagram" && InstagramReason(sub) is { } reason)
            return reason;
        if (act == Act.Message && (code == 10 && sub is 2534022 or 2018278 || code == 551))
            return code == 551
                ? "This person can't receive messages right now."
                : $"{platform} only allows a reply within 24 hours of the person's last message. Answer from the {platform} app instead.";
        if (code == 10 || code is >= 200 and <= 299)
            return act is Act.Post
                ? $"SocialSphere doesn't have permission to do that on {platform}. Open Social accounts, choose Reconnect and keep every permission switched on."
                : $"SocialSphere doesn't have permission to do that on {platform} yet. Open Social accounts, turn this feature on and keep every permission switched on.";
        if (code is 4 or 17 or 32 or 613 || code is >= 80000 and <= 80099)
            return $"{platform} is limiting how fast this can be done. Please wait a few minutes and try again.";
        if (code == 368)
            return act is Act.Post
                ? $"{platform} has temporarily blocked posting from this account. Please try again later."
                : $"{platform} has temporarily blocked this account from doing that. Please try again later.";
        if (code == 9004)
            return "Instagram couldn't load the picture or video for this post. Please try again in a few minutes.";
        if (httpStatus >= 500 || code is 1 or 2)
            return $"{platform} is having trouble right now. Please try again in a few minutes.";
        if (code == 100)
            return act switch
            {
                Act.Post => $"{platform} didn't accept this post. Check the text, picture and link, then try again.",
                Act.Change => $"{platform} didn't accept that change. Check what you typed, then try again.",
                Act.Delete => $"{platform} couldn't find that any more. It may already be deleted.",
                Act.Comment => $"{platform} couldn't find that comment any more. It may already be deleted.",
                Act.Message => $"{platform} couldn't deliver that message. Refresh the conversation and try again.",
                Act.Numbers => $"{platform} has no numbers for this yet.",
                _ => $"We couldn't find that account on {platform}. Try reconnecting it."
            };
        return $"{platform} couldn't complete that request. Please try again in a few minutes.";
    }

    /// <summary>
    /// Instagram's own reasons for refusing a picture, video or post (its error subcodes), in plain words. Null for anything
    /// not on the list, which then gets a general sentence.
    /// </summary>
    internal static string? InstagramReason(int sub) => sub switch
    {
        2207003 or 2207052 => "Instagram couldn't load the picture or video for this post. Please try again in a few minutes.",
        2207004 => "This picture is too big for Instagram. The limit is 8 MB.",
        2207005 => "Instagram only accepts JPEG pictures.",
        2207009 => "Instagram doesn't accept this picture's shape. It must be between 4:5 (tall) and 1.91:1 (wide).",
        2207010 => "The caption is too long for Instagram. The limit is 2,200 characters.",
        2207020 or 2207008 => "This took too long, so Instagram dropped it. Please publish it again.",
        2207026 => "Instagram can't use this video. Export it as an MP4 (H.264 video, AAC sound, up to 1920 pixels wide) and try again.",
        2207040 => "Instagram allows at most 20 @mentions in one post.",
        2207042 => "This Instagram account has reached Instagram's daily limit for posts sent by apps. Try again tomorrow.",
        2207050 => "Instagram has restricted this account. Open the Instagram app, follow what it asks, then try again.",
        2207051 => "Instagram has temporarily blocked this account from posting. Please try again later.",
        2207073 => "Instagram doesn't let apps delete this kind of post. Delete it in the Instagram app.",
        _ => null
    };

    private static string AppendLink(string message, string? link) =>
        string.IsNullOrWhiteSpace(link) || message.Contains(link) ? message : $"{message}\n\n{link}";

    // ---------- HTTP plumbing ----------

    private string Url(string path)
    {
        var url = $"{_o.GraphApiBaseUrl.TrimEnd('/')}/{_o.GraphApiVersion}/{path}";
        return url;
    }

    private Task<GraphResult> GetAsync(string path, string token, CancellationToken ct, string platform = "Facebook", Act act = Act.Read)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, WithProof(Url(path), token));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return SendAsync(req, ct, null, platform, act);
    }

    private Task<GraphResult> PostFormAsync(string path, string token, Dictionary<string, string> form, CancellationToken ct, string platform = "Facebook", Act act = Act.Post)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, WithProof(Url(path), token)) { Content = new FormUrlEncodedContent(form) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return SendAsync(req, ct, null, platform, act);
    }

    private Task<GraphResult> DeleteAsync(string path, string token, CancellationToken ct, string platform = "Facebook", Act act = Act.Delete)
    {
        var req = new HttpRequestMessage(HttpMethod.Delete, WithProof(Url(path), token));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return SendAsync(req, ct, null, platform, act);
    }

    /// <summary>Adds appsecret_proof (an HMAC, not a secret) when the app secret is configured.</summary>
    private string WithProof(string url, string token)
    {
        if (string.IsNullOrWhiteSpace(_o.AppSecret)) return url;
        var proof = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(_o.AppSecret), Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
        return url + (url.Contains('?') ? "&" : "?") + "appsecret_proof=" + proof;
    }

    private async Task<GraphResult> SendAsync(HttpRequestMessage req, CancellationToken ct, TimeSpan? timeout = null, string platform = "Facebook", Act? act = null)
    {
        var doing = act ?? (req.Method == HttpMethod.Get ? Act.Read : req.Method == HttpMethod.Delete ? Act.Delete : Act.Post);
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

                // Meta's own words, code and trace ID go to the log for whoever runs the server. The customer gets a plain sentence.
                int code = 0, sub = 0;
                string? msg = null, trace = null;
                if (json is { } j && j.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object)
                {
                    if (e.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Number) c.TryGetInt32(out code);
                    if (e.TryGetProperty("error_subcode", out var s) && s.ValueKind == JsonValueKind.Number) s.TryGetInt32(out sub);
                    if (e.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String) msg = m.GetString();
                    if (e.TryGetProperty("fbtrace_id", out var t) && t.ValueKind == JsonValueKind.String) trace = t.GetString();
                }
                logger.LogWarning("Meta answered {Method} with HTTP {Status}: code {Code}, subcode {Subcode}, trace {Trace}: {Message}",
                    req.Method, (int)resp.StatusCode, code, sub, trace, msg ?? "(no message)");
                return new GraphResult(false, json, FriendlyError(platform, doing, (int)resp.StatusCode, code, sub), Code: code, Subcode: sub);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning("Could not reach the Meta Graph API: {Message}{Inner}", ex.Message, ex.InnerException is { } inner ? $" ({inner.GetType().Name}: {inner.Message})" : "");
            // Never connected: nothing was sent. Anything later (a timeout, a dropped connection) may have reached Meta first.
            var neverLeft = ex is HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError or HttpRequestError.SecureConnectionError or HttpRequestError.ProxyTunnelError };
            return new GraphResult(false, null, $"We couldn't reach {platform} right now. Check your connection and try again in a moment.", Unreachable: true, MaybeSent: !neverLeft);
        }
    }
}
