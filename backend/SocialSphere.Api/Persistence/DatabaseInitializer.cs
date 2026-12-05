using Microsoft.EntityFrameworkCore;

namespace SocialSphere.Api.Persistence;

/// <summary>
/// Creates or updates the database schema on startup, and can wipe it for a fresh demo.
///  • If EF Core migrations exist in the project, they are applied.
///  • Otherwise the schema is created from the model (EnsureCreated), so the app runs
///    before anyone has generated migrations.
/// Reset: start the API with "--reset-db", or set Database__ResetOnStartup=true.
/// </summary>
public static class DatabaseInitializer
{
    public static async Task InitializeAsync(WebApplication app, bool reset, CancellationToken ct = default)
    {
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseInitializer");

        if (string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString("Default")))
        {
            logger.LogCritical(
                "No database connection string. Copy .env.example to .env in the repository root and set " +
                "ConnectionStrings__Default (or run: dotnet user-secrets set \"ConnectionStrings:Default\" \"...\").");
            return;
        }

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // PostgreSQL in Docker can take a few seconds to accept connections.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (reset)
                {
                    logger.LogWarning("Resetting the database: all SocialSphere data will be deleted and re-seeded.");
                    await db.Database.EnsureDeletedAsync(ct);
                    reset = false;
                }

                if (db.Database.GetMigrations().Any())
                {
                    await db.Database.MigrateAsync(ct);
                    logger.LogInformation("Database migrations applied.");
                }
                else
                {
                    var created = await db.Database.EnsureCreatedAsync(ct);
                    logger.LogInformation(created ? "Database schema created." : "Database schema already exists.");
                    // An existing database from an earlier version gets anything added since (a no-op for a new one).
                    await SchemaUpgrades.ApplyAsync(db, logger, ct);
                }

                await DataSeeder.SeedAsync(db, scope.ServiceProvider, logger, ct);
                return;
            }
            catch (Exception ex) when (attempt < 6 && ex is not OperationCanceledException)
            {
                logger.LogWarning("Database not reachable yet (attempt {Attempt}/6): {Message}", attempt, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogCritical(ex,
                    "Could not initialize the database. Is PostgreSQL running (docker compose up -d) and does " +
                    "ConnectionStrings__Default in .env match it? The API keeps running; /api/health shows the status.");
                return;
            }
        }
    }
}
