using Microsoft.AspNetCore.Mvc;
using SocialSphere.Api.Models;
using SocialSphere.Api.Services;
using SocialSphere.Api.Services.Plans;
using SocialSphere.Api.Services.Studio;

namespace SocialSphere.Api.Controllers;

/// <summary>
/// Comments and messages from Facebook and Instagram in one place. Nothing here is stored: each list is read from the
/// channel when it is asked for. Only "done" marks are kept.
/// </summary>
[ApiController]
[Route("api/inbox")]
public sealed class InboxController(InboxService inbox, AssistService assist, PlanService plans) : ControllerBase
{
    [HttpGet("comments")]
    public Task<InboxCommentsDto> Comments(CancellationToken ct) => inbox.CommentsAsync(ct);

    [HttpPost("comments/{platform}/{id}/reply")]
    public Task<IActionResult> Reply(SocialPlatform platform, string id, InboxAnswerRequest req, CancellationToken ct) => Try(() => inbox.ReplyAsync(platform, id, req.Text, ct));

    [HttpPut("comments/{platform}/{id}/hidden")]
    public Task<IActionResult> Hide(SocialPlatform platform, string id, InboxSwitchRequest req, CancellationToken ct) => Try(() => inbox.HideAsync(platform, id, req.On, ct));

    [HttpPut("comments/{platform}/{id}/like")]
    public Task<IActionResult> Like(SocialPlatform platform, string id, InboxSwitchRequest req, CancellationToken ct) => Try(() => inbox.LikeAsync(platform, id, req.On, ct));

    [HttpDelete("comments/{platform}/{id}")]
    public Task<IActionResult> Delete(SocialPlatform platform, string id, CancellationToken ct) => Try(() => inbox.DeleteAsync(platform, id, ct));

    [HttpGet("messages")]
    public Task<InboxConversationsDto> Conversations(CancellationToken ct) => inbox.ConversationsAsync(ct);

    [HttpGet("messages/{platform}/{id}")]
    public async Task<ActionResult<InboxThreadDto>> Thread(SocialPlatform platform, string id, CancellationToken ct)
    {
        try { return await inbox.ThreadAsync(platform, id, ct); }
        catch (ProfileService.Refused r) { return Problem(title: r.Message, statusCode: r.Status); }
    }

    [HttpPost("messages/{platform}/{id}")]
    public async Task<ActionResult<InboxThreadDto>> Answer(SocialPlatform platform, string id, InboxAnswerRequest req, CancellationToken ct)
    {
        try { return await inbox.AnswerAsync(platform, id, req.Text, ct); }
        catch (ProfileService.Refused r) { return Problem(title: r.Message, statusCode: r.Status); }
    }

    /// <summary>Marks a comment or conversation as dealt with, or takes the mark away.</summary>
    [HttpPut("done")]
    public Task<IActionResult> Done(InboxDoneRequest req, CancellationToken ct) => Try(() => inbox.MarkAsync(req, ct));

    /// <summary>Suggests answers to one comment or message. Nothing is sent to anyone but the AI, and only when this is asked for.</summary>
    [HttpPost("suggest")]
    public async Task<ActionResult<SuggestionsDto>> Suggest(ReplySuggestRequest req, CancellationToken ct)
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
        return await assist.ReplyAsync(req, ct);
    }

    private async Task<IActionResult> Try(Func<Task> work)
    {
        try { await work(); return NoContent(); }
        catch (ProfileService.Refused r) { return Problem(title: r.Message, statusCode: r.Status); }
    }
}
