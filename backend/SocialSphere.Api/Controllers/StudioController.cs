using Microsoft.AspNetCore.Mvc;
using SocialSphere.Api.Models;
using SocialSphere.Api.Services.Plans;
using SocialSphere.Api.Services.Studio;

namespace SocialSphere.Api.Controllers;

/// <summary>The AI Content Studio: ideas for posts, and rewrites of an idea. Nothing here is saved; saving is a draft post.</summary>
[ApiController]
[Route("api/studio")]
public sealed class StudioController(StudioService studio, PlanService plans) : ControllerBase
{
    /// <summary>Whether OpenAI is configured. Never includes the key.</summary>
    [HttpGet("status")]
    public StudioStatusDto Status() => studio.Status();

    /// <summary>Writes several different post ideas for a topic and audience.</summary>
    [HttpPost("generate")]
    public async Task<ActionResult<StudioResultDto>> Generate(StudioGenerateRequest req, CancellationToken ct)
    {
        if (await Refused(req, ct) is { } refused) return refused;
        return await studio.GenerateAsync(req, ct);
    }

    /// <summary>Rewrites one idea: a different angle, shorter, or in another tone.</summary>
    [HttpPost("variations")]
    public async Task<ActionResult<StudioResultDto>> Variations(StudioVariationRequest req, CancellationToken ct)
    {
        if (await Refused(req, ct) is { } refused) return refused;
        return await studio.VariationsAsync(req, ct);
    }

    /// <summary>Stops a request the user's plan doesn't allow: too many ideas at once, or too many AI requests lately.</summary>
    private async Task<ObjectResult?> Refused(StudioGenerateRequest req, CancellationToken ct)
    {
        var ideas = await plans.CheckIdeaCountAsync(req.Count, ct);
        if (!ideas.Ok) return this.PlanLimited(ideas);

        if (!studio.UsesOpenAi) return null;
        var (wait, message) = await plans.TryUseAiAsync(ct);
        if (wait == 0) return null;
        Response.Headers.RetryAfter = wait.ToString();
        return Problem(title: message, statusCode: StatusCodes.Status429TooManyRequests);
    }
}
