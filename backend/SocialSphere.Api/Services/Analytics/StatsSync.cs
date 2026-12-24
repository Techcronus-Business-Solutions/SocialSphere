using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Models;
using SocialSphere.Api.Options;
using SocialSphere.Api.Persistence;

namespace SocialSphere.Api.Services.Analytics;

/// <summary>
/// Copies an account's numbers from Facebook and Instagram into SocialSphere: one row per day for the account, and one row per
/// post with its totals so far. The first time it fetches the last 60 days; after that only the days that are new or may still
/// change (Meta can take two days to finish counting). Disconnecting an account deletes all of it.
/// </summary>
public sealed class StatsSync(
    AppDbContext db, CurrentUser current, AccountStore store, MetaGraphClient graph, IOptions<MetaOptions> options, TimeProvider time, ILogger<StatsSync> logger)
{
    /// <summary>Two times the longest period on the Analytics page, so there is something to compare with from the start.</summary>
    private const int FirstDays = 60;
    /// <summary>The newest days are fetched again each time, because Meta may still be counting them.</summary>
    private const int RecountDays = 3;
    private const int PostDays = 60;
    private const int MaxPosts = 60;
    /// <summary>Numbers older than this are deleted.</summary>
    private const int KeepDays = 400;

    public static readonly SocialPlatform[] Both = [SocialPlatform.Facebook, SocialPlatform.Instagram];

    /// <summary>What the Analytics page says about each channel's numbers.</summary>
    public async Task<IReadOnlyList<StatsChannelDto>> ChannelsAsync(CancellationToken ct)
    {
        var uid = current.Id;
        var rows = await db.SocialAccounts.Where(a => a.UserId == uid).ToListAsync(ct);
        return [.. Both.Select(platform =>
        {
            var row = rows.FirstOrDefault(r => r.Platform == platform);
            var account = row is null ? null : store.Read(row);
            var on = account is not null && MetaFeatures.IsOn(platform, MetaFeatures.Insights, account.Verification);
            return new StatsChannelDto(platform, account?.DisplayName, row is not null, on, !on && row is not null && options.Value.Offers(MetaFeatures.Insights) ? MetaFeatures.Insights : null,
                row?.Followers, row?.StatsSyncedAtUtc is { } at ? new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)) : null, on ? row!.StatsError : null);
        })];
    }

    /// <summary>Brings one channel up to date. Does nothing when it isn't connected or doesn't allow statistics.</summary>
    public async Task SyncAsync(SocialPlatform platform, CancellationToken ct)
    {
        var uid = current.Id;
        var row = await db.SocialAccounts.FirstOrDefaultAsync(a => a.UserId == uid && a.Platform == platform, ct);
        if (row is null) return;
        var account = store.Read(row);
        if (!MetaFeatures.IsOn(platform, MetaFeatures.Insights, account.Verification) || store.UnprotectToken(account) is not { } token) return;

        var now = time.GetUtcNow();
        var last = MetaGraphClient.LastWholeDay(now);
        var from = last.AddDays(-(FirstDays - 1));
        var have = (await db.AnalyticsRecords.Where(a => a.UserId == uid && a.Platform == platform && a.PostId == null && !a.IsSample && a.Date >= from).ToListAsync(ct))
            .GroupBy(a => a.Date).ToDictionary(g => g.Key, g => g.First());
        var wanted = Enumerable.Range(0, FirstDays).Select(from.AddDays).Where(d => !have.ContainsKey(d) || d > last.AddDays(-RecountDays)).ToList();

        var days = platform == SocialPlatform.Facebook
            ? await graph.PageDaysAsync(account.AccountId, token, wanted.Min(), last, ct)
            : await graph.InstagramDaysAsync(account.AccountId, token, wanted, ct);
        if (!days.Ok)
        {
            row.StatsError = days.Error;
            // A refused permission or a dead connection won't fix itself within the hour, so it counts as "tried".
            if (days.PermissionDenied) row.StatsSyncedAtUtc = now.UtcDateTime;
            await db.SaveChangesAsync(ct);
            return;
        }
        foreach (var d in days.Items)
        {
            if (!have.TryGetValue(d.Day, out var day))
            {
                day = new AnalyticsRecord { Id = Guid.NewGuid(), UserId = uid, Platform = platform, Date = d.Day, IsSample = false };
                db.AnalyticsRecords.Add(day);
            }
            (day.Reach, day.Impressions, day.Engagements, day.Likes, day.Comments, day.Shares, day.Saves, day.Clicks, day.FollowersGained) =
                (d.Reach, d.Views, d.Engagements, d.Likes, d.Comments, d.Shares, d.Saves, d.Clicks, d.Followers);
        }

        var note = platform == SocialPlatform.Facebook && days.Items.Count == 0 && have.Count == 0
            ? "Facebook gives daily numbers once a Page has about 100 followers. Until then you'll see the numbers for each post."
            : null;
        note = await SyncPostsAsync(platform, account.AccountId, token, now, ct) ?? note;

        if (await graph.FollowersAsync(account.AccountId, token, platform, ct) is { } followers) row.Followers = followers;
        row.StatsSyncedAtUtc = now.UtcDateTime;
        row.StatsError = note;
        await db.SaveChangesAsync(ct);
        await ForgetOldAsync(now, ct);
        logger.LogInformation("The {Platform} statistics are up to date: {Days} days.", platform, days.Items.Count);
    }

    /// <summary>Returns a note for the person when the posts' numbers couldn't be read, otherwise null.</summary>
    private async Task<string?> SyncPostsAsync(SocialPlatform platform, string accountId, string token, DateTimeOffset now, CancellationToken ct)
    {
        var uid = current.Id;
        var since = now.AddDays(-PostDays);
        var (posts, complete) = await graph.PostNumbersAsync(platform, accountId, token, since, MaxPosts, ct);
        if (!posts.Ok) return posts.Error;

        var have = (await db.RemotePosts.Where(p => p.UserId == uid && p.Platform == platform).ToListAsync(ct)).ToDictionary(p => p.ExternalId);
        var ours = await db.Posts.Where(p => p.UserId == uid && p.Platform == platform && p.ExternalId != null).Select(p => new { p.Id, p.ExternalId }).ToListAsync(ct);
        var seen = new HashSet<string>();
        foreach (var p in posts.Items)
        {
            if (p.Id.Length > 120 || !seen.Add(p.Id)) continue;
            if (!have.TryGetValue(p.Id, out var row))
            {
                row = new RemotePost { Id = Guid.NewGuid(), UserId = uid, Platform = platform, ExternalId = p.Id };
                db.RemotePosts.Add(row);
            }
            row.AccountId = accountId;
            // A video published from here is known by its video's ID, which is in the post's link rather than its ID.
            row.PostId = ours.FirstOrDefault(o => o.ExternalId == p.Id || p.Permalink is { } link && link.Contains("/" + o.ExternalId, StringComparison.Ordinal))?.Id;
            row.Kind = p.Kind;
            row.Text = Cut(p.Text, 600);
            row.Permalink = p.Permalink is { Length: <= 500 } l && l.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? l : null;
            row.PublishedAtUtc = p.At.UtcDateTime;
            (row.Reach, row.Views, row.Likes, row.Comments, row.Shares, row.Saves, row.Clicks) = (p.Reach, p.Views, p.Likes, p.Comments, p.Shares, p.Saves, p.Clicks);
            row.HasNumbers = p.HasNumbers;
            row.SyncedAtUtc = now.UtcDateTime;
        }

        // Deleted on Facebook or Instagram means deleted here too. (A story leaves the list after a day without being deleted.)
        if (complete)
            db.RemotePosts.RemoveRange(have.Values.Where(p => p.Kind != "story" && p.PublishedAtUtc >= since.UtcDateTime && !seen.Contains(p.ExternalId)));
        await db.SaveChangesAsync(ct);
        return null;
    }

    private async Task ForgetOldAsync(DateTimeOffset now, CancellationToken ct)
    {
        var uid = current.Id;
        var before = now.UtcDateTime.AddDays(-KeepDays);
        var day = DateOnly.FromDateTime(before);
        db.RemotePosts.RemoveRange(await db.RemotePosts.Where(p => p.UserId == uid && p.PublishedAtUtc < before).ToListAsync(ct));
        db.AnalyticsRecords.RemoveRange(await db.AnalyticsRecords.Where(a => a.UserId == uid && !a.IsSample && a.Date < day).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A post's picture, fetched from Meta when the page shows it. Null when there is none.</summary>
    public async Task<(byte[] Bytes, string ContentType)?> PictureAsync(Guid remotePostId, CancellationToken ct)
    {
        var uid = current.Id;
        var post = await db.RemotePosts.FirstOrDefaultAsync(p => p.Id == remotePostId && p.UserId == uid, ct);
        if (post is null || await store.GetAsync(post.Platform, ct) is not { } account || account.AccountId != post.AccountId || store.UnprotectToken(account) is not { } token) return null;
        return await graph.DownloadPictureAsync(await graph.PostPictureAsync(post.Platform, post.ExternalId, token, ct), ct);
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 1)].TrimEnd() + "…";
}

/// <summary>Fetches statistics in the background: every few hours for everyone, and straight away when somebody asks.</summary>
public sealed class StatsJobs(IServiceScopeFactory scopes, IOptions<MetaOptions> options, TimeProvider time, ILogger<StatsJobs> logger) : BackgroundService
{
    /// <summary>"Update now" does nothing if the numbers were fetched this recently: they can't have changed.</summary>
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _running = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _finished = new();
    private readonly CancellationTokenSource _stop = new();

    public bool IsRunning(Guid userId) => _running.ContainsKey(userId);

    /// <summary>Starts fetching for one person. Returns false when it was done moments ago.</summary>
    /// <param name="always">Fetch even then, for example because an account was just connected.</param>
    public bool Start(Guid userId, bool always = false)
    {
        if (!always && _finished.TryGetValue(userId, out var at) && time.GetUtcNow() - at < Fresh) return false;
        if (_running.TryAdd(userId, time.GetUtcNow())) _ = Task.Run(() => FetchAsync(userId));
        return true;
    }

    private async Task FetchAsync(Guid userId)
    {
        try
        {
            foreach (var platform in StatsSync.Both)
            {
                // Each channel gets a fresh start, so one that fails doesn't stop or spoil the other.
                try
                {
                    using var scope = scopes.CreateScope();
                    scope.ServiceProvider.GetRequiredService<CurrentUser>().RunAs(userId);
                    await scope.ServiceProvider.GetRequiredService<StatsSync>().SyncAsync(platform, _stop.Token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Fetching the {Platform} statistics failed.", platform); }
            }
            _finished[userId] = time.GetUtcNow();
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        finally { _running.TryRemove(userId, out _); }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        stoppingToken.Register(_stop.Cancel);
        var hours = options.Value.EffectiveStatsHours;
        if (hours == 0)
        {
            logger.LogInformation("Statistics are only fetched when somebody asks (Meta:StatsHours = 0).");
            return;
        }
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30));
            do
            {
                try { await RunDueAsync(hours, stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Looking for statistics to fetch failed and will be tried again."); }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Everyone whose numbers are older than the set number of hours, one person after another.</summary>
    private async Task RunDueAsync(int hours, CancellationToken ct)
    {
        List<Guid> users;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var before = time.GetUtcNow().UtcDateTime.AddHours(-hours);
            users = await db.SocialAccounts.Where(a => a.VerificationState == VerificationState.Verified && (a.StatsSyncedAtUtc == null || a.StatsSyncedAtUtc < before))
                .Select(a => a.UserId).Distinct().ToListAsync(ct);
        }
        foreach (var userId in users)
        {
            ct.ThrowIfCancellationRequested();
            if (_running.TryAdd(userId, time.GetUtcNow())) await FetchAsync(userId);
        }
    }
}
