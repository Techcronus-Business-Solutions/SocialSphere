using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace SocialSphere.Api.Services;

/// <summary>
/// One picture or video that goes out with a post, in the order it appears. Pictures and videos stored by SocialSphere have a
/// <paramref name="Path"/>; <paramref name="PublicUrl"/> is the short-lived link Instagram downloads a picture from.
/// </summary>
public sealed record SendItem(bool IsVideo, string? Path, string ContentType, string? PublicUrl)
{
    public string? Alt { get; init; }
    /// <summary>For a video: its cover picture, as a file and as a public link.</summary>
    public string? CoverPath { get; init; }
    public string? CoverUrl { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public double? Seconds { get; init; }
    public string? Codec { get; init; }
}

/// <summary>Lets a long upload tell the page how it is going, and lets the caller remember Meta's upload ID in case the app restarts.</summary>
/// <param name="Stage">uploading (with a percentage), processing, publishing or finishing.</param>
/// <param name="Upload">Called with Meta's ID for the upload before the post is made public.</param>
public sealed record SendHooks(Action<string, int?> Stage, Func<string, Task> Upload)
{
    public static readonly SendHooks None = new((_, _) => { }, _ => Task.CompletedTask);
}

/// <summary>
/// How sending a post went.
/// </summary>
/// <param name="Unsure">The connection was lost at the very moment the post was made public, so it may be live. It must not be sent again automatically.</param>
/// <param name="Note">Something worth telling the person even though it worked.</param>
public sealed record SentPost(bool Ok, string? Id, string? Permalink, string? Error, bool Unsure = false, string? Note = null)
{
    public static SentPost Failed(string? error) => new(false, null, null, error ?? "Publishing failed. Please try again in a few minutes.");
}

public sealed partial class MetaGraphClient
{
    /// <summary>A video can be 100 MB on a slow line.</summary>
    private static readonly TimeSpan VideoUploadTimeout = TimeSpan.FromMinutes(20);

    // Facebook Reels are upright, short and at least this big. Anything else goes out as an ordinary Page video.
    private const double ReelMinSeconds = 3, ReelMaxSeconds = 90;
    private const int ReelMinWidth = 540, ReelMinHeight = 960;

    /// <summary>Whether a video can be a Facebook Reel. Other videos are posted as ordinary videos.</summary>
    public static bool FitsFacebookReel(int width, int height, double? seconds) =>
        width >= ReelMinWidth && height >= ReelMinHeight && Math.Abs((double)width / height - 9.0 / 16) < 0.02
        && seconds is >= ReelMinSeconds and <= ReelMaxSeconds;

    // ================================================================== Facebook

    /// <summary>Posts to a Page: text, a picture, several pictures, a Reel or a video.</summary>
    public async Task<SentPost> SendToFacebookAsync(string pageId, string token, string message, string? link, IReadOnlyList<SendItem> items, SendHooks hooks, CancellationToken ct)
    {
        var page = Uri.EscapeDataString(pageId);

        if (items.FirstOrDefault(i => i.IsVideo) is { } video)
            return FitsFacebookReel(video.Width, video.Height, video.Seconds)
                ? await SendFacebookReelAsync(page, token, AppendLink(message, link), video, hooks, ct)
                : await SendFacebookVideoAsync(page, token, AppendLink(message, link), video, hooks, ct);

        if (items.Count == 0)
        {
            hooks.Stage("publishing", null);
            var form = new Dictionary<string, string> { ["message"] = message };
            if (!string.IsNullOrWhiteSpace(link)) form["link"] = link;
            return FacebookSent(await PostFormAsync($"{page}/feed", token, form, ct));
        }

        if (items.Count == 1)
        {
            hooks.Stage("publishing", null);
            return FacebookSent(await PostPhotoAsync(page, token, items[0], AppendLink(message, link), published: true, ct));
        }

        // Several pictures: each one is uploaded without being shown, then one post brings them together.
        var ids = new List<string>();
        for (var i = 0; i < items.Count; i++)
        {
            hooks.Stage("uploading", i * 100 / items.Count);
            var up = await PostPhotoAsync(page, token, items[i], null, published: false, ct);
            if (!up.Ok || up.Text("id") is not { Length: > 0 } id)
                return SentPost.Failed($"Picture {i + 1} couldn't be uploaded. {up.Error}");
            ids.Add(id);
        }

        hooks.Stage("publishing", null);
        var post = new Dictionary<string, string> { ["message"] = AppendLink(message, link) };
        for (var i = 0; i < ids.Count; i++)
            post[$"attached_media[{i}]"] = JsonSerializer.Serialize(new { media_fbid = ids[i] });
        return FacebookSent(await PostFormAsync($"{page}/feed", token, post, ct));
    }

    /// <summary>
    /// Sends one picture to the Page's photos: by its bytes when it is stored here (so Meta never has to fetch anything from
    /// this machine), or by its address when that is all there is.
    /// </summary>
    private async Task<GraphResult> PostPhotoAsync(string page, string token, SendItem item, string? caption, bool published, CancellationToken ct, Act act = Act.Post)
    {
        if (item.Path is null)
        {
            var byUrl = new Dictionary<string, string> { ["url"] = item.PublicUrl ?? "", ["published"] = published ? "true" : "false" };
            if (caption is not null) byUrl["caption"] = caption;
            if (!string.IsNullOrWhiteSpace(item.Alt)) byUrl["alt_text_custom"] = item.Alt;
            return await PostFormAsync($"{page}/photos", token, byUrl, ct, act: act);
        }

        if (Open(item.Path) is not { } stream)
            return new GraphResult(false, null, "We couldn't read the picture. Please upload it again.");

        var file = new StreamContent(stream);
        file.Headers.ContentType = new MediaTypeHeaderValue(item.ContentType);
        var form = new MultipartFormDataContent();
        if (caption is not null) form.Add(new StringContent(caption, Encoding.UTF8), "caption");
        form.Add(new StringContent(published ? "true" : "false"), "published");
        if (!string.IsNullOrWhiteSpace(item.Alt)) form.Add(new StringContent(item.Alt, Encoding.UTF8), "alt_text_custom");
        form.Add(file, "source", Path.GetFileName(item.Path));

        var req = new HttpRequestMessage(HttpMethod.Post, WithProof(Url($"{page}/photos"), token)) { Content = form };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        // Disposing the request disposes the form and the open file with it.
        return await SendAsync(req, ct, UploadTimeout, act: act);
    }

    /// <summary>A Reel takes three steps: open an upload, send the file, then say "publish".</summary>
    private async Task<SentPost> SendFacebookReelAsync(string page, string token, string description, SendItem video, SendHooks hooks, CancellationToken ct)
    {
        var upload = await UploadFacebookVideoAsync($"{page}/video_reels", token, video, hooks, ct);
        if (upload.Error is not null) return SentPost.Failed(upload.Error);

        hooks.Stage("publishing", null);
        var done = await PostFormAsync($"{page}/video_reels", token, new Dictionary<string, string>
        {
            ["video_id"] = upload.VideoId!, ["upload_phase"] = "finish", ["video_state"] = "PUBLISHED", ["description"] = description
        }, ct);
        if (!done.Ok) return new SentPost(false, null, null, done.Error, done.MaybeSent);

        hooks.Stage("processing", null);
        return await FacebookVideoResultAsync(upload.VideoId!, token, $"https://www.facebook.com/reel/{upload.VideoId}", ct);
    }

    /// <summary>An ordinary Page video, sent in one request with its cover picture.</summary>
    private async Task<SentPost> SendFacebookVideoAsync(string page, string token, string description, SendItem video, SendHooks hooks, CancellationToken ct)
    {
        if (video.Path is null || Open(video.Path) is not { } stream)
            return SentPost.Failed("We couldn't read the video. Please upload it again.");

        hooks.Stage("uploading", 0);
        var form = new MultipartFormDataContent { { new StringContent(description, Encoding.UTF8), "description" } };
        var file = new ProgressContent(stream, video.ContentType, p => hooks.Stage(p < 100 ? "uploading" : "processing", p < 100 ? p : null));
        form.Add(file, "source", Path.GetFileName(video.Path));
        if (video.CoverPath is not null && Open(video.CoverPath) is { } cover)
        {
            var thumb = new StreamContent(cover);
            thumb.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(thumb, "thumb", "cover.jpg");
        }

        var req = new HttpRequestMessage(HttpMethod.Post, WithProof(Url($"{page}/videos"), token)) { Content = form };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var res = await SendAsync(req, ct, VideoUploadTimeout);
        if (!res.Ok) return new SentPost(false, null, null, res.Error, res.MaybeSent);

        var id = res.Text("id") ?? res.Text("video_id");
        if (id is null) return new SentPost(false, null, null, "Facebook didn't confirm the video. Check your Page before you publish it again.", Unsure: true);
        await hooks.Upload(id);
        return await FacebookVideoResultAsync(id, token, $"https://www.facebook.com/{id}", ct);
    }

    /// <summary>Opens an upload on <paramref name="edge"/> (a Reel or a video story) and sends the file to it.</summary>
    private async Task<(string? VideoId, string? Error)> UploadFacebookVideoAsync(string edge, string token, SendItem video, SendHooks hooks, CancellationToken ct)
    {
        hooks.Stage("uploading", 0);
        var start = await PostFormAsync(edge, token, new Dictionary<string, string> { ["upload_phase"] = "start" }, ct);
        if (!start.Ok) return (null, start.Error);
        if (start.Text("video_id") is not { Length: > 0 } videoId) return (null, "Facebook didn't start the upload. Please try again in a few minutes.");
        await hooks.Upload(videoId);

        var address = TrustedUploadAddress(start.Text("upload_url")) ?? $"{UploadHost}/video-upload/{_o.GraphApiVersion}/{videoId}";
        var sent = await UploadBytesAsync(address, token, video, hooks, ct, "Facebook");
        return sent.Ok ? (videoId, null) : (null, sent.Error);
    }

    /// <summary>
    /// Waits a short while for Facebook to finish a video it has accepted, and finds its address. A video that is still being
    /// worked on counts as posted: Facebook shows it by itself when it is ready.
    /// </summary>
    private async Task<SentPost> FacebookVideoResultAsync(string videoId, string token, string fallbackLink, CancellationToken ct)
    {
        string? link = null;
        for (var i = 0; i < 12; i++)
        {
            var res = await GetAsync($"{Uri.EscapeDataString(videoId)}?fields=status,permalink_url", token, ct);
            if (res.Ok)
            {
                if (res.Text("permalink_url") is { Length: > 1 } path)
                    link = path.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? path : "https://www.facebook.com" + path;
                var (state, error) = FacebookVideoState(res.Body!.Value);
                if (state == "error")
                {
                    logger.LogWarning("Facebook accepted video {VideoId} and then couldn't process it: {Reason}", videoId, error);
                    return SentPost.Failed("Facebook couldn't process this video. Export it as an MP4 (H.264) and try again.");
                }
                if (state == "ready") return new SentPost(true, videoId, link ?? fallbackLink, null);
            }
            await Task.Delay(PollDelay(i), ct);
        }
        return new SentPost(true, videoId, link ?? fallbackLink, null, Note: "Facebook is still preparing the video. It will appear on your Page in a few minutes.");
    }

    /// <summary>"ready", "error" or "working", from a video's status (its overall word, or any failed phase).</summary>
    private static (string State, string? Error) FacebookVideoState(JsonElement body)
    {
        if (!body.TryGetProperty("status", out var s) || s.ValueKind != JsonValueKind.Object) return ("working", null);
        foreach (var phase in new[] { "uploading_phase", "processing_phase", "publishing_phase" })
            if (s.TryGetProperty(phase, out var p) && p.ValueKind == JsonValueKind.Object && p.TryGetProperty("status", out var st) && st.GetString() == "error")
                return ("error", p.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var m) ? m.GetString() : phase);
        var word = s.TryGetProperty("video_status", out var v) ? v.GetString() : null;
        return word switch { "ready" => ("ready", null), "error" or "expired" => ("error", word), _ => ("working", null) };
    }

    private static SentPost FacebookSent(GraphResult res)
    {
        if (!res.Ok) return new SentPost(false, null, null, res.Error, res.MaybeSent);
        // A photo answers with its own ID and the ID of the post it made; the post's is the one to keep.
        var id = res.Text("post_id") ?? res.Text("id");
        return new SentPost(true, id, id is null ? null : $"https://www.facebook.com/{id}", null);
    }

    // ================================================================== Instagram

    /// <summary>
    /// Posts to an Instagram professional account: one picture, a Reel, or several pictures and videos to swipe through.
    /// Instagram works in two steps: it prepares the post (a "container"), then a second call makes it public.
    /// </summary>
    public async Task<SentPost> SendToInstagramAsync(string igUserId, string token, string caption, IReadOnlyList<SendItem> items,
        IReadOnlyList<string> collaborators, bool reelOnly, SendHooks hooks, CancellationToken ct)
    {
        var account = Uri.EscapeDataString(igUserId);
        var details = new Dictionary<string, string> { ["caption"] = caption };
        if (collaborators.Count > 0) details["collaborators"] = JsonSerializer.Serialize(collaborators);

        Prepared ready;
        if (items.Count == 1 && items[0].IsVideo)
        {
            details["media_type"] = "REELS";
            details["share_to_feed"] = reelOnly ? "false" : "true";
            if (items[0].CoverUrl is { } cover) details["cover_url"] = cover;
            ready = await PrepareVideoAsync(account, token, items[0], details, hooks, 0, 100, ct);
        }
        else if (items.Count == 1)
        {
            ready = await PreparePictureAsync(account, token, items[0], details, ct);
        }
        else
        {
            var children = new List<string>();
            for (var i = 0; i < items.Count; i++)
            {
                var child = new Dictionary<string, string> { ["is_carousel_item"] = "true" };
                int from = i * 100 / items.Count, to = (i + 1) * 100 / items.Count;
                hooks.Stage("uploading", from);
                Prepared part;
                if (items[i].IsVideo)
                {
                    child["media_type"] = "VIDEO";
                    part = await PrepareVideoAsync(account, token, items[i], child, hooks, from, to, ct);
                }
                else part = await PreparePictureAsync(account, token, items[i], child, ct);
                if (part.Id is null) return SentPost.Failed($"{(items[i].IsVideo ? "The video" : "The picture")} in place {i + 1} couldn't be used. {part.Error}");
                children.Add(part.Id);
            }
            details["media_type"] = "CAROUSEL";
            details["children"] = string.Join(',', children);
            var album = await PostFormAsync($"{account}/media", token, details, ct, "Instagram");
            ready = album.Ok && album.Text("id") is { Length: > 0 } id
                ? await WaitForContainerAsync(id, token, isVideo: items.Any(i => i.IsVideo), hooks, ct)
                : new Prepared(null, album.Error);
        }

        return ready.Id is null ? SentPost.Failed(ready.Error) : await PublishContainerAsync(account, token, ready.Id, hooks, ct);
    }

    /// <summary>Publishes one story slide: a picture, or a video of up to 60 seconds.</summary>
    public async Task<SentPost> SendInstagramStoryAsync(string igUserId, string token, SendItem item, SendHooks hooks, CancellationToken ct)
    {
        var account = Uri.EscapeDataString(igUserId);
        var details = new Dictionary<string, string> { ["media_type"] = "STORIES" };
        var ready = item.IsVideo
            ? await PrepareVideoAsync(account, token, item, details, hooks, 0, 100, ct)
            : await PreparePictureAsync(account, token, item, details, ct);
        return ready.Id is null ? SentPost.Failed(ready.Error) : await PublishContainerAsync(account, token, ready.Id, hooks, ct);
    }

    /// <param name="Id">The container, ready to publish, or null with the reason in <paramref name="Error"/>.</param>
    private sealed record Prepared(string? Id, string? Error, bool CouldNotLoad = false);

    private async Task<Prepared> PreparePictureAsync(string account, string token, SendItem item, Dictionary<string, string> details, CancellationToken ct)
    {
        var form = new Dictionary<string, string>(details) { ["image_url"] = item.PublicUrl ?? "" };
        if (!string.IsNullOrWhiteSpace(item.Alt) && details.GetValueOrDefault("media_type") != "STORIES") form["alt_text"] = item.Alt;
        var made = WithDownloadHint(await PostFormAsync($"{account}/media", token, form, ct, "Instagram"));
        if (!made.Ok || made.Text("id") is not { Length: > 0 } id) return new Prepared(null, made.Error);
        return await WaitForContainerAsync(id, token, isVideo: false, SendHooks.None, ct);
    }

    /// <summary>
    /// Gets a video to Instagram. The file is sent straight from here first, which needs no public address. If Instagram
    /// doesn't allow that for this app, it is given a short-lived link to download the video from instead.
    /// </summary>
    private async Task<Prepared> PrepareVideoAsync(string account, string token, SendItem video, Dictionary<string, string> details, SendHooks hooks, int from, int to, CancellationToken ct)
    {
        string? why = null;
        if (video.Path is not null)
        {
            var form = new Dictionary<string, string>(details) { ["upload_type"] = "resumable" };
            var made = await PostFormAsync($"{account}/media", token, form, ct, "Instagram");
            if (made.Ok && made.Text("id") is { Length: > 0 } id)
            {
                await hooks.Upload(id);
                var address = TrustedUploadAddress(made.Text("uri")) ?? $"{UploadHost}/ig-api-upload/{_o.GraphApiVersion}/{id}";
                var scaled = hooks with { Stage = (stage, p) => hooks.Stage(stage, p is { } n ? from + n * (to - from) / 100 : p) };
                var sent = await UploadBytesAsync(address, token, video, scaled, ct, "Instagram");
                if (sent.Ok)
                {
                    var ready = await WaitForContainerAsync(id, token, isVideo: true, hooks, ct);
                    if (ready.Id is not null || !ready.CouldNotLoad) return ready;
                    why = ready.Error;
                }
                else why = sent.Error;
            }
            else
            {
                // Out of posts for today, blocked, signed out: asking a different way won't help.
                if (made.Unreachable || made.Code == 190 || InstagramReason(made.Subcode) is not null || made.Code is 4 or 9 or 17 or 32 or 368) return new Prepared(null, made.Error);
                why = made.Error;
            }
        }

        if (video.PublicUrl is null) return new Prepared(null, why ?? "The video couldn't be sent to Instagram. Please try again in a few minutes.");

        logger.LogInformation("Instagram didn't take the video directly, so it is given a link to download it from instead.");
        hooks.Stage("processing", null);
        var byLink = WithDownloadHint(await PostFormAsync($"{account}/media", token, new Dictionary<string, string>(details) { ["video_url"] = video.PublicUrl }, ct, "Instagram"));
        if (!byLink.Ok || byLink.Text("id") is not { Length: > 0 } linkId) return new Prepared(null, byLink.Error);
        await hooks.Upload(linkId);
        return await WaitForContainerAsync(linkId, token, isVideo: true, hooks, ct);
    }

    /// <summary>Waits until Instagram has prepared a post. Pictures take a moment; a video can take several minutes.</summary>
    private async Task<Prepared> WaitForContainerAsync(string id, string token, bool isVideo, SendHooks hooks, CancellationToken ct)
    {
        if (isVideo) hooks.Stage("processing", null);
        var until = DateTimeOffset.UtcNow + (isVideo ? TimeSpan.FromSeconds(Math.Clamp(_o.VideoWaitSeconds, 10, 3600)) : TimeSpan.FromSeconds(12));
        for (var i = 0; ; i++)
        {
            var res = await GetAsync($"{Uri.EscapeDataString(id)}?fields=status_code,status", token, ct, "Instagram");
            var code = res.Text("status_code");
            if (code is "FINISHED" or "PUBLISHED") return new Prepared(id, null);
            if (code is "ERROR" or "EXPIRED")
            {
                var text = res.Text("status") ?? "";
                logger.LogWarning("Instagram couldn't prepare a {Kind} (container {Status}): {Text}", isVideo ? "video" : "picture", code, text);
                var sub = SubcodeIn(text);
                return new Prepared(null, InstagramReason(sub) ?? (isVideo
                    ? "Instagram couldn't use this video. Export it as an MP4 (H.264 video, AAC sound) and try again."
                    : "Instagram couldn't use this picture. Try a different JPEG picture."), CouldNotLoad: sub is 2207003 or 2207052 or 2207053 or 0);
            }
            // A picture is nearly always ready at once. If Instagram won't say, publishing it tells us.
            if (!isVideo && (code is null || DateTimeOffset.UtcNow >= until)) return new Prepared(id, null);
            if (DateTimeOffset.UtcNow >= until)
                return new Prepared(null, "Instagram is taking too long to prepare this video. Nothing was posted. Please try again later.");
            await Task.Delay(isVideo ? PollDelay(i) : TimeSpan.FromSeconds(1.5), ct);
        }
    }

    private async Task<SentPost> PublishContainerAsync(string account, string token, string container, SendHooks hooks, CancellationToken ct)
    {
        hooks.Stage("publishing", null);
        await hooks.Upload(container);
        var res = await PostFormAsync($"{account}/media_publish", token, new Dictionary<string, string> { ["creation_id"] = container }, ct, "Instagram");
        if (!res.Ok) return new SentPost(false, null, null, res.Error, res.MaybeSent);
        var id = res.Text("id");
        return new SentPost(true, id, id is null ? null : await GetInstagramPermalinkAsync(id, token, ct), null);
    }

    /// <summary>The web address of a published Instagram post, or null if Meta doesn't give one. Never fails the publish.</summary>
    public async Task<string?> GetInstagramPermalinkAsync(string mediaId, string token, CancellationToken ct)
    {
        var res = await GetAsync($"{Uri.EscapeDataString(mediaId)}?fields=permalink", token, ct, "Instagram");
        return res.Text("permalink") is { } link && Uri.TryCreate(link, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? u.AbsoluteUri : null;
    }

    // ================================================================== Facebook stories

    /// <summary>Publishes one story slide on a Page.</summary>
    public async Task<SentPost> SendFacebookStoryAsync(string pageId, string token, SendItem item, SendHooks hooks, CancellationToken ct)
    {
        var page = Uri.EscapeDataString(pageId);
        GraphResult done;
        if (item.IsVideo)
        {
            var upload = await UploadFacebookVideoAsync($"{page}/video_stories", token, item, hooks, ct);
            if (upload.Error is not null) return SentPost.Failed(upload.Error);
            hooks.Stage("publishing", null);
            done = await PostFormAsync($"{page}/video_stories", token, new Dictionary<string, string> { ["video_id"] = upload.VideoId!, ["upload_phase"] = "finish" }, ct);
        }
        else
        {
            var photo = await PostPhotoAsync(page, token, item, null, published: false, ct);
            if (!photo.Ok || photo.Text("id") is not { Length: > 0 } photoId) return SentPost.Failed(photo.Error);
            hooks.Stage("publishing", null);
            done = await PostFormAsync($"{page}/photo_stories", token, new Dictionary<string, string> { ["photo_id"] = photoId }, ct);
        }
        if (!done.Ok) return new SentPost(false, null, null, done.Error, done.MaybeSent);
        return new SentPost(true, done.Text("post_id"), null, null);
    }

    // ================================================================== Picking up an interrupted publish

    /// <summary>What became of a publish that was cut off (the app was restarted), judging by the upload ID that was saved.</summary>
    public enum UploadFate { Published, Ready, NotPublished, Unknown }

    public async Task<UploadFate> FateOfUploadAsync(Models.SocialPlatform platform, string uploadId, string token, CancellationToken ct)
    {
        if (platform == Models.SocialPlatform.Instagram)
        {
            var res = await GetAsync($"{Uri.EscapeDataString(uploadId)}?fields=status_code", token, ct, "Instagram");
            if (res.Unreachable) return UploadFate.Unknown;
            return res.Text("status_code") switch
            {
                "PUBLISHED" => UploadFate.Published,
                "FINISHED" or "IN_PROGRESS" => UploadFate.Ready,
                "ERROR" or "EXPIRED" => UploadFate.NotPublished,
                _ => UploadFate.Unknown
            };
        }

        var video = await GetAsync($"{Uri.EscapeDataString(uploadId)}?fields=status,published", token, ct);
        if (!video.Ok) return video.Unreachable ? UploadFate.Unknown : UploadFate.NotPublished;
        var body = video.Body!.Value;
        if (body.TryGetProperty("published", out var p) && p.ValueKind is JsonValueKind.True or JsonValueKind.False)
            return p.ValueKind == JsonValueKind.True ? UploadFate.Published : UploadFate.NotPublished;
        return UploadFate.Unknown;
    }

    /// <summary>Finds a post among the account's newest ones by its caption, for a publish that was cut off after it went live.</summary>
    public async Task<(string? Id, string? Link)> FindInstagramPostAsync(string igUserId, string caption, string token, CancellationToken ct)
    {
        var res = await GetAsync($"{Uri.EscapeDataString(igUserId)}/media?fields=id,caption,permalink&limit=10", token, ct, "Instagram");
        if (res.Ok && res.Body!.Value.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            foreach (var m in data.EnumerateArray())
                if (m.TryGetProperty("caption", out var c) && string.Equals(c.GetString()?.Trim(), caption.Trim(), StringComparison.Ordinal))
                    return (m.TryGetProperty("id", out var i) ? AsText(i) : null, m.TryGetProperty("permalink", out var l) ? l.GetString() : null);
        return (null, null);
    }

    /// <summary>Finishes an Instagram post that was already prepared when the app was restarted.</summary>
    public async Task<SentPost> FinishInstagramAsync(string igUserId, string token, string container, SendHooks hooks, CancellationToken ct)
    {
        var ready = await WaitForContainerAsync(container, token, isVideo: true, hooks, ct);
        return ready.Id is null ? SentPost.Failed(ready.Error) : await PublishContainerAsync(Uri.EscapeDataString(igUserId), token, ready.Id, hooks, ct);
    }

    // ================================================================== After the post is live

    /// <summary>Changes the text of a live Facebook post. Reels and videos keep their text in a different place from posts.</summary>
    public Task<GraphResult> EditFacebookPostAsync(string postId, bool isVideo, string text, string token, CancellationToken ct) =>
        PostFormAsync(Uri.EscapeDataString(postId), token, new Dictionary<string, string> { [isVideo ? "description" : "message"] = text }, ct, act: Act.Change);

    /// <summary>
    /// Deletes a live post. Facebook takes the Page's token; Instagram only accepts the token of the person who manages the
    /// account, so the caller passes the right one.
    /// </summary>
    public Task<GraphResult> DeletePostAsync(Models.SocialPlatform platform, string postId, string token, CancellationToken ct) =>
        DeleteAsync(Uri.EscapeDataString(postId), token, ct, platform.ToString());

    /// <summary>Turns comments on a live Instagram post on or off.</summary>
    public Task<GraphResult> SetInstagramCommentsAsync(string mediaId, bool enabled, string token, CancellationToken ct) =>
        PostFormAsync(Uri.EscapeDataString(mediaId), token, new Dictionary<string, string> { ["comment_enabled"] = enabled ? "true" : "false" }, ct, "Instagram", Act.Change);

    // ================================================================== Uploading

    private string UploadHost => _o.UploadBaseUrl.TrimEnd('/');

    /// <summary>The upload address Meta gave, but only if it is on Meta's upload host: the account's token is sent there.</summary>
    private string? TrustedUploadAddress(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var given) && Uri.TryCreate(UploadHost, UriKind.Absolute, out var ours)
        && given.Scheme == ours.Scheme && string.Equals(given.Host, ours.Host, StringComparison.OrdinalIgnoreCase) && given.Port == ours.Port
            ? given.AbsoluteUri
            : null;

    /// <summary>Sends a video file's bytes to Meta's upload host, reporting how far it has got.</summary>
    private async Task<GraphResult> UploadBytesAsync(string address, string token, SendItem video, SendHooks hooks, CancellationToken ct, string platform)
    {
        if (video.Path is null || Open(video.Path) is not { } stream)
            return new GraphResult(false, null, "We couldn't read the video. Please upload it again.");

        var req = new HttpRequestMessage(HttpMethod.Post, address)
        {
            Content = new ProgressContent(stream, "application/octet-stream", p => hooks.Stage(p < 100 ? "uploading" : "processing", p < 100 ? p : null))
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("OAuth", token);
        req.Headers.TryAddWithoutValidation("offset", "0");
        req.Headers.TryAddWithoutValidation("file_size", stream.Length.ToString());
        return await SendAsync(req, ct, VideoUploadTimeout, platform);
    }

    private static FileStream? Open(string path)
    {
        try { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Checks quickly at first, then less and less often (every 15 seconds), so a long wait doesn't use up Meta's call allowance.</summary>
    private TimeSpan PollDelay(int attempt) =>
        TimeSpan.FromSeconds(_o.PollSeconds is > 0 and var fixedSeconds ? fixedSeconds : attempt switch { < 3 => 3, < 9 => 6, _ => 15 });

    /// <summary>Instagram puts its reason for a failure in a sentence ("... error code 2207026"). This finds the number.</summary>
    private static int SubcodeIn(string text)
    {
        var m = System.Text.RegularExpressions.Regex.Match(text, @"\b22070\d{2}\b");
        return m.Success ? int.Parse(m.Value) : 0;
    }

    /// <summary>
    /// Meta answers with error code 9004 (and subcodes 2207052 or 2207003) when Instagram couldn't download a picture or video
    /// from the address it was given. That is nearly always a tunnel that stopped or a Meta__PublicBaseUrl that's out of
    /// date. The customer gets a plain sentence (see FriendlyError); the person running the server gets the cause here.
    /// </summary>
    private GraphResult WithDownloadHint(GraphResult r)
    {
        if (!r.Ok && (r.Code == 9004 || r.Subcode is 2207052 or 2207003))
            logger.LogWarning("Instagram couldn't download a picture or video from SocialSphere's public address. Check that the tunnel is running and that Meta__PublicBaseUrl is its current address.");
        return r;
    }

    /// <summary>A file being uploaded that says how many percent have gone.</summary>
    private sealed class ProgressContent : HttpContent
    {
        private readonly Stream _file;
        private readonly Action<int> _report;

        public ProgressContent(Stream file, string contentType, Action<int> report)
        {
            _file = file;
            _report = report;
            Headers.ContentType = new MediaTypeHeaderValue(contentType);
            Headers.ContentLength = file.Length;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken ct)
        {
            var buffer = new byte[256 * 1024];
            long sent = 0;
            var last = -1;
            int n;
            while ((n = await _file.ReadAsync(buffer, ct)) > 0)
            {
                await stream.WriteAsync(buffer.AsMemory(0, n), ct);
                sent += n;
                var percent = _file.Length == 0 ? 100 : (int)(sent * 100 / _file.Length);
                if (percent != last) _report(last = percent);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _file.Length;
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _file.Dispose();
            base.Dispose(disposing);
        }
    }
}
