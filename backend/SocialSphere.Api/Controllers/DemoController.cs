using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Options;
using SocialSphere.Api.Persistence;

namespace SocialSphere.Api.Controllers;

/// <summary>Rehearsal helpers for the seeded demo workspace.</summary>
[ApiController]
[Route("api/demo")]
public sealed class DemoController(AppDbContext db, CurrentUser current, DemoDataService demoData, IOptions<DemoOptions> demo) : ControllerBase
{
    /// <summary>Puts the demo campaigns, posts, analytics and publish log back to their original sample state.</summary>
    [HttpPost("reset")]
    public async Task<IActionResult> Reset(CancellationToken ct)
    {
        if (!demo.Value.Enabled)
            return Problem(title: "Demo tools are turned off.", statusCode: StatusCodes.Status404NotFound);

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == current.Id, ct);
        if (user is null) return Unauthorized();
        if (!user.IsDemo)
            return Problem(title: "Only the demo account can be reset.", statusCode: StatusCodes.Status403Forbidden);

        await demoData.ResetContentAsync(user.Id, ct);
        return NoContent();
    }
}
