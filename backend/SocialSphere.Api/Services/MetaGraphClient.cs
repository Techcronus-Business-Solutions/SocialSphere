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

    public sealed record GraphResult(bool Ok, JsonElement? Body, string? Error);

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
            return new GraphResult(false, null, "Couldn't reach Meta's Graph API (offline, blocked network or timeout).");
        }
    }
}
