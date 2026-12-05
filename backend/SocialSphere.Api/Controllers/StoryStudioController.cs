using Microsoft.AspNetCore.Mvc;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Models;
using SocialSphere.Api.Persistence;
using SocialSphere.Api.Services.Media;
using SocialSphere.Api.Services.Plans;
using SocialSphere.Api.Services.Stories;

namespace SocialSphere.Api.Controllers;

/// <summary>
/// The AI story writer: writes a whole story from a brief, and changes one by following what the person types in the
/// chat. Nothing here is saved; saving a story is a separate call. OpenAI is called only from here.
/// </summary>
[ApiController]
[Route("api/studio/story")]
public sealed class StoryStudioController(StoryAiService writer, PlanService plans, CurrentUser current, MediaStore media) : ControllerBase
{
    /// <summary>Writes a multi-slide story for a topic and audience.</summary>
    [HttpPost("generate")]
    public async Task<ActionResult<StoryResultDto>> Generate(StoryGenerateRequest req, CancellationToken ct)
    {
        if (req.Link is not null && !string.IsNullOrWhiteSpace(req.Link) && !StoryValidator.IsHttpUrl(req.Link.Trim()))
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { ["link"] = ["Enter a web address that starts with http:// or https://."] }));

        var slides = await plans.CheckSlideCountAsync(req.Slides, ct);
        if (!slides.Ok) return this.PlanLimited(slides);
        if (await Throttled(ct) is { } refused) return refused;

        return await writer.GenerateAsync(req, ct);
    }

    /// <summary>Changes the story as the person asked in the chat ("make slide 2 funnier", "add a poll to slide 3").</summary>
    [HttpPost("refine")]
    public async Task<ActionResult<StoryRefineResultDto>> Refine(StoryRefineRequest req, CancellationToken ct)
    {
        if (req.Link is not null && !string.IsNullOrWhiteSpace(req.Link) && !StoryValidator.IsHttpUrl(req.Link.Trim()))
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { ["link"] = ["Enter a web address that starts with http:// or https://."] }));
        if (string.IsNullOrWhiteSpace(req.Instruction) || req.Instruction.Trim().Length < 2)
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { ["instruction"] = ["Tell me what to change."] }));

        // The story comes from the browser, so it is rebuilt by the same checks as a save before the writer sees it.
        var check = StoryValidator.Check(req.Slides, current.Id, media);
        if (!check.Ok) return ValidationProblem(new ValidationProblemDetails(check.Errors));

        var plan = await plans.PlanAsync(ct);
        var max = Math.Max(plan.Limits.SlidesPerStory, check.Slides.Count);   // a story already over the plan's size may stay as long as it is
        if (await Throttled(ct) is { } refused) return refused;

        return await writer.RefineAsync(req, check.Slides, max, ct);
    }

    /// <summary>Counts an AI request against the user's allowance (only when OpenAI is actually going to be used).</summary>
    private async Task<ObjectResult?> Throttled(CancellationToken ct)
    {
        if (!writer.UsesOpenAi) return null;
        var (wait, message) = await plans.TryUseAiAsync(ct);
        if (wait == 0) return null;
        Response.Headers.RetryAfter = wait.ToString();
        return Problem(title: message, statusCode: StatusCodes.Status429TooManyRequests);
    }
}
