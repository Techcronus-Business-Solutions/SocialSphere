using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Infrastructure;
using SocialSphere.Api.Models;
using SocialSphere.Api.Options;
using SocialSphere.Api.Services.Media;

namespace SocialSphere.Api.Persistence;

/// <summary>Creates the demo user with sample content, and puts the demo content back to a clean state for rehearsals.</summary>
public sealed class DemoDataService(
    AppDbContext db,
    IPasswordHasher<User> hasher,
    IOptions<DemoOptions> options,
    TimeProvider time,
    MediaStore media,
    ILogger<DemoDataService> logger)
{
    private TimeZoneInfo Zone()
    {
        var zone = TimeZones.Find(options.Value.TimeZone);
        if (zone is null)
            logger.LogWarning("Demo:TimeZone '{Zone}' is not a known time zone id; using UTC.", options.Value.TimeZone);
        return zone ?? TimeZoneInfo.Utc;
    }

    public async Task SeedNewDemoUserAsync(CancellationToken ct)
    {
        var zone = Zone();
        var now = time.GetUtcNow().UtcDateTime;

        db.Users.Add(DemoData.BuildUser(options.Value, hasher, zone));
        var content = DemoData.BuildContent(DemoData.DemoUserId, zone, now);
        await AttachSampleImagesAsync(DemoData.DemoUserId, content.Posts, ct);
        AddContent(content);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Seeded the demo workspace for {Business}. Sign in as {Email}.", options.Value.BusinessName, options.Value.Email);
    }

    /// <summary>
    /// Deletes the user's campaigns, posts, stories, analytics and publish log, then recreates the sample content.
    /// Connected social accounts are left alone.
    /// </summary>
    public async Task ResetContentAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct)
                   ?? throw new InvalidOperationException("User not found.");

        db.PublishRecords.RemoveRange(await db.PublishRecords.Where(x => x.UserId == userId).ToListAsync(ct));
        db.AnalyticsRecords.RemoveRange(await db.AnalyticsRecords.Where(x => x.UserId == userId).ToListAsync(ct));
        db.Posts.RemoveRange(await db.Posts.Where(x => x.UserId == userId).ToListAsync(ct));
        db.Campaigns.RemoveRange(await db.Campaigns.Where(x => x.UserId == userId).ToListAsync(ct));
        db.Stories.RemoveRange(await db.Stories.Where(x => x.UserId == userId).ToListAsync(ct));
        await db.SaveChangesAsync(ct);

        // No post or story uses an uploaded file any more, so the whole upload folder for this user can go.
        media.Sweep(userId, new HashSet<string>(), TimeSpan.Zero, time.GetUtcNow().UtcDateTime);

        var zone = TimeZones.FindOrUtc(user.TimeZone);
        var content = DemoData.BuildContent(userId, zone, time.GetUtcNow().UtcDateTime);
        await AttachSampleImagesAsync(userId, content.Posts, ct);
        AddContent(content);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Demo content was reset.");
    }

    // Pictures for the sample Instagram posts that are scheduled or published, in the order those posts happen.
    // Every picture is labeled "Sample image". Drafts are left without one so the upload step can be shown.
    private static readonly (string File, string Alt)[] SampleImages =
    [
        ("latte-art.jpg", "Illustration of a latte with a heart poured in the foam"),
        ("roaster.jpg", "Illustration of a coffee bag surrounded by roasted beans"),
        ("autumn.jpg", "Illustration of a pumpkin on an autumn background"),
        ("cortado.jpg", "Illustration of a steaming cortado in a white cup"),
        ("sunrise.jpg", "Illustration of a coffee cup in front of a rising sun"),
        ("workshop.jpg", "Illustration of two cups of latte art"),
        ("loyalty.jpg", "Illustration of a loyalty card with seven stamps and one free drink"),
    ];

    /// <summary>Gives sample posts that were created before pictures existed their picture. Posts that already have one are untouched.</summary>
    public async Task BackfillSampleImagesAsync(CancellationToken ct)
    {
        var rows = await db.Posts
            .Where(p => p.IsSample && p.Platform == SocialPlatform.Instagram && p.Status != PostStatus.Draft)
            .ToListAsync(ct);
        if (rows.All(p => p.ImagePath is not null)) return;

        foreach (var group in rows.GroupBy(p => p.UserId))
            await AttachSampleImagesAsync(group.Key, group.ToList(), ct);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Added sample pictures to the demo Instagram posts.");
    }

    private async Task AttachSampleImagesAsync(Guid userId, IReadOnlyList<Post> posts, CancellationToken ct)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Assets", "SampleImages");
        var targets = posts
            .Where(p => p.Platform == SocialPlatform.Instagram && p.Status != PostStatus.Draft)
            .OrderBy(p => p.ScheduledAtUtc)
            .ToList();

        for (var i = 0; i < targets.Count; i++)
        {
            if (targets[i].ImagePath is not null) continue;
            var (file, alt) = SampleImages[i % SampleImages.Length];
            var path = Path.Combine(folder, file);
            if (!File.Exists(path)) continue;     // pictures are optional: without them the post simply has no image

            var bytes = await File.ReadAllBytesAsync(path, ct);
            if (ImageInspector.Inspect(bytes).Info is not { } info) continue;
            targets[i].ImagePath = await media.SaveAsync(userId, bytes, info, ct);
            targets[i].ImageAltText = alt;     // describes the illustration, not the photo the original sample text imagined
        }
    }

    private void AddContent(DemoData.SampleContent c)
    {
        db.Campaigns.AddRange(c.Campaigns);
        db.Posts.AddRange(c.Posts);
        db.AnalyticsRecords.AddRange(c.Analytics);
        db.PublishRecords.AddRange(c.PublishRecords);
        db.Stories.AddRange(c.Stories);
    }

    /// <summary>
    /// The demo workspace was created before stories existed, so give it the sample story, but only if its content is still the
    /// sample content and it has no stories at all (so a story the person deleted on purpose does not keep coming back
    /// once they have made their own).
    /// </summary>
    public async Task BackfillSampleStoryAsync(CancellationToken ct)
    {
        var userId = DemoData.DemoUserId;
        if (!await db.Users.AnyAsync(u => u.Id == userId, ct)) return;
        if (await db.Stories.AnyAsync(s => s.UserId == userId, ct)) return;
        if (!await db.Posts.AnyAsync(p => p.UserId == userId && p.IsSample, ct)) return;

        db.Stories.Add(DemoData.BuildSampleStory(userId));
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Added the sample story to the demo workspace.");
    }
}
