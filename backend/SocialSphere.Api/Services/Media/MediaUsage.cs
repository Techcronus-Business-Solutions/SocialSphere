using Microsoft.EntityFrameworkCore;
using SocialSphere.Api.Persistence;

namespace SocialSphere.Api.Services.Media;

/// <summary>
/// Works out which of a user's uploaded files something still uses: a post's picture, a post's video, or a picture
/// or video on a story slide. Used to decide what may be deleted or cleaned up.
/// </summary>
public sealed class MediaUsage(AppDbContext db, MediaStore store, ILogger<MediaUsage> logger)
{
    public async Task<HashSet<string>> UsedNamesAsync(Guid uid, CancellationToken ct)
    {
        var used = new HashSet<string>();
        var posts = await db.Posts.Where(p => p.UserId == uid && (p.ImagePath != null || p.VideoPath != null || p.GalleryJson != null))
            .Select(p => new { p.ImagePath, p.VideoPath, p.GalleryJson }).ToListAsync(ct);
        foreach (var p in posts)
        {
            if (p.ImagePath is not null) used.Add(p.ImagePath);
            if (p.VideoPath is not null) used.Add(p.VideoPath);
            foreach (var name in MediaStore.NamesIn(p.GalleryJson)) used.Add(name);
        }
        foreach (var s in await db.Stories.Where(s => s.UserId == uid).Select(s => new { s.SlidesJson, s.FramesJson }).ToListAsync(ct))
        {
            foreach (var name in MediaStore.NamesIn(s.SlidesJson)) used.Add(name);
            foreach (var name in MediaStore.NamesIn(s.FramesJson)) used.Add(name);
        }
        return used;
    }

    public async Task<bool> IsUsedAsync(Guid uid, string name, CancellationToken ct)
    {
        return await UsedByAsync(uid, name, ct) is not null;
    }

    /// <summary>What uses the file, in words, for the "can't delete" message. Null when nothing does.</summary>
    public async Task<string?> UsedByAsync(Guid uid, string name, CancellationToken ct)
    {
        if (await db.Posts.AnyAsync(p => p.UserId == uid && (p.ImagePath == name || p.VideoPath == name || (p.GalleryJson != null && p.GalleryJson.Contains(name))), ct)) return "a post";
        if (await db.Stories.AnyAsync(s => s.UserId == uid && (s.SlidesJson.Contains(name) || (s.FramesJson != null && s.FramesJson.Contains(name))), ct)) return "a story";
        return null;
    }

    /// <summary>
    /// Deletes each of these files if nothing of the user's uses it any more. Called after a post or story stops using
    /// a file, so the user's picture and video allowance is freed straight away instead of a day later.
    /// </summary>
    public async Task ForgetUnusedAsync(Guid uid, IEnumerable<string> names, CancellationToken ct)
    {
        foreach (var name in names.Where(n => MediaStore.IsValidName(n)).Distinct())
        {
            try
            {
                if (!await IsUsedAsync(uid, name, ct)) store.TryDelete(uid, name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Could not remove an unused file: {Reason}", ex.Message);
            }
        }
    }
}
