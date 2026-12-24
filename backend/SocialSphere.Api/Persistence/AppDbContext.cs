using Microsoft.EntityFrameworkCore;
using SocialSphere.Api.Domain;

namespace SocialSphere.Api.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Campaign> Campaigns => Set<Campaign>();
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<Story> Stories => Set<Story>();
    public DbSet<AnalyticsRecord> AnalyticsRecords => Set<AnalyticsRecord>();
    public DbSet<SocialAccount> SocialAccounts => Set<SocialAccount>();
    public DbSet<PublishRecord> PublishRecords => Set<PublishRecord>();
    public DbSet<ProfileChange> ProfileChanges => Set<ProfileChange>();
    public DbSet<InboxMark> InboxMarks => Set<InboxMark>();
    public DbSet<RemotePost> RemotePosts => Set<RemotePost>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampTimestamps();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampTimestamps();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>Sets Created/Updated times in UTC so no caller can forget or pass a local time.</summary>
    private void StampTimestamps()
    {
        var now = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries())
        {
            switch (entry.Entity)
            {
                case IHasTimestamps t when entry.State == EntityState.Added:
                    if (t.CreatedAtUtc == default) t.CreatedAtUtc = now;
                    t.UpdatedAtUtc = now;
                    break;
                case IHasTimestamps t when entry.State == EntityState.Modified:
                    t.UpdatedAtUtc = now;
                    break;
                case User u when entry.State == EntityState.Added && u.CreatedAtUtc == default:
                    u.CreatedAtUtc = now;
                    break;
                case AnalyticsRecord a when entry.State == EntityState.Added && a.CreatedAtUtc == default:
                    a.CreatedAtUtc = now;
                    break;
                case PublishRecord p when entry.State == EntityState.Added && p.CreatedAtUtc == default:
                    p.CreatedAtUtc = now;
                    break;
                case ProfileChange c when entry.State == EntityState.Added && c.CreatedAtUtc == default:
                    c.CreatedAtUtc = now;
                    break;
                case InboxMark m when entry.State == EntityState.Added && m.CreatedAtUtc == default:
                    m.CreatedAtUtc = now;
                    break;
            }
        }
    }
}
