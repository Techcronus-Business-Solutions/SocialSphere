using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Options;

namespace SocialSphere.Api.Persistence;

/// <summary>
/// Creates the demo workspace when the database has no users, so it is safe to call on every startup. Does nothing to an empty
/// database when the demo workspace is turned off (Demo:Enabled = false).
/// To start over: run the API with --reset-db, or use "Reset demo data" in the app.
/// </summary>
public static class DataSeeder
{
    public static async Task SeedAsync(AppDbContext db, IServiceProvider services, ILogger logger, CancellationToken ct)
    {
        if (await db.Users.AnyAsync(ct))
        {
            // Workspaces created before sample pictures existed get them now, so scheduled Instagram posts stay editable.
            try { await services.GetRequiredService<DemoDataService>().BackfillSampleImagesAsync(ct); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Could not add sample pictures to the demo posts: {Reason}", ex.Message);
            }

            // Same for the sample story.
            await services.GetRequiredService<DemoDataService>().BackfillSampleStoryAsync(ct);
            return;
        }

        if (!services.GetRequiredService<IOptions<DemoOptions>>().Value.Enabled) return;

        logger.LogInformation("Database has no users. Creating the demo workspace...");
        await services.GetRequiredService<DemoDataService>().SeedNewDemoUserAsync(ct);
    }
}
