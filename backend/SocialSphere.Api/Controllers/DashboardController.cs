using Microsoft.AspNetCore.Mvc;
using SocialSphere.Api.Models;
using SocialSphere.Api.Services;

namespace SocialSphere.Api.Controllers;

[ApiController]
[Route("api/dashboard")]
public sealed class DashboardController(DashboardService dashboard) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<DashboardDto>> Get(CancellationToken ct) =>
        await dashboard.BuildAsync(ct) is { } result ? result : Unauthorized();
}
