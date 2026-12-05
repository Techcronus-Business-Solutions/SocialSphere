using Microsoft.AspNetCore.Mvc;

namespace SocialSphere.Api.Services.Plans;

public static class PlanProblems
{
    /// <summary>
    /// The 403 answer for something the user's plan doesn't allow. The title is a sentence for the person to read; the
    /// extra fields (<c>code</c> = "plan_limit", <c>limit</c>, <c>plan</c>, <c>upgradeTo</c>) are for the app.
    /// </summary>
    public static ObjectResult PlanLimited(this ControllerBase controller, PlanCheck check)
    {
        var problem = controller.ProblemDetailsFactory.CreateProblemDetails(
            controller.HttpContext, statusCode: StatusCodes.Status403Forbidden, title: check.Message);
        problem.Extensions["code"] = "plan_limit";
        problem.Extensions["limit"] = check.Limit;
        problem.Extensions["plan"] = check.Plan.ToString();
        if (check.UpgradeTo is { } up) problem.Extensions["upgradeTo"] = up.ToString();
        return new ObjectResult(problem) { StatusCode = StatusCodes.Status403Forbidden, ContentTypes = { "application/problem+json" } };
    }
}
