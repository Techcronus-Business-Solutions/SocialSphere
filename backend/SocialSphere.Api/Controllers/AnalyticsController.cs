using Microsoft.AspNetCore.Mvc;
using SocialSphere.Api.Models;
using SocialSphere.Api.Services.Analytics;

namespace SocialSphere.Api.Controllers;

/// <summary>Read-only analytics for the signed-in user. Seeded sample figures are flagged so the UI can label them.</summary>
[ApiController]
[Route("api/analytics")]
public sealed class AnalyticsController(AnalyticsService analytics) : ControllerBase
{
    /// <summary>
    /// Totals, the change against the previous period, daily points, a platform split, average reach by day of the week and
    /// the best posts. <c>days</c> is 7, 14 or 30. <c>platform</c> (Instagram or Facebook) narrows everything to one platform.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<AnalyticsDto>> Get([FromQuery] int days = 30, [FromQuery] SocialPlatform? platform = null, CancellationToken ct = default)
    {
        if (!AnalyticsService.AllowedDays.Contains(days))
            return Problem(title: "Choose 7, 14 or 30 days.", statusCode: StatusCodes.Status400BadRequest);

        return await analytics.GetAsync(days, platform, ct) is { } result ? result : Unauthorized();
    }
}
