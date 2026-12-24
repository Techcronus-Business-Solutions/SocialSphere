using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Models;
using SocialSphere.Api.Options;
using SocialSphere.Api.Services.Media;
using SocialSphere.Api.Services.Plans;

namespace SocialSphere.Api.Controllers;

/// <summary>
/// Picture and video uploads for posts and stories. Files are checked by their contents (not their name or declared
/// type), stored under a server-chosen name in the signed-in user's own folder, and served only back to that user.
/// Videos are played through short-lived signed links (see <see cref="MediaTicketService"/>).
/// </summary>
[ApiController]
[Route("api/media")]
public sealed class MediaController(
    MediaStore store,
    MediaUsage usage,
    MediaTicketService tickets,
    CurrentUser current,
    PlanService plans,
    IOptions<MediaOptions> options,
    TimeProvider time,
    ILogger<MediaController> logger) : ControllerBase
{
    // A little above the largest allowed image, to leave room for the multipart envelope.
    private const long RequestCeiling = MediaOptions.CeilingBytes + 512 * 1024;
    private const long VideoRequestCeiling = MediaOptions.VideoCeilingBytes + 512 * 1024;

    /// <summary>Uploads one JPEG, PNG or WebP image (multipart form field "file").</summary>
    [HttpPost]
    [RequestSizeLimit(RequestCeiling)]
    [RequestFormLimits(MultipartBodyLengthLimit = RequestCeiling, ValueCountLimit = 8)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<MediaDto>(StatusCodes.Status201Created)]
    public async Task<ActionResult<MediaDto>> Upload(IFormFile? file, CancellationToken ct)
    {
        var uid = current.Id;
        var max = options.Value.EffectiveMaxBytes;

        if (file is null || file.Length == 0)
            return Problem(title: "Choose an image file to upload.", statusCode: StatusCodes.Status400BadRequest);
        if (file.Length > max)
            return TooLarge("image", file.Length, max);

        // Read the file myself, capped, rather than trusting the length the browser declared.
        byte[] data;
        await using (var input = file.OpenReadStream())
        using (var buffer = new MemoryStream((int)Math.Min(file.Length, max)))
        {
            var chunk = new byte[81_920];
            int read;
            while ((read = await input.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + read > max) return TooLarge("image", buffer.Length + read, max);
                buffer.Write(chunk, 0, read);
            }
            data = buffer.ToArray();
        }

        var result = ImageInspector.Inspect(data);
        if (result.Info is not { } info)
            return Problem(title: result.Error, statusCode: result.UnsupportedType ? StatusCodes.Status415UnsupportedMediaType : StatusCodes.Status400BadRequest);

        // Housekeeping first: forget old uploads nobody used, then enforce the caps: the server-wide one if the
        // person running the API set Media__MaxFilesPerUser, and the user's plan.
        await SweepAsync(uid, ct);
        var stored = store.CountImages(uid);
        if (options.Value.MaxFilesPerUser is { } serverCap && stored >= Math.Max(1, serverCap))
            return Problem(title: "You have reached the upload limit. Delete some posts or images first.", statusCode: StatusCodes.Status400BadRequest);
        var room = await plans.CheckCanAddPictureAsync(stored, ct);
        if (!room.Ok) return this.PlanLimited(room);

        var name = await store.SaveAsync(uid, data, info, ct);
        var dto = new MediaDto(name, MediaStore.UrlFor(name), info.ContentType, data.Length, info.Width, info.Height);
        return Created(dto.Path, dto);
    }

    /// <summary>
    /// Uploads one MP4 or MOV video (multipart form field "file"). The file is written to disk while it is checked
    /// (it can be far too big to hold in memory) and is kept only if it really is an MP4 or MOV.
    /// </summary>
    [HttpPost("video")]
    [RequestSizeLimit(VideoRequestCeiling)]
    [RequestFormLimits(MultipartBodyLengthLimit = VideoRequestCeiling, ValueCountLimit = 8)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<MediaDto>(StatusCodes.Status201Created)]
    public async Task<ActionResult<MediaDto>> UploadVideo(IFormFile? file, CancellationToken ct)
    {
        var uid = current.Id;
        if (file is null || file.Length == 0)
            return Problem(title: "Choose an MP4 or MOV video to upload.", statusCode: StatusCodes.Status400BadRequest);

        // The plan decides how big a video may be; the server setting can only make that smaller.
        var plan = await plans.PlanAsync(ct);
        var max = Math.Min(options.Value.EffectiveMaxVideoBytes, plan.Limits.MaxVideoMb * 1_048_576L);
        if (file.Length > max)
            return await TooLargeVideoAsync(file.Length, max, ct);

        await SweepAsync(uid, ct);
        var stored = store.CountVideos(uid);
        var room = await plans.CheckCanAddVideoAsync(stored, ct);
        if (!room.Ok) return this.PlanLimited(room);

        var temp = store.NewTempPath(uid);
        try
        {
            long total = 0;
            await using (var input = file.OpenReadStream())
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81_920, useAsync: true))
            {
                var chunk = new byte[81_920];
                int read;
                while ((read = await input.ReadAsync(chunk, ct)) > 0)
                {
                    total += read;
                    if (total > max) return await TooLargeVideoAsync(total, max, ct);
                    await output.WriteAsync(chunk.AsMemory(0, read), ct);
                }
            }

            VideoInspectResult result;
            await using (var check = new FileStream(temp, FileMode.Open, FileAccess.Read, FileShare.Read))
                result = VideoInspector.Inspect(check);
            if (result.Info is not { } info)
                return Problem(title: result.Error, statusCode: result.UnsupportedType ? StatusCodes.Status415UnsupportedMediaType : StatusCodes.Status400BadRequest);

            var name = store.CommitTemp(uid, temp, info.Extension);
            var dto = new MediaDto(name, MediaStore.UrlFor(name), info.ContentType, total, info.Width, info.Height,
                Kind: "video", DurationSeconds: info.DurationSeconds is { } d ? Math.Round(d, 2) : null, Warnings: result.Warnings);
            return Created(dto.Path, dto);
        }
        finally
        {
            store.DiscardTemp(temp);     // nothing is left behind if the file was refused or the upload stopped (a no-op once it was renamed)
        }
    }

    /// <summary>Returns the file. Only its owner can fetch it; anyone else gets the same "not found" as for a missing file.</summary>
    [HttpGet("{name}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult Get(string name)
    {
        if (!MediaStore.IsValidName(name) || !store.Exists(current.Id, name)) return NotFoundMedia();

        // The file type comes from the (validated) extension the server chose, and the browser is told not to guess otherwise.
        SafeHeaders();
        Response.Headers["Cache-Control"] = "private, max-age=3600";
        return PhysicalFile(store.PathFor(current.Id, name), MediaStore.ContentTypeFor(name), enableRangeProcessing: true);
    }

    /// <summary>A short-lived link for playing one of the user's videos in a video player (which cannot send the sign-in token).</summary>
    [HttpPost("{name}/ticket")]
    [ProducesResponseType<MediaTicketDto>(StatusCodes.Status200OK)]
    public ActionResult<MediaTicketDto> Ticket(string name)
    {
        if (!MediaStore.IsVideoName(name) || !store.Exists(current.Id, name)) return NotFoundMedia();
        var (ticket, expires) = tickets.Issue(current.Id, name);
        return new MediaTicketDto($"/api/media/play/{ticket}", expires);
    }

    /// <summary>
    /// Plays a video from a ticket (see <see cref="MediaTicketService"/>). No sign-in token is needed because the
    /// ticket itself proves who it was issued to, for which file, and until when. Seeking works (range requests).
    /// </summary>
    [AllowAnonymous]
    [HttpGet("play/{ticket}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult Play(string ticket)
    {
        if (tickets.Verify(ticket) is not { } who || !MediaStore.IsVideoName(who.Name) || !store.Exists(who.UserId, who.Name))
            return NotFoundMedia();

        SafeHeaders();
        Response.Headers["Cache-Control"] = "private, max-age=900";
        return PhysicalFile(store.PathFor(who.UserId, who.Name), MediaStore.ContentTypeFor(who.Name), enableRangeProcessing: true);
    }

    /// <summary>
    /// Serves one picture to Instagram's servers, from the short-lived public link made for a live Instagram post (see
    /// <see cref="PublicImageLinks"/>). No sign-in token is possible there, so the signed link itself proves which picture
    /// it is for and until when. Only pictures are served here (videos have their own link below), never anything else in the folder.
    /// </summary>
    [AllowAnonymous]
    [AcceptVerbs("GET", "HEAD", Route = "public/{ticket}/{fileName}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult PublicImage(string ticket, string fileName)
    {
        if (tickets.VerifyImageLink(ticket) is not { } who || !MediaStore.IsImageName(who.Name) || !store.Exists(who.UserId, who.Name))
            return NotFoundMedia();

        SafeHeaders();
        Response.Headers["Cache-Control"] = "private, max-age=600";
        return PhysicalFile(store.PathFor(who.UserId, who.Name), MediaStore.ContentTypeFor(who.Name), enableRangeProcessing: true);
    }

    /// <summary>Serves one video to Instagram's servers from its short-lived public link, used only when Instagram won't take the file directly.</summary>
    [AllowAnonymous]
    [AcceptVerbs("GET", "HEAD", Route = "public-video/{ticket}/{fileName}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult PublicVideo(string ticket, string fileName)
    {
        if (tickets.VerifyVideoLink(ticket) is not { } who || !MediaStore.IsVideoName(who.Name) || !store.Exists(who.UserId, who.Name))
            return NotFoundMedia();

        SafeHeaders();
        Response.Headers["Cache-Control"] = "private, max-age=600";
        return PhysicalFile(store.PathFor(who.UserId, who.Name), MediaStore.ContentTypeFor(who.Name), enableRangeProcessing: true);
    }

    /// <summary>Deletes an uploaded file that no post or story uses (for example one the user picked and then removed before saving).</summary>
    [HttpDelete("{name}")]
    public async Task<IActionResult> Delete(string name, CancellationToken ct)
    {
        var uid = current.Id;
        if (!MediaStore.IsValidName(name) || !store.Exists(uid, name)) return NotFoundMedia();

        if (await usage.UsedByAsync(uid, name, ct) is { } user)
        {
            var what = MediaStore.IsVideoName(name) ? "video" : "image";
            return Problem(title: $"That {what} is used by {user}. Remove it from there first.", statusCode: StatusCodes.Status409Conflict);
        }

        store.TryDelete(uid, name);
        return NoContent();
    }

    private void SafeHeaders()
    {
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
    }

    private ObjectResult NotFoundMedia() => Problem(title: "That file doesn't exist.", statusCode: StatusCodes.Status404NotFound);

    private ObjectResult TooLarge(string what, long size, long max) =>
        Problem(title: $"That {what} is {size / 1_048_576.0:0.#} MB. The limit is {max / 1_048_576.0:0.#} MB.", statusCode: StatusCodes.Status413PayloadTooLarge);

    /// <summary>
    /// A video over the allowed size. When the limit is the plan's (not the server's), this is a plan limit and says which plan
    /// would allow more, like every other plan limit.
    /// </summary>
    private async Task<ActionResult> TooLargeVideoAsync(long size, long max, CancellationToken ct)
    {
        var check = await plans.CheckVideoSizeAsync(size, options.Value.EffectiveMaxVideoBytes, ct);
        return check.Ok ? TooLarge("video", size, max) : this.PlanLimited(check);
    }

    private async Task SweepAsync(Guid uid, CancellationToken ct)
    {
        try
        {
            var used = await usage.UsedNamesAsync(uid, ct);
            var olderThan = TimeSpan.FromHours(Math.Max(1, options.Value.UnusedHours));
            var removed = store.Sweep(uid, used, olderThan, time.GetUtcNow().UtcDateTime);
            if (removed > 0) logger.LogInformation("Removed {Count} unused uploaded file(s).", removed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not clean up unused uploads: {Reason}", ex.Message);
        }
    }
}
