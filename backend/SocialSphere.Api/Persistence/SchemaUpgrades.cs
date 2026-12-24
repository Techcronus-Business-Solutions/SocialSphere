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

    // Posting everything: several pictures, a first comment, both channels at once, and changing or deleting a post after it
    // is live. Posts that went live before this existed get their Facebook or Instagram ID from the publish history, once.
    // (No braces anywhere in these statements: EF reads them as placeholders.)
    private const string AddPostExtras = """
        DO $$
        BEGIN
          IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'posts')
             AND NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'posts' AND column_name = 'ExternalId') THEN
            ALTER TABLE posts ADD COLUMN "GalleryJson" text NULL;
            ALTER TABLE posts ADD COLUMN "FirstComment" character varying(2200) NULL;
            ALTER TABLE posts ADD COLUMN "Collaborators" text[] NOT NULL DEFAULT ARRAY[]::text[];
            ALTER TABLE posts ADD COLUMN "CommentsOff" boolean NOT NULL DEFAULT FALSE;
            ALTER TABLE posts ADD COLUMN "ReelOnly" boolean NOT NULL DEFAULT FALSE;
            ALTER TABLE posts ADD COLUMN "PairId" uuid NULL;
            ALTER TABLE posts ADD COLUMN "ExternalId" character varying(120) NULL;
            ALTER TABLE posts ADD COLUMN "Permalink" character varying(500) NULL;
            ALTER TABLE posts ADD COLUMN "RemoteUploadId" character varying(120) NULL;
            ALTER TABLE posts ADD COLUMN "EditedLiveAtUtc" timestamp with time zone NULL;
            ALTER TABLE posts ADD COLUMN "RemovedLiveAtUtc" timestamp with time zone NULL;
            CREATE INDEX "IX_posts_PairId" ON posts ("PairId");

            UPDATE posts AS p SET "ExternalId" = r."ExternalPostId"
            FROM (SELECT DISTINCT ON ("PostId") "PostId", "ExternalPostId" FROM publish_records
                  WHERE "Success" AND NOT "Simulated" AND "ExternalPostId" IS NOT NULL AND "PostId" IS NOT NULL
                  ORDER BY "PostId", "CreatedAtUtc" DESC) AS r
            WHERE p."Id" = r."PostId" AND p."Status" = 'Published';
            UPDATE posts SET "Permalink" = 'https://www.facebook.com/' || "ExternalId"
            WHERE "Platform" = 'Facebook' AND "ExternalId" IS NOT NULL;
          END IF;
        END
        $$;
        """;

    // A publish that may have worked although the connection was lost.
    private const string AddUnsurePublishes = """
        ALTER TABLE IF EXISTS publish_records ADD COLUMN IF NOT EXISTS "Unsure" boolean NOT NULL DEFAULT FALSE
        """;

    // Stories that can be published and scheduled.
    private const string AddStoryPublishing = """
        ALTER TABLE IF EXISTS stories ADD COLUMN IF NOT EXISTS "Status" character varying(24) NOT NULL DEFAULT 'Draft';
        ALTER TABLE IF EXISTS stories ADD COLUMN IF NOT EXISTS "Channels" text[] NOT NULL DEFAULT ARRAY[]::text[];
        ALTER TABLE IF EXISTS stories ADD COLUMN IF NOT EXISTS "FramesJson" text NULL;
        ALTER TABLE IF EXISTS stories ADD COLUMN IF NOT EXISTS "SendsJson" text NULL;
        ALTER TABLE IF EXISTS stories ADD COLUMN IF NOT EXISTS "ScheduledAtUtc" timestamp with time zone NULL;
        ALTER TABLE IF EXISTS stories ADD COLUMN IF NOT EXISTS "ScheduledTimeZone" character varying(64) NULL;
        ALTER TABLE IF EXISTS stories ADD COLUMN IF NOT EXISTS "PublishedAtUtc" timestamp with time zone NULL;
        """;

    // The Instagram profile text being put in place, and when the numbers were last fetched.
    private const string AddAccountExtras = """
        ALTER TABLE IF EXISTS social_accounts ADD COLUMN IF NOT EXISTS "PlannedName" character varying(64) NULL;
        ALTER TABLE IF EXISTS social_accounts ADD COLUMN IF NOT EXISTS "PlannedBio" character varying(150) NULL;
        ALTER TABLE IF EXISTS social_accounts ADD COLUMN IF NOT EXISTS "PlannedWebsite" character varying(300) NULL;
        ALTER TABLE IF EXISTS social_accounts ADD COLUMN IF NOT EXISTS "PlannedAtUtc" timestamp with time zone NULL;
        ALTER TABLE IF EXISTS social_accounts ADD COLUMN IF NOT EXISTS "Followers" integer NULL;
        ALTER TABLE IF EXISTS social_accounts ADD COLUMN IF NOT EXISTS "StatsSyncedAtUtc" timestamp with time zone NULL;
        ALTER TABLE IF EXISTS social_accounts ADD COLUMN IF NOT EXISTS "StatsError" character varying(500) NULL;
        """;

    // The history behind "undo" on the Profiles page.
    private const string AddProfileChanges = """
        CREATE TABLE IF NOT EXISTS profile_changes (
          "Id" uuid NOT NULL,
          "UserId" uuid NOT NULL,
          "Platform" character varying(20) NOT NULL,
          "AccountId" character varying(30) NOT NULL,
          "Field" character varying(80) NOT NULL,
          "Label" character varying(80) NOT NULL,
          "OldValue" text NULL,
          "NewValue" text NULL,
          "IsUndo" boolean NOT NULL,
          "CreatedAtUtc" timestamp with time zone NOT NULL,
          CONSTRAINT "PK_profile_changes" PRIMARY KEY ("Id"),
          CONSTRAINT "FK_profile_changes_users_UserId" FOREIGN KEY ("UserId") REFERENCES users ("Id") ON DELETE CASCADE
        );
        CREATE INDEX IF NOT EXISTS "IX_profile_changes_UserId_CreatedAtUtc" ON profile_changes ("UserId", "CreatedAtUtc");
        """;

    // "Done" marks in the Inbox. The comments and messages themselves are never stored.
    private const string AddInboxMarks = """
        CREATE TABLE IF NOT EXISTS inbox_marks (
          "Id" uuid NOT NULL,
          "UserId" uuid NOT NULL,
          "Platform" character varying(20) NOT NULL,
          "Kind" character varying(20) NOT NULL,
          "ExternalId" character varying(200) NOT NULL,
          "UpToUtc" timestamp with time zone NULL,
          "CreatedAtUtc" timestamp with time zone NOT NULL,
          CONSTRAINT "PK_inbox_marks" PRIMARY KEY ("Id"),
          CONSTRAINT "FK_inbox_marks_users_UserId" FOREIGN KEY ("UserId") REFERENCES users ("Id") ON DELETE CASCADE
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_inbox_marks_UserId_ExternalId" ON inbox_marks ("UserId", "ExternalId");
        """;

    // The posts on the connected accounts with their latest numbers.
    private const string AddRemotePosts = """
        CREATE TABLE IF NOT EXISTS remote_posts (
          "Id" uuid NOT NULL,
          "UserId" uuid NOT NULL,
          "Platform" character varying(20) NOT NULL,
          "AccountId" character varying(30) NOT NULL,
          "ExternalId" character varying(120) NOT NULL,
          "PostId" uuid NULL,
          "Kind" character varying(20) NOT NULL,
          "Text" character varying(600) NOT NULL,
          "Permalink" character varying(500) NULL,
          "PublishedAtUtc" timestamp with time zone NOT NULL,
          "Reach" integer NOT NULL,
          "Views" integer NOT NULL,
          "Likes" integer NOT NULL,
          "Comments" integer NOT NULL,
          "Shares" integer NOT NULL,
          "Saves" integer NOT NULL,
          "Clicks" integer NOT NULL,
          "HasNumbers" boolean NOT NULL,
          "SyncedAtUtc" timestamp with time zone NOT NULL,
          CONSTRAINT "PK_remote_posts" PRIMARY KEY ("Id"),
          CONSTRAINT "FK_remote_posts_users_UserId" FOREIGN KEY ("UserId") REFERENCES users ("Id") ON DELETE CASCADE
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_remote_posts_UserId_Platform_ExternalId" ON remote_posts ("UserId", "Platform", "ExternalId");
        CREATE INDEX IF NOT EXISTS "IX_remote_posts_UserId_PublishedAtUtc" ON remote_posts ("UserId", "PublishedAtUtc");
        """;

    // Scheduled posts and stories with text from the sample writer go live only when somebody confirmed the text.
    private const string AddLiveConfirmed = """
        ALTER TABLE IF EXISTS posts ADD COLUMN IF NOT EXISTS "LiveConfirmed" boolean NOT NULL DEFAULT FALSE;
        ALTER TABLE IF EXISTS stories ADD COLUMN IF NOT EXISTS "LiveConfirmed" boolean NOT NULL DEFAULT FALSE;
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
        await db.Database.ExecuteSqlRawAsync(AddPostExtras, ct);
        await db.Database.ExecuteSqlRawAsync(AddUnsurePublishes, ct);
        await db.Database.ExecuteSqlRawAsync(AddStoryPublishing, ct);
        await db.Database.ExecuteSqlRawAsync(AddAccountExtras, ct);
        await db.Database.ExecuteSqlRawAsync(AddProfileChanges, ct);
        await db.Database.ExecuteSqlRawAsync(AddInboxMarks, ct);
        await db.Database.ExecuteSqlRawAsync(AddRemotePosts, ct);
        await db.Database.ExecuteSqlRawAsync(AddLiveConfirmed, ct);
        logger.LogDebug("Database schema is up to date.");
    }
}
