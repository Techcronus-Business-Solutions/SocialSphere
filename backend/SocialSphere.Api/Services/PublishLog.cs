using Microsoft.EntityFrameworkCore;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Models;
using SocialSphere.Api.Persistence;

namespace SocialSphere.Api.Services;

/// <summary>Every publish attempt (simulated or live) for the signed-in user, kept in the publish_records table.</summary>
public sealed class PublishLog(AppDbContext db, CurrentUser current)
{
    public async Task<PublishResultDto> AddAsync(PublishResultDto r, Guid? postId = null, CancellationToken ct = default)
    {
        db.PublishRecords.Add(new PublishRecord
        {
            Id = r.Id,
            UserId = current.Id,
            PostId = postId,
            Platform = r.Platform,
            Mode = r.Mode,
            Success = r.Success,
            Simulated = r.Simulated,
            Unsure = r.Unsure,
            ExternalPostId = r.PostId,
            Message = r.Message.Length > 1000 ? r.Message[..999] + "…" : r.Message,
            Reasons = [.. r.Reasons],
            TextPreview = r.TextPreview.Length > 200 ? r.TextPreview[..199] + "…" : r.TextPreview,
            IsDemoContent = r.IsDemoContent,
            CreatedAtUtc = r.At.UtcDateTime
        });
        await db.SaveChangesAsync(ct);
        return r;
    }

    public async Task<IReadOnlyList<PublishResultDto>> RecentAsync(int take = 100, CancellationToken ct = default)
    {
        var uid = current.Id;
        var rows = await db.PublishRecords
            .Where(r => r.UserId == uid)
            .OrderByDescending(r => r.CreatedAtUtc)
            .Take(take)
            .ToListAsync(ct);

        // The address kept on the post is the exact one (Instagram's can't be built from an ID). A post deleted since has none.
        var ids = rows.Where(r => r.PostId != null).Select(r => r.PostId!.Value).Distinct().ToList();
        var posts = ids.Count == 0 ? [] : (await db.Posts.Where(p => p.UserId == uid && ids.Contains(p.Id))
            .Select(p => new { p.Id, p.Permalink, p.RemovedLiveAtUtc, p.ExternalId }).ToListAsync(ct)).ToDictionary(p => p.Id);
        return rows.Select(r =>
        {
            var dto = ToDto(r);
            if (r.PostId is not { } id || !posts.TryGetValue(id, out var post)) return dto;
            dto = dto with { SavedPostId = id };
            if (!r.Success || r.Simulated) return dto;
            if (post.RemovedLiveAtUtc is not null || post.ExternalId != r.ExternalPostId) return dto with { PermalinkHint = null };
            return dto with { PermalinkHint = post.Permalink ?? dto.PermalinkHint };
        }).ToList();
    }

    internal static PublishResultDto ToDto(PublishRecord r) => new(
        r.Id, r.Platform, r.Mode, r.Success, r.Simulated, r.ExternalPostId,
        r.Platform == SocialPlatform.Facebook && r.Success && !r.Simulated && r.ExternalPostId is not null
            ? $"https://www.facebook.com/{r.ExternalPostId}" : null,
        r.Message, r.Reasons, r.TextPreview, r.IsDemoContent,
        new DateTimeOffset(DateTime.SpecifyKind(r.CreatedAtUtc, DateTimeKind.Utc)), r.Unsure);
}
