using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Models;
using SocialSphere.Api.Persistence;
using SocialSphere.Api.Services;

namespace SocialSphere.Api.Controllers;

/// <summary>
/// "Publish now" for a saved post. Whether it goes to the real account or is only simulated is decided on the server
/// (verified account, permissions, the live switch, the plan and whether the text is demo content), never by the browser.
/// </summary>
[ApiController]
[Route("api/posts")]
public sealed class PostPublishController(PostPublisher publisher, PublishJobs jobs, LivePostService live, AppDbContext db, CurrentUser current) : ControllerBase
{
    [HttpPost("{id:guid}/publish")]
    public async Task<ActionResult<PostPublishDto>> Publish(Guid id, [FromBody] PublishNowRequest? body, CancellationToken ct)
    {
        var outcome = await publisher.PublishNowAsync(id, ct, confirmDemoText: body?.ConfirmDemoText == true);
        switch (outcome.Status)
        {
            case PublishPostStatus.Done:
                return new PostPublishDto(outcome.Post!, outcome.Result!);
            case PublishPostStatus.Started:
                return Accepted(new PostPublishDto(outcome.Post!, null, jobs.ProgressOf(id)));
            case PublishPostStatus.AlreadyPublished:
                return Problem(title: "This post is already published. Duplicate it to start a new draft.", statusCode: StatusCodes.Status409Conflict);
            case PublishPostStatus.Busy:
                return Problem(title: "This post is being published right now. Check the Publish log in a moment.", statusCode: StatusCodes.Status409Conflict);
            case PublishPostStatus.Invalid:
                return ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(e => e.Key, e => e.Value)));
            default:
                return Problem(title: "That post doesn't exist.", statusCode: StatusCodes.Status404NotFound);
        }
    }

    /// <summary>
    /// How a post that is being sent is getting on. While it runs there is a progress; once it is finished there is a result
    /// (the newest line of the publish log for this post).
    /// </summary>
    [HttpGet("{id:guid}/publish")]
    public async Task<ActionResult<PostPublishDto>> Progress(Guid id, CancellationToken ct)
    {
        var uid = current.Id;
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == id && p.UserId == uid, ct);
        if (post is null) return Problem(title: "That post doesn't exist.", statusCode: StatusCodes.Status404NotFound);
        if (post.Status == PostStatus.Publishing)
            return new PostPublishDto(PostsController.ToDto(post, NoNames), null, jobs.ProgressOf(id));

        var last = await db.PublishRecords.Where(r => r.UserId == uid && r.PostId == id).OrderByDescending(r => r.CreatedAtUtc).FirstOrDefaultAsync(ct);
        var result = last is null ? null : PublishLog.ToDto(last);
        if (result is { Success: true } && post.Permalink is not null) result = result with { PermalinkHint = post.Permalink };
        return new PostPublishDto(PostsController.ToDto(post, NoNames), result);
    }

    // ---------- after the post is live ----------

    /// <summary>Changes the text of a live Facebook post.</summary>
    [HttpPut("{id:guid}/live")]
    public async Task<ActionResult<PostDto>> Edit(Guid id, LivePostEditRequest req, CancellationToken ct) => Answer(await live.EditAsync(id, req, ct));

    /// <summary>Deletes a live post from Facebook or Instagram. With reopen=true it becomes a draft again, to change and publish once more.</summary>
    [HttpDelete("{id:guid}/live")]
    public async Task<ActionResult<PostDto>> Remove(Guid id, [FromQuery] bool reopen, CancellationToken ct) => Answer(await live.DeleteAsync(id, reopen, ct));

    /// <summary>Turns comments on a live Instagram post on or off.</summary>
    [HttpPut("{id:guid}/live/comments")]
    public async Task<ActionResult<PostDto>> Comments(Guid id, CommentsSwitchRequest req, CancellationToken ct) => Answer(await live.SwitchCommentsAsync(id, req.On, ct));

    private ActionResult<PostDto> Answer(LiveChange change) =>
        change.Ok ? PostsController.ToDto(change.Post!, NoNames) : Problem(title: change.Error, statusCode: change.Status);

    private static readonly Dictionary<Guid, string> NoNames = [];
}
