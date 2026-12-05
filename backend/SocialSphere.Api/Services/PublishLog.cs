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

        return rows.Select(r => new PublishResultDto(
            r.Id, r.Platform, r.Mode, r.Success, r.Simulated, r.ExternalPostId,
            // A Facebook post id is enough to build a link; Instagram's permalink needs another API call.
            r.Platform == SocialPlatform.Facebook && r.Success && !r.Simulated && r.ExternalPostId is not null
                ? $"https://www.facebook.com/{r.ExternalPostId}" : null,
            r.Message, r.Reasons, r.TextPreview, r.IsDemoContent,
            new DateTimeOffset(DateTime.SpecifyKind(r.CreatedAtUtc, DateTimeKind.Utc)))).ToList();
    }
}
