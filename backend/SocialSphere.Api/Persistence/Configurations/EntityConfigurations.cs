using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SocialSphere.Api.Domain;

namespace SocialSphere.Api.Persistence.Configurations;

// Enums are stored as readable strings ("Instagram", "Scheduled") so the database is easy to inspect.
// All timestamps are UTC ("timestamp with time zone" in PostgreSQL).

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> b)
    {
        b.ToTable("users");
        b.HasKey(x => x.Id);
        b.Property(x => x.DisplayName).HasMaxLength(100).IsRequired();
        b.Property(x => x.Email).HasMaxLength(254).IsRequired();
        b.Property(x => x.NormalizedEmail).HasMaxLength(254).IsRequired();
        b.HasIndex(x => x.NormalizedEmail).IsUnique();
        b.Property(x => x.PasswordHash).HasMaxLength(500).IsRequired();
        b.Property(x => x.BusinessName).HasMaxLength(120);
        b.Property(x => x.TimeZone).HasMaxLength(64).IsRequired();
        b.Property(x => x.Plan).HasConversion<string>().HasMaxLength(20).IsRequired();
    }
}

internal sealed class CampaignConfiguration : IEntityTypeConfiguration<Campaign>
{
    public void Configure(EntityTypeBuilder<Campaign> b)
    {
        b.ToTable("campaigns");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(120).IsRequired();
        b.Property(x => x.Topic).HasMaxLength(300).IsRequired();
        b.Property(x => x.Audience).HasMaxLength(200).IsRequired();
        b.Property(x => x.Platform).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Tone).HasMaxLength(20).IsRequired();
        b.Property(x => x.Objective).HasMaxLength(1000);

        b.HasOne(x => x.User).WithMany(u => u.Campaigns).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.UserId, x.CreatedAtUtc });
    }
}

internal sealed class PostConfiguration : IEntityTypeConfiguration<Post>
{
    public void Configure(EntityTypeBuilder<Post> b)
    {
        b.ToTable("posts", t =>
        {
            // A scheduled post must have a time and the zone it was chosen in.
            t.HasCheckConstraint("ck_posts_scheduled_has_time",
                "\"Status\" <> 'Scheduled' OR (\"ScheduledAtUtc\" IS NOT NULL AND \"ScheduledTimeZone\" IS NOT NULL)");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Platform).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
        b.Property(x => x.Source).HasConversion<string>().HasMaxLength(20);
        // Facebook's limit is the larger of the two platforms; Instagram's 2,200 is enforced in the service layer.
        b.Property(x => x.Caption).HasMaxLength(63_206).IsRequired();
        b.Property(x => x.Hashtags).HasColumnType("text[]");
        b.Property(x => x.Hook).HasMaxLength(300);
        b.Property(x => x.CallToAction).HasMaxLength(200);
        b.Property(x => x.ImagePath).HasMaxLength(1000);
        b.Property(x => x.VideoPath).HasMaxLength(1000);
        b.Property(x => x.ImageAltText).HasMaxLength(500);
        b.Property(x => x.ScheduledTimeZone).HasMaxLength(64);

        b.HasOne(x => x.User).WithMany(u => u.Posts).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        // Deleting a campaign keeps its posts.
        b.HasOne(x => x.Campaign).WithMany(c => c.Posts).HasForeignKey(x => x.CampaignId).OnDelete(DeleteBehavior.SetNull);

        b.HasIndex(x => new { x.UserId, x.Status });
        b.HasIndex(x => new { x.UserId, x.ScheduledAtUtc });
        b.HasIndex(x => x.CampaignId);
    }
}

internal sealed class StoryConfiguration : IEntityTypeConfiguration<Story>
{
    public void Configure(EntityTypeBuilder<Story> b)
    {
        b.ToTable("stories");
        b.HasKey(x => x.Id);
        b.Property(x => x.Title).HasMaxLength(120).IsRequired();
        b.Property(x => x.Platform).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Topic).HasMaxLength(300).IsRequired();
        b.Property(x => x.Audience).HasMaxLength(200).IsRequired();
        b.Property(x => x.Tone).HasMaxLength(20).IsRequired();
        b.Property(x => x.Objective).HasMaxLength(1000);
        b.Property(x => x.Source).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.SlidesJson).HasColumnType("text").IsRequired();

        b.HasOne(x => x.User).WithMany(u => u.Stories).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.UserId, x.UpdatedAtUtc });
    }
}

internal sealed class AnalyticsRecordConfiguration : IEntityTypeConfiguration<AnalyticsRecord>
{
    public void Configure(EntityTypeBuilder<AnalyticsRecord> b)
    {
        b.ToTable("analytics_records", t =>
        {
            t.HasCheckConstraint("ck_analytics_non_negative",
                "\"Reach\" >= 0 AND \"Impressions\" >= 0 AND \"Engagements\" >= 0 AND \"Likes\" >= 0 AND " +
                "\"Comments\" >= 0 AND \"Shares\" >= 0 AND \"Saves\" >= 0 AND \"Clicks\" >= 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Platform).HasConversion<string>().HasMaxLength(20);

        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Post).WithMany(p => p.Analytics).HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.Cascade);

        b.HasIndex(x => new { x.UserId, x.Date });
        b.HasIndex(x => x.PostId);
    }
}

internal sealed class SocialAccountConfiguration : IEntityTypeConfiguration<SocialAccount>
{
    public void Configure(EntityTypeBuilder<SocialAccount> b)
    {
        b.ToTable("social_accounts");
        b.HasKey(x => x.Id);
        b.Property(x => x.Platform).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.DisplayName).HasMaxLength(100).IsRequired();
        b.Property(x => x.ExternalAccountId).HasMaxLength(30).IsRequired();
        b.Property(x => x.ProtectedAccessToken).HasMaxLength(8000);
        b.Property(x => x.ProtectedUserToken).HasMaxLength(8000);
        b.Property(x => x.VerificationState).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.RemoteName).HasMaxLength(200);
        b.Property(x => x.GrantedPermissions).HasColumnType("text[]");
        b.Property(x => x.VerificationError).HasMaxLength(1000);

        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        // One account per platform per user.
        b.HasIndex(x => new { x.UserId, x.Platform }).IsUnique();
    }
}

internal sealed class PublishRecordConfiguration : IEntityTypeConfiguration<PublishRecord>
{
    public void Configure(EntityTypeBuilder<PublishRecord> b)
    {
        b.ToTable("publish_records");
        b.HasKey(x => x.Id);
        b.Property(x => x.Platform).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Mode).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.ExternalPostId).HasMaxLength(100);
        b.Property(x => x.Message).HasMaxLength(1000).IsRequired();
        b.Property(x => x.Reasons).HasColumnType("text[]");
        b.Property(x => x.TextPreview).HasMaxLength(200).IsRequired();

        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Post).WithMany().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.SetNull);

        b.HasIndex(x => new { x.UserId, x.CreatedAtUtc });
    }
}
