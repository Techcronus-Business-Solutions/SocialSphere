using Microsoft.AspNetCore.Mvc;
using SocialSphere.Api.Models;
using SocialSphere.Api.Services.Analytics;
using SocialSphere.Api.Services.Plans;

namespace SocialSphere.Api.Controllers;

/// <summary>The AI Growth Advisor: advice built from the signed-in user's own analytics and calendar. Nothing here is saved.</summary>
[ApiController]
[Route("api/advisor")]
public sealed class AdvisorController(AdvisorService advisor, PlanService plans) : ControllerBase
{
    /// <summary>
    /// Calculates the facts, then writes recommendations with OpenAI when it is configured, or with the built-in analysis.
    /// The result says which one wrote it. <c>days</c> is 14 or 30 (default 30).
    /// </summary>
    [HttpPost("generate")]
    public async Task<ActionResult<AdvisorResultDto>> Generate(AdvisorRequest? req, CancellationToken ct)
    {
        var days = req?.Days ?? 30;
        if (!AdvisorService.AllowedDays.Contains(days))
            return Problem(title: "Choose 14 or 30 days.", statusCode: StatusCodes.Status400BadRequest);

        if (advisor.UsesOpenAi)
        {
            var (wait, message) = await plans.TryUseAiAsync(ct);
            if (wait > 0)
            {
                Response.Headers.RetryAfter = wait.ToString();
                return Problem(title: message, statusCode: StatusCodes.Status429TooManyRequests);
            }
        }

        return await advisor.GenerateAsync(days, ct) is { } result ? result : Unauthorized();
    }
}
