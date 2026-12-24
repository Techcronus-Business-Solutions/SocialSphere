using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SocialSphere.Api.Persistence;
using SocialSphere.Api.Services.Media;

namespace SocialSphere.Api.Controllers;

public sealed record DatabaseHealthDto(bool Configured, bool Connected, string Provider, int? Users, string? Error);
/// <param name="CanSaveFiles">Whether uploads can be stored. On IIS that needs write access to App_Data.</param>
public sealed record HealthDto(string Api, DatabaseHealthDto Database, bool CanSaveFiles, string Environment, DateTime UtcNow);

/// <summary>Public check used by the Angular shell and for local troubleshooting. Contains no secrets.</summary>
[AllowAnonymous]
[ApiController]
[Route("api/health")]
public sealed class HealthController(AppDbContext db, MediaStore media, IConfiguration config, IWebHostEnvironment env, ILogger<HealthController> logger) : ControllerBase
{
    [HttpGet]
    public async Task<HealthDto> Get(CancellationToken ct)
    {
        var configured = !string.IsNullOrWhiteSpace(config.GetConnectionString("Default"));
        DatabaseHealthDto database;

        if (!configured)
        {
            logger.LogWarning("The database isn't configured: ConnectionStrings__Default is empty. Set it in .env.");
            database = new(false, false, "PostgreSQL", null, "The service is still starting up.");
        }
        else
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var users = await db.Users.CountAsync(timeout.Token);
                // How many people use the service is nobody else's business.
                database = new(true, true, "PostgreSQL", env.IsDevelopment() ? users : null, null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                logger.LogWarning("The database didn't answer: {Message}", ex.GetBaseException().Message);
                database = new(true, false, "PostgreSQL", null, "The service is having trouble right now.");
            }
        }

        return new HealthDto("ok", database, media.CanWrite(), env.EnvironmentName, DateTime.UtcNow);
    }
}
