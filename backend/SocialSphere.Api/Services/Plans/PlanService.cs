using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Options;
using SocialSphere.Api.Persistence;
using SocialSphere.Api.Services.Media;
using SocialSphere.Api.Services.Studio;

namespace SocialSphere.Api.Services.Plans;

/// <summary>The answer to "may this user do that?". When not, <see cref="Message"/> is written for the person to read.</summary>
public sealed record PlanCheck(bool Ok, string Message = "", string Limit = "", PlanTier Plan = PlanTier.Demo, PlanTier? UpgradeTo = null)
{
    public static readonly PlanCheck Allowed = new(true);
}

/// <summary>One row of the "Plan &amp; usage" page: how much of a limit is used.</summary>
public sealed record UsageItem(string Key, string Label, int Used, int Limit);

/// <summary>
/// Looks up the signed-in user's plan and applies its limits. One instance per request, so the plan is read from the
/// database once. A refusal always names the plan, the limit, what the user can do and which plan would allow more.
/// </summary>
public sealed class PlanService(
    AppDbContext db,
    CurrentUser current,
    IOptions<OpenAiOptions> openAi,
    IOptions<MediaOptions> media,
    MediaStore store,
    StudioThrottle throttle)
{
    private PlanTier? _tier;

    public async Task<PlanTier> TierAsync(CancellationToken ct)
    {
        if (_tier is { } cached) return cached;
        var uid = current.Id;
        var tier = await db.Users.Where(u => u.Id == uid).Select(u => u.Plan).FirstOrDefaultAsync(ct);
        _tier = tier;
        return tier;
    }

    public async Task<PlanDefinition> PlanAsync(CancellationToken ct) => PlanCatalog.For(await TierAsync(ct));

    /// <summary>Call after the plan was changed during this request.</summary>
    public void Forget() => _tier = null;

    // ------------------------------------------------------------------ AI

    /// <summary>
    /// AI requests allowed per ten minutes. An explicit OpenAI__RequestsPerTenMinutes setting overrides every plan
    /// (handy for testing or for a hard cap on a shared key); otherwise the plan decides.
    /// </summary>
    public async Task<int> AiRequestLimitAsync(CancellationToken ct) =>
        Math.Max(1, openAi.Value.RequestsPerTenMinutes ?? (await PlanAsync(ct)).Limits.AiRequestsPerTenMinutes);

    /// <summary>
    /// Counts one AI request against the user's allowance. Returns (0, "") when it may go ahead, or the seconds to wait
    /// and a sentence to show when the user has used their allowance up.
    /// </summary>
    public async Task<(int WaitSeconds, string Message)> TryUseAiAsync(CancellationToken ct)
    {
        var plan = await PlanAsync(ct);
        var limit = await AiRequestLimitAsync(ct);
        var wait = throttle.TryAcquire(current.Id, limit);
        if (wait == 0) return (0, "");

        var up = PlanCatalog.NextAbove(plan.Tier);
        var allowance = openAi.Value.RequestsPerTenMinutes is not null
            ? $"This server allows {limit} AI requests every 10 minutes."
            : up is null
                ? $"Your {plan.Name} plan allows {limit} AI requests every 10 minutes."
                : $"Your {plan.Name} plan allows {limit} AI requests every 10 minutes ({up.Name} allows {up.Limits.AiRequestsPerTenMinutes}).";
        return (wait, $"That is a lot of AI requests in a short time. Please try again in {wait} seconds. {allowance}");
    }

    public async Task<PlanCheck> CheckIdeaCountAsync(int count, CancellationToken ct)
    {
        var plan = await PlanAsync(ct);
        var max = plan.Limits.IdeasPerGeneration;
        if (count <= max) return PlanCheck.Allowed;
        return Blocked(plan, "ideas",
            $"Your {plan.Name} plan writes up to {max} {Plural(max, "idea")} at a time. Ask for {max} or fewer",
            x => $"up to {x.IdeasPerGeneration} ideas at a time");
    }

    // ------------------------------------------------------------------ content counts

    /// <param name="howMany">2 for a post that is made for both channels at once.</param>
    public async Task<PlanCheck> CheckCanAddPostAsync(CancellationToken ct, int howMany = 1)
    {
        var plan = await PlanAsync(ct);
        var uid = current.Id;
        var used = await db.Posts.CountAsync(p => p.UserId == uid, ct);
        if (used + howMany <= plan.Limits.Posts) return PlanCheck.Allowed;
        return Blocked(plan, "posts",
            $"Your {plan.Name} plan keeps up to {plan.Limits.Posts:N0} posts and you already have {used:N0}. Delete a post to free a spot",
            x => $"up to {x.Posts:N0} posts");
    }

    public async Task<PlanCheck> CheckCanAddCampaignAsync(CancellationToken ct)
    {
        var plan = await PlanAsync(ct);
        var uid = current.Id;
        var used = await db.Campaigns.CountAsync(c => c.UserId == uid, ct);
        if (used < plan.Limits.Campaigns) return PlanCheck.Allowed;
        return Blocked(plan, "campaigns",
            $"Your {plan.Name} plan includes up to {plan.Limits.Campaigns:N0} campaigns and you already have {used:N0}. Delete a campaign to free a spot",
            x => $"up to {x.Campaigns:N0} campaigns");
    }

    /// <summary>Whether another picture may be stored. <paramref name="stored"/> is how many the user has now.</summary>
    public async Task<PlanCheck> CheckCanAddPictureAsync(int stored, CancellationToken ct)
    {
        var plan = await PlanAsync(ct);
        if (stored < plan.Limits.Pictures) return PlanCheck.Allowed;
        return Blocked(plan, "pictures",
            $"Your {plan.Name} plan stores up to {plan.Limits.Pictures:N0} pictures and you already have {stored:N0}. Remove a picture from a post or delete a post to free a spot",
            x => $"up to {x.Pictures:N0} pictures");
    }

    /// <summary>Whether another video may be stored. <paramref name="stored"/> is how many the user has now.</summary>
    public async Task<PlanCheck> CheckCanAddVideoAsync(int stored, CancellationToken ct)
    {
        var plan = await PlanAsync(ct);
        if (stored < plan.Limits.Videos) return PlanCheck.Allowed;
        return Blocked(plan, "videos",
            $"Your {plan.Name} plan stores up to {plan.Limits.Videos:N0} {Plural(plan.Limits.Videos, "video")} and you already have {stored:N0}. Delete a post or story that uses a video to free a spot",
            x => $"up to {x.Videos:N0} videos");
    }

    /// <summary>
    /// Whether a video of this size is within the plan. A video can also be too big for the server's own setting; that is
    /// not a plan matter, so it is allowed here and the caller refuses it with a plain "too large" message instead.
    /// </summary>
    public async Task<PlanCheck> CheckVideoSizeAsync(long sizeBytes, long serverMaxBytes, CancellationToken ct)
    {
        var plan = await PlanAsync(ct);
        var planMax = plan.Limits.MaxVideoMb * 1_048_576L;
        if (sizeBytes <= planMax || planMax >= serverMaxBytes) return PlanCheck.Allowed;

        // Point at the smallest bigger plan whose limit really would take this file.
        var bigger = PlanCatalog.All.FirstOrDefault(p => p.Tier > plan.Tier && p.Limits.MaxVideoMb * 1_048_576L >= sizeBytes && p.Limits.MaxVideoMb * 1_048_576L <= serverMaxBytes);
        return Blocked(plan, "videoSize",
            $"That video is {sizeBytes / 1_048_576.0:0.#} MB and your {plan.Name} plan accepts videos up to {plan.Limits.MaxVideoMb} MB. Choose a smaller video",
            x => $"videos up to {x.MaxVideoMb} MB", bigger);
    }

    public async Task<PlanCheck> CheckCanAddStoryAsync(CancellationToken ct)
    {
        var plan = await PlanAsync(ct);
        var uid = current.Id;
        var used = await db.Stories.CountAsync(s => s.UserId == uid, ct);
        if (used < plan.Limits.Stories) return PlanCheck.Allowed;
        return Blocked(plan, "stories",
            $"Your {plan.Name} plan keeps up to {plan.Limits.Stories:N0} {Plural(plan.Limits.Stories, "story", "stories")} and you already have {used:N0}. Delete a story to free a spot",
            x => $"up to {x.Stories:N0} stories");
    }

    /// <summary>Whether a story may have this many slides.</summary>
    public async Task<PlanCheck> CheckSlideCountAsync(int slides, CancellationToken ct)
    {
        var plan = await PlanAsync(ct);
        var max = plan.Limits.SlidesPerStory;
        if (slides <= max) return PlanCheck.Allowed;
        return Blocked(plan, "slidesPerStory",
            $"Your {plan.Name} plan allows up to {max} slides in a story and this one has {slides}. Remove a slide",
            x => $"up to {x.SlidesPerStory} slides per story");
    }

    /// <summary>
    /// Whether a post or story may be scheduled for <paramref name="whenUtc"/>: not too far ahead, and not too many scheduled at once.
    /// Moving a post that is already scheduled does not count it twice.
    /// </summary>
    public async Task<PlanCheck> CheckCanScheduleAsync(Guid postId, DateTime whenUtc, DateTimeOffset now, CancellationToken ct)
    {
        var plan = await PlanAsync(ct);
        var l = plan.Limits;

        if (whenUtc > now.UtcDateTime.AddDays(l.ScheduleDays))
            return Blocked(plan, "scheduleDays",
                $"Your {plan.Name} plan schedules up to {l.ScheduleDays} days ahead. Pick an earlier date",
                x => $"up to {x.ScheduleDays} days ahead");

        var uid = current.Id;
        var scheduled = await db.Posts.CountAsync(p => p.UserId == uid && p.Status == PostStatus.Scheduled && p.Id != postId, ct)
                        + await db.Stories.CountAsync(s => s.UserId == uid && s.Status == PostStatus.Scheduled && s.Id != postId, ct);
        if (scheduled >= l.ScheduledPosts)
            return Blocked(plan, "scheduledPosts",
                $"Your {plan.Name} plan can have up to {l.ScheduledPosts:N0} posts scheduled at once and {scheduled:N0} already are. Unschedule one first",
                x => $"up to {x.ScheduledPosts:N0} scheduled at once");

        return PlanCheck.Allowed;
    }

    // ------------------------------------------------------------------ publishing

    public async Task<bool> AllowsLivePublishingAsync(CancellationToken ct) => (await PlanAsync(ct)).Limits.LivePublishing;

    // ------------------------------------------------------------------ usage

    /// <summary>What the user has used of each countable limit, for the "Plan &amp; usage" page.</summary>
    public async Task<IReadOnlyList<UsageItem>> UsageAsync(CancellationToken ct)
    {
        var plan = await PlanAsync(ct);
        var l = plan.Limits;
        var uid = current.Id;

        var posts = await db.Posts.CountAsync(p => p.UserId == uid, ct);
        var scheduled = await db.Posts.CountAsync(p => p.UserId == uid && p.Status == PostStatus.Scheduled, ct)
                        + await db.Stories.CountAsync(s => s.UserId == uid && s.Status == PostStatus.Scheduled, ct);
        var campaigns = await db.Campaigns.CountAsync(c => c.UserId == uid, ct);
        var stories = await db.Stories.CountAsync(s => s.UserId == uid, ct);

        return
        [
            new("posts", "Posts", posts, l.Posts),
            new("scheduledPosts", "Scheduled at once", scheduled, l.ScheduledPosts),
            new("campaigns", "Campaigns", campaigns, l.Campaigns),
            new("pictures", "Pictures", store.CountImages(uid), media.Value.MaxFilesPerUser is { } cap ? Math.Min(cap, l.Pictures) : l.Pictures),
            new("videos", "Videos", store.CountVideos(uid), l.Videos),
            new("stories", "Stories", stories, l.Stories),
            new("ai", "AI requests (last 10 minutes)", throttle.RecentCount(uid), await AiRequestLimitAsync(ct)),
        ];
    }

    // ------------------------------------------------------------------ wording

    private static PlanCheck Blocked(PlanDefinition plan, string limit, string what, Func<PlanLimits, string> bigger, PlanDefinition? upgrade = null)
    {
        var up = upgrade ?? PlanCatalog.NextAbove(plan.Tier);
        var message = up is null ? $"{what}." : $"{what}, or upgrade to {up.Name} ({bigger(up.Limits)}).";
        return new PlanCheck(false, message, limit, plan.Tier, up?.Tier);
    }

    private static string Plural(int n, string word, string? plural = null) => n == 1 ? word : plural ?? word + "s";
}
