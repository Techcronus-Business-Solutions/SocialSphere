using Microsoft.EntityFrameworkCore;

namespace SocialSphere.Api.Persistence;

/// <summary>
/// Small, safe changes to a database that was created by an earlier version of the app. EnsureCreated builds a new
/// database from the current model but never alters tables that already exist, so anything added later is added here.
/// Every step checks first and does nothing if it was already applied, so it is safe to run on every start.
/// (A fresh database, or one made with --reset-db, is already up to date and skips all of this.)
/// </summary>
public static class SchemaUpgrades
{
    // Plans: users.Plan and users.PlanChangedAtUtc. Existing accounts start on Demo; the seeded demo user goes to
    // Organization (as a new one does) so the one-click demo keeps showing every feature. Runs only when the column is new.
    private const string AddPlans = """
        DO $$
        BEGIN
          IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'users')
             AND NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'users' AND column_name = 'Plan') THEN
            ALTER TABLE users ADD COLUMN "Plan" character varying(20) NOT NULL DEFAULT 'Demo';
            ALTER TABLE users ADD COLUMN "PlanChangedAtUtc" timestamp with time zone NULL;
            UPDATE users SET "Plan" = 'Organization', "PlanChangedAtUtc" = now() WHERE "IsDemo" = TRUE;
          END IF;
        END
        $$;
        """;

    // Video: posts.VideoPath holds the name of the uploaded MP4 or MOV, null for posts without one.
    private const string AddPostVideo = """
        ALTER TABLE IF EXISTS posts ADD COLUMN IF NOT EXISTS "VideoPath" character varying(1000) NULL;
        """;

    // Facebook token renewal: the long-lived user token a Page token was made from, and when the saved token stops working.
    private const string AddTokenRenewal = """
        ALTER TABLE IF EXISTS social_accounts ADD COLUMN IF NOT EXISTS "ProtectedUserToken" character varying(8000) NULL;
        ALTER TABLE IF EXISTS social_accounts ADD COLUMN IF NOT EXISTS "TokenExpiresAtUtc" timestamp with time zone NULL;
        """;

    // Stories: one row per saved story, the slides kept together as JSON text. Must match the Story entity's configuration.
    private const string AddStories = """
        CREATE TABLE IF NOT EXISTS stories (
          "Id" uuid NOT NULL,
          "UserId" uuid NOT NULL,
          "Title" character varying(120) NOT NULL,
          "Platform" character varying(20) NOT NULL,
          "Topic" character varying(300) NOT NULL,
          "Audience" character varying(200) NOT NULL,
          "Tone" character varying(20) NOT NULL,
          "Objective" character varying(1000) NULL,
          "Source" character varying(20) NOT NULL,
          "SlidesJson" text NOT NULL,
          "IsSample" boolean NOT NULL,
          "CreatedAtUtc" timestamp with time zone NOT NULL,
          "UpdatedAtUtc" timestamp with time zone NOT NULL,
          CONSTRAINT "PK_stories" PRIMARY KEY ("Id"),
          CONSTRAINT "FK_stories_users_UserId" FOREIGN KEY ("UserId") REFERENCES users ("Id") ON DELETE CASCADE
        )
        """;

    private const string AddStoriesIndex = """
        CREATE INDEX IF NOT EXISTS "IX_stories_UserId_UpdatedAtUtc" ON stories ("UserId", "UpdatedAtUtc")
        """;

    public static async Task ApplyAsync(AppDbContext db, ILogger logger, CancellationToken ct)
    {
        // Only PostgreSQL has this table layout; anything else (tests) is built from the model and needs no upgrade.
        if (!db.Database.IsNpgsql()) return;

        await db.Database.ExecuteSqlRawAsync(AddPlans, ct);
        await db.Database.ExecuteSqlRawAsync(AddPostVideo, ct);
        await db.Database.ExecuteSqlRawAsync(AddTokenRenewal, ct);
        await db.Database.ExecuteSqlRawAsync(AddStories, ct);
        await db.Database.ExecuteSqlRawAsync(AddStoriesIndex, ct);
        logger.LogDebug("Database schema is up to date.");
    }
}
