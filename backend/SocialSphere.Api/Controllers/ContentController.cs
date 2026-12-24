using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Models;
using SocialSphere.Api.Options;
using SocialSphere.Api.Services;

namespace SocialSphere.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class ContentController(
    PublishingService publisher,
    PublishLog log,
    IOptions<MetaOptions> meta,
    IOptions<PublishingOptions> publishing,
    IWebHostEnvironment env) : ControllerBase
{
    private const int ServerVersion = 1;

    [HttpPost("publish")]
    public async Task<ActionResult<PublishResultDto>> Publish(PublishRequest req, CancellationToken ct)
    {
        var errors = PlatformRules.ValidateText(req.Platform, req.Text);
        if (errors.Count > 0)
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { ["text"] = [.. errors] }));

        return await publisher.PublishAsync(req, ct);
    }

    [HttpGet("publish/history")]
    public Task<IReadOnlyList<PublishResultDto>> History(CancellationToken ct) => log.RecentAsync(100, ct);

    [HttpGet("system/status")]
    public SystemStatusDto System() =>
        new(meta.Value.LivePublishingEnabled, meta.Value.GraphApiVersion, meta.Value.HasAppCredentials, env.EnvironmentName,
            publishing.Value.BackgroundEnabled, publishing.Value.EffectivePollSeconds, meta.Value.EffectivePublicBaseUrl is not null, !string.IsNullOrWhiteSpace(meta.Value.LoginConfigId), ServerVersion);
}
