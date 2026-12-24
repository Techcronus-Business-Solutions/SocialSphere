using Microsoft.AspNetCore.Mvc;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Models;
using SocialSphere.Api.Services.Analytics;

namespace SocialSphere.Api.Controllers;

/// <summary>Analytics for the signed-in user: real numbers from the connected accounts, or seeded sample figures flagged so the UI can label them.</summary>
[ApiController]
[Route("api/analytics")]
public sealed class AnalyticsController(AnalyticsService analytics, StatsSync stats, StatsJobs jobs, CurrentUser current) : ControllerBase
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

    /// <summary>
    /// "Update now": fetches the newest numbers in the background. Ask <c>GET /api/analytics</c> until it no longer says
    /// "updating". Answers 200 instead of 202 when they were fetched moments ago.
    /// </summary>
    [HttpPost("update")]
    public async Task<ActionResult<IReadOnlyList<StatsChannelDto>>> Update(CancellationToken ct)
    {
        var channels = await stats.ChannelsAsync(ct);
        if (!channels.Any(c => c.On))
            return Problem(title: "Connect Facebook or Instagram and turn on Statistics first.", statusCode: StatusCodes.Status409Conflict);
        return jobs.Start(current.Id) ? Accepted(channels) : Ok(channels);
    }

    /// <summary>The picture of a post that is on Facebook or Instagram.</summary>
    [HttpGet("posts/{id:guid}/picture")]
    public async Task<IActionResult> Picture(Guid id, CancellationToken ct)
    {
        if (await stats.PictureAsync(id, ct) is not { } picture) return NotFound();
        Response.Headers.CacheControl = "private, max-age=3600";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(picture.Bytes, picture.ContentType);
    }
}
