using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SocialSphere.Api.Persistence;

namespace SocialSphere.Api.Controllers;

public sealed record DatabaseHealthDto(bool Configured, bool Connected, string Provider, int? Users, string? Error);
public sealed record HealthDto(string Api, DatabaseHealthDto Database, string Environment, DateTime UtcNow);

/// <summary>Public check used by the Angular shell and for local troubleshooting. Contains no secrets.</summary>
[AllowAnonymous]
[ApiController]
[Route("api/health")]
public sealed class HealthController(AppDbContext db, IConfiguration config, IWebHostEnvironment env) : ControllerBase
{
    [HttpGet]
    public async Task<HealthDto> Get(CancellationToken ct)
    {
        var configured = !string.IsNullOrWhiteSpace(config.GetConnectionString("Default"));
        DatabaseHealthDto database;

        if (!configured)
        {
            database = new(false, false, "PostgreSQL", null, "No connection string. Set ConnectionStrings__Default in .env.");
        }
        else
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var users = await db.Users.CountAsync(timeout.Token);
                database = new(true, true, "PostgreSQL", users, null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                database = new(true, false, "PostgreSQL", null,
                    env.IsDevelopment() ? ex.GetBaseException().Message : "Database unavailable.");
            }
        }

        return new HealthDto("ok", database, env.EnvironmentName, DateTime.UtcNow);
    }
}
