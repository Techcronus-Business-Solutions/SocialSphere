using Microsoft.AspNetCore.Mvc;
using SocialSphere.Api.Models;
using SocialSphere.Api.Services;
using SocialSphere.Api.Services.Plans;
using SocialSphere.Api.Services.Studio;

namespace SocialSphere.Api.Controllers;

public sealed class SettingRequest
{
    public string? Value { get; set; }
}

/// <summary>
/// The connected accounts' own profiles: a Facebook Page's details, pictures and settings (read and changed here), and an
/// Instagram profile (read here, changed by the person in Instagram, because Instagram doesn't let any app do it).
/// </summary>
[ApiController]
[Route("api/profiles")]
public sealed class ProfilesController(ProfileService profiles, AssistService assist, PlanService plans) : ControllerBase
{
    [HttpGet("facebook")]
    public Task<FacebookProfileDto> Facebook(CancellationToken ct) => profiles.FacebookAsync(ct);

    /// <summary>Changes details of the Page. Each one is saved on its own, and the answer says which were and which weren't.</summary>
    [HttpPut("facebook")]
    public Task<ActionResult<SaveProfileResultDto>> SaveFacebook(SaveProfileRequest req, CancellationToken ct) => Try(async () =>
    {
        if (req.Changes.Count == 0) throw new ProfileService.Refused("There is nothing to change.", 400);
        var (saved, failed) = await profiles.SaveDetailsAsync(req.Changes, ct);
        return new SaveProfileResultDto(saved, failed, await profiles.FacebookAsync(ct));
    });

    [HttpPut("facebook/settings/{key}")]
    public Task<ActionResult<FacebookProfileDto>> SaveSetting(string key, SettingRequest req, CancellationToken ct) => Try(async () =>
    {
        await profiles.SaveSettingAsync(key, req.Value, ct);
        return await profiles.FacebookAsync(ct);
    });

    [HttpPut("facebook/picture")]
    public Task<ActionResult<FacebookProfileDto>> SetPicture(ProfilePictureRequest req, CancellationToken ct) => Try(async () =>
    {
        await profiles.SetPictureAsync(req.ImageName, ct);
        return await profiles.FacebookAsync(ct);
    });

    [HttpPut("facebook/cover")]
    public Task<ActionResult<FacebookProfileDto>> SetCover(ProfilePictureRequest req, CancellationToken ct) => Try(async () =>
    {
        await profiles.SetCoverAsync(req.ImageName, ct);
        return await profiles.FacebookAsync(ct);
    });

    /// <summary>Puts back what was there before one of the changes in the history.</summary>
    [HttpPost("facebook/history/{id:guid}/undo")]
    public Task<ActionResult<FacebookProfileDto>> Undo(Guid id, CancellationToken ct) => Try(async () =>
    {
        await profiles.UndoAsync(id, ct);
        return await profiles.FacebookAsync(ct);
    });

    [HttpGet("instagram")]
    public Task<InstagramProfileDto> Instagram(CancellationToken ct) => profiles.InstagramAsync(ct);

    /// <summary>Keeps the text the person is about to paste into Instagram, so the page can tell them when it is live.</summary>
    [HttpPut("instagram/plan")]
    public Task<ActionResult<InstagramProfileDto>> SavePlan(InstagramPlanRequest req, CancellationToken ct) => Try(async () =>
    {
        await profiles.SavePlanAsync(req, ct);
        return await profiles.InstagramAsync(ct);
    });

    [HttpDelete("instagram/plan")]
    public Task<ActionResult<InstagramProfileDto>> ClearPlan(CancellationToken ct) => Try(async () =>
    {
        await profiles.ClearPlanAsync(ct);
        return await profiles.InstagramAsync(ct);
    });

    /// <summary>The account's newest posts with their comment switches.</summary>
    [HttpGet("instagram/posts")]
    public Task<ActionResult<IReadOnlyList<InstagramPostSwitchDto>>> InstagramPosts(CancellationToken ct) => Try(() => profiles.InstagramPostsAsync(ct));

    [HttpPut("instagram/posts/{id}/comments")]
    public Task<ActionResult<IReadOnlyList<InstagramPostSwitchDto>>> SwitchComments(string id, CommentsSwitchRequest req, CancellationToken ct) => Try(async () =>
    {
        await profiles.SwitchCommentsAsync(id, req.On, ct);
        return await profiles.InstagramPostsAsync(ct);
    });

    /// <summary>The profile picture ("picture") or, for Facebook, the cover ("cover").</summary>
    [HttpGet("{platform}/image/{kind}")]
    public async Task<IActionResult> Image(SocialPlatform platform, string kind, CancellationToken ct)
    {
        if (kind is not ("picture" or "cover") || await profiles.ImageAsync(platform, kind, ct) is not { } image)
            return Problem(title: "There is no picture to show.", statusCode: StatusCodes.Status404NotFound);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        Response.Headers.CacheControl = "private, max-age=300";
        return File(image.Bytes, image.ContentType);
    }

    /// <summary>Writes a few versions of a bio or description to choose from. Nothing is changed anywhere.</summary>
    [HttpPost("suggest")]
    public async Task<ActionResult<SuggestionsDto>> Suggest(ProfileSuggestRequest req, CancellationToken ct)
    {
        if (assist.UsesOpenAi)
        {
            var (wait, message) = await plans.TryUseAiAsync(ct);
            if (wait > 0)
            {
                Response.Headers.RetryAfter = wait.ToString();
                return Problem(title: message, statusCode: StatusCodes.Status429TooManyRequests);
            }
        }
        return await assist.ProfileAsync(req, ct);
    }

    private async Task<ActionResult<T>> Try<T>(Func<Task<T>> work)
    {
        try { return await work(); }
        catch (ProfileService.Refused r) { return Problem(title: r.Message, statusCode: r.Status); }
    }
}
