using Microsoft.AspNetCore.Mvc;
using SocialSphere.Api.Models;
using SocialSphere.Api.Services;

namespace SocialSphere.Api.Controllers;

/// <summary>
/// "Publish now" for a saved post. Whether it goes to the real account or is only simulated is decided on the server
/// (verified account, permissions, the live switch, the plan and whether the text is demo content), never by the browser.
/// </summary>
[ApiController]
[Route("api/posts")]
public sealed class PostPublishController(PostPublisher publisher) : ControllerBase
{
    [HttpPost("{id:guid}/publish")]
    public async Task<ActionResult<PostPublishDto>> Publish(Guid id, [FromBody] PublishNowRequest? body, CancellationToken ct)
    {
        var outcome = await publisher.PublishNowAsync(id, ct, confirmDemoText: body?.ConfirmDemoText == true);
        switch (outcome.Status)
        {
            case PublishPostStatus.Done:
                return new PostPublishDto(outcome.Post!, outcome.Result!);
            case PublishPostStatus.AlreadyPublished:
                return Problem(title: "This post is already published. Duplicate it to start a new draft.", statusCode: StatusCodes.Status409Conflict);
            case PublishPostStatus.Busy:
                return Problem(title: "This post is being published right now. Check Publish history in a moment.", statusCode: StatusCodes.Status409Conflict);
            case PublishPostStatus.Invalid:
                return ValidationProblem(new ValidationProblemDetails(outcome.Errors!.ToDictionary(e => e.Key, e => e.Value)));
            default:
                return Problem(title: "That post doesn't exist.", statusCode: StatusCodes.Status404NotFound);
        }
    }
}
