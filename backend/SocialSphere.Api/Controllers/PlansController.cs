using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Models;
using SocialSphere.Api.Persistence;
using SocialSphere.Api.Services.Plans;

namespace SocialSphere.Api.Controllers;

/// <summary>
/// The three plans, and the signed-in user's own plan with their usage. Changing a plan here is simulated: no payment
/// is taken and no card is collected. The limits themselves are applied by the endpoints they belong to.
/// </summary>
[ApiController]
[Route("api")]
public sealed class PlansController(AppDbContext db, CurrentUser current, PlanService plans, TimeProvider time, ILogger<PlansController> logger) : ControllerBase
{
    private const string DemoLocked = "The shared demo account always has the Organization plan so every feature can be shown. Create your own account to try the other plans.";

    /// <summary>The plans with their prices and limits. Public, so the register page can show them before anyone signs in.</summary>
    [AllowAnonymous]
    [HttpGet("plans")]
    public IReadOnlyList<PlanDto> List() => PlanCatalog.All.Select(PlanDto.From).ToList();

    /// <summary>The signed-in user's plan and how much of each limit they have used.</summary>
    [HttpGet("plan")]
    public async Task<ActionResult<PlanStatusDto>> Get(CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == current.Id, ct);
        return user is null ? Unauthorized() : await StatusAsync(user, ct);
    }

    /// <summary>Moves the user to another plan (simulated billing). Existing content is always kept; limits apply to new content.</summary>
    [HttpPut("plan")]
    public async Task<ActionResult<PlanStatusDto>> Change(ChangePlanRequest req, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == current.Id, ct);
        if (user is null) return Unauthorized();
        if (user.IsDemo) return Problem(title: DemoLocked, statusCode: StatusCodes.Status403Forbidden);

        var tier = req.Plan!.Value;
        if (!PlanCatalog.IsKnown(tier))
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { ["plan"] = ["Choose one of the plans."] }));
        if (tier == user.Plan)
            return Problem(title: $"You're already on the {PlanCatalog.For(tier).Name} plan.", statusCode: StatusCodes.Status409Conflict);
        if (tier != PlanTier.Demo && !req.AcknowledgeSimulatedBilling)
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]>
                { ["acknowledgeSimulatedBilling"] = ["Please confirm you understand that billing is in preview and nothing is charged yet."] }));

        user.Plan = tier;
        user.PlanChangedAtUtc = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        plans.Forget();

        logger.LogInformation("A user moved to the {Plan} plan.", tier);
        return await StatusAsync(user, ct);
    }

    private async Task<PlanStatusDto> StatusAsync(User user, CancellationToken ct)
    {
        var usage = await plans.UsageAsync(ct);
        return new PlanStatusDto(
            PlanDto.From(PlanCatalog.For(user.Plan)),
            usage.Select(u => new UsageItemDto(u.Key, u.Label, u.Used, u.Limit)).ToList(),
            user.PlanChangedAtUtc is { } at ? new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)) : null,
            !user.IsDemo,
            user.IsDemo ? DemoLocked : null);
    }
}
