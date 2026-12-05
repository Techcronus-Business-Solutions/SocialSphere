using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Infrastructure;
using SocialSphere.Api.Models;
using SocialSphere.Api.Persistence;
using SocialSphere.Api.Services.Plans;

namespace SocialSphere.Api.Controllers;

/// <summary>A campaign groups related posts around one topic and audience. Always limited to the signed-in user's own campaigns.</summary>
[ApiController]
[Route("api/campaigns")]
public sealed class CampaignsController(AppDbContext db, CurrentUser current, PlanService plans) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<CampaignDto>> List(CancellationToken ct)
    {
        var uid = current.Id;
        var campaigns = await db.Campaigns.Where(c => c.UserId == uid).OrderByDescending(c => c.UpdatedAtUtc).ToListAsync(ct);
        var counts = await CountsAsync(uid, ct);
        return campaigns.Select(c => ToDto(c, counts)).ToList();
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<CampaignDto>> Get(Guid id, CancellationToken ct)
    {
        var uid = current.Id;
        var campaign = await db.Campaigns.FirstOrDefaultAsync(c => c.Id == id && c.UserId == uid, ct);
        return campaign is null ? NotFoundCampaign() : ToDto(campaign, await CountsAsync(uid, ct));
    }

    [HttpPost]
    public async Task<ActionResult<CampaignDto>> Create(CampaignRequest req, CancellationToken ct)
    {
        var uid = current.Id;
        if (await NameTaken(uid, req.Name, null, ct)) return DuplicateName();
        var room = await plans.CheckCanAddCampaignAsync(ct);
        if (!room.Ok) return this.PlanLimited(room);

        var campaign = new Campaign { Id = Guid.NewGuid(), UserId = uid };
        Apply(campaign, req);
        db.Campaigns.Add(campaign);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(Get), new { id = campaign.Id }, ToDto(campaign, new Dictionary<Guid, (int, int)>()));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<CampaignDto>> Update(Guid id, CampaignRequest req, CancellationToken ct)
    {
        var uid = current.Id;
        var campaign = await db.Campaigns.FirstOrDefaultAsync(c => c.Id == id && c.UserId == uid, ct);
        if (campaign is null) return NotFoundCampaign();
        if (await NameTaken(uid, req.Name, id, ct)) return DuplicateName();

        Apply(campaign, req);
        await db.SaveChangesAsync(ct);
        return ToDto(campaign, await CountsAsync(uid, ct));
    }

    /// <summary>Deletes the campaign only. Its posts are kept and simply no longer belong to a campaign.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var uid = current.Id;
        var campaign = await db.Campaigns.FirstOrDefaultAsync(c => c.Id == id && c.UserId == uid, ct);
        if (campaign is null) return NotFoundCampaign();

        var posts = await db.Posts.Where(p => p.UserId == uid && p.CampaignId == id).ToListAsync(ct);
        foreach (var post in posts) post.CampaignId = null;

        db.Campaigns.Remove(campaign);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ------------------------------------------------------------------ helpers

    private ObjectResult NotFoundCampaign() => Problem(title: "That campaign doesn't exist.", statusCode: StatusCodes.Status404NotFound);

    private ObjectResult DuplicateName() =>
        Problem(title: "You already have a campaign with that name. Pick a different name.", statusCode: StatusCodes.Status409Conflict);

    private async Task<bool> NameTaken(Guid uid, string name, Guid? exceptId, CancellationToken ct)
    {
        var lower = name.Trim().ToLower();
        return await db.Campaigns.AnyAsync(c => c.UserId == uid && c.Id != exceptId && c.Name.ToLower() == lower, ct);
    }

    private static void Apply(Campaign c, CampaignRequest req)
    {
        c.Name = req.Name.Trim();
        c.Topic = req.Topic.Trim();
        c.Audience = req.Audience.Trim();
        c.Platform = req.Platform;
        c.Tone = req.Tone;
        c.Objective = string.IsNullOrWhiteSpace(req.Objective) ? null : req.Objective.Trim();
    }

    private async Task<Dictionary<Guid, (int Posts, int Drafts)>> CountsAsync(Guid uid, CancellationToken ct)
    {
        var rows = await db.Posts.Where(p => p.UserId == uid && p.CampaignId != null)
            .Select(p => new { p.CampaignId, p.Status }).ToListAsync(ct);
        return rows.GroupBy(r => r.CampaignId!.Value)
            .ToDictionary(g => g.Key, g => (g.Count(), g.Count(r => r.Status == PostStatus.Draft)));
    }

    private static CampaignDto ToDto(Campaign c, IReadOnlyDictionary<Guid, (int Posts, int Drafts)> counts)
    {
        counts.TryGetValue(c.Id, out var n);
        return new CampaignDto(c.Id, c.Name, c.Topic, c.Audience, c.Platform, c.Tone, c.Objective,
            n.Posts, n.Drafts, c.IsSample, c.CreatedAtUtc.AsUtc(), c.UpdatedAtUtc.AsUtc());
    }
}
