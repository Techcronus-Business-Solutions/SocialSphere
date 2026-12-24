using System.Text.Json;
using SocialSphere.Api.Infrastructure;
using SocialSphere.Api.Models;

namespace SocialSphere.Api.Services;

/// <summary>One day of an account's numbers. Facebook and Instagram both count a day from midnight to midnight Pacific time.</summary>
public sealed record DayNumbers(DateOnly Day)
{
    public int Reach { get; set; }
    public int Views { get; set; }
    public int Engagements { get; set; }
    public int Likes { get; set; }
    public int Comments { get; set; }
    public int Shares { get; set; }
    public int Saves { get; set; }
    public int Clicks { get; set; }
    /// <summary>New followers minus those who left.</summary>
    public int Followers { get; set; }
}

/// <summary>A post on the Page or Instagram account, wherever it was made, with its numbers so far.</summary>
/// <param name="HasNumbers">False when Meta gives no reach for it (too new, or too few people saw it). Likes and comments are still right.</param>
public sealed record PostNumbers(
    string Id, string Kind, string Text, string? Permalink, DateTimeOffset At,
    int Reach, int Views, int Likes, int Comments, int Shares, int Saves, int Clicks, bool HasNumbers);

public sealed partial class MetaGraphClient
{
    // ================================================================== days

    private static readonly TimeZoneInfo Pacific = TimeZones.FindOrUtc("America/Los_Angeles");

    /// <summary>The last whole day Meta has finished counting.</summary>
    public static DateOnly LastWholeDay(DateTimeOffset now) => TimeZones.LocalDate(now.UtcDateTime, Pacific).AddDays(-1);

    private static long Midnight(DateOnly day) => new DateTimeOffset(TimeZones.ToUtc(day, TimeOnly.MinValue, Pacific)).ToUnixTimeSeconds();

    private static readonly IReadOnlyDictionary<string, Action<DayNumbers, int>> PageDayMetrics = new Dictionary<string, Action<DayNumbers, int>>
    {
        ["page_total_media_view_unique"] = (d, v) => d.Reach = v,
        ["page_media_view"] = (d, v) => d.Views = v,
        ["page_post_engagements"] = (d, v) => d.Engagements = v,
        ["page_daily_follows_unique"] = (d, v) => d.Followers += v,
        ["page_daily_unfollows_unique"] = (d, v) => d.Followers -= v,
    };

    /// <summary>
    /// A Page's numbers for each day from <paramref name="from"/> to <paramref name="to"/>. An empty list means Facebook gives none
    /// for this Page (it doesn't for very small Pages).
    /// </summary>
    public async Task<RemoteList<DayNumbers>> PageDaysAsync(string pageId, string token, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var days = new Dictionary<DateOnly, DayNumbers>();
        // Facebook answers at most 90 days at a time.
        for (var start = from; start <= to; start = start.AddDays(90))
        {
            var end = start.AddDays(89) < to ? start.AddDays(89) : to;
            var span = $"period=day&since={Midnight(start)}&until={Midnight(end.AddDays(1))}";
            var (results, failed) = await MetricsAsync($"{Uri.EscapeDataString(pageId)}/insights?{span}", [.. PageDayMetrics.Keys], token, "Facebook", ct);
            if (failed is not null) return RemoteList<DayNumbers>.Failed(failed);
            foreach (var item in results.SelectMany(Items))
                if (PageDayMetrics.TryGetValue(Str(item, "name") ?? "", out var set)) PerDay(item, days, set, start, end);
        }
        return RemoteList<DayNumbers>.From([.. days.Values.OrderBy(d => d.Day)]);
    }

    private static readonly IReadOnlyDictionary<string, Action<DayNumbers, int>> InstagramDayMetrics = new Dictionary<string, Action<DayNumbers, int>>
    {
        ["views"] = (d, v) => d.Views = v,
        ["total_interactions"] = (d, v) => d.Engagements = v,
        ["likes"] = (d, v) => d.Likes = v,
        ["comments"] = (d, v) => d.Comments = v,
        ["shares"] = (d, v) => d.Shares = v,
        ["saves"] = (d, v) => d.Saves = v,
        ["profile_links_taps"] = (d, v) => d.Clicks = v,
    };

    /// <summary>
    /// An Instagram account's numbers for the given days. Instagram reports reach day by day, but everything else only as one total
    /// for a stretch of time, so those are asked for one day at a time, a few days side by side.
    /// </summary>
    public async Task<RemoteList<DayNumbers>> InstagramDaysAsync(string igUserId, string token, IReadOnlyList<DateOnly> wanted, CancellationToken ct)
    {
        if (wanted.Count == 0) return RemoteList<DayNumbers>.From([]);
        var ig = Uri.EscapeDataString(igUserId);
        var days = wanted.Distinct().ToDictionary(d => d, d => new DayNumbers(d));
        var first = wanted.Min();
        var last = wanted.Max();

        // Reach: at most 30 days in one answer.
        for (var start = first; start <= last; start = start.AddDays(30))
        {
            var end = start.AddDays(29) < last ? start.AddDays(29) : last;
            var res = await GetAsync($"{ig}/insights?metric=reach&period=day&since={Midnight(start)}&until={Midnight(end.AddDays(1))}", token, ct, "Instagram", Act.Numbers);
            if (!res.Ok) return RemoteList<DayNumbers>.Failed(res);
            foreach (var item in Items(res.Body!.Value))
                PerDay(item, days, (d, v) => d.Reach = v, start, end, onlyKnown: true);
        }

        // The newest day shows which of the other numbers this account has; the rest of the days ask for only those.
        var known = InstagramDayMetrics.Keys.ToList();
        var problem = await OneDayAsync(days[last], known);
        if (problem is not null) return RemoteList<DayNumbers>.Failed(problem);

        using var slots = new SemaphoreSlim(4);
        var failures = await Task.WhenAll(days.Values.Where(d => d.Day != last).Select(async d =>
        {
            await slots.WaitAsync(ct);
            try { return await OneDayAsync(d, known); }
            finally { slots.Release(); }
        }));
        return failures.FirstOrDefault(f => f is not null) is { } bad ? RemoteList<DayNumbers>.Failed(bad) : RemoteList<DayNumbers>.From([.. days.Values.OrderBy(d => d.Day)]);

        async Task<GraphResult?> OneDayAsync(DayNumbers day, List<string> metrics)
        {
            var span = $"period=day&metric_type=total_value&since={Midnight(day.Day)}&until={Midnight(day.Day.AddDays(1))}";
            var (results, failed) = await MetricsAsync($"{ig}/insights?{span}", metrics, token, "Instagram", ct);
            if (failed is not null) return failed;
            foreach (var item in results.SelectMany(Items))
                if (InstagramDayMetrics.TryGetValue(Str(item, "name") ?? "", out var set) && Total(item) is { } v) set(day, v);

            // Followers gained and lost come split in two, and not at all for accounts with fewer than 100 followers. Missing is fine.
            var follows = await GetAsync($"{ig}/insights?metric=follows_and_unfollows&breakdown=follow_type&{span}", token, ct, "Instagram", Act.Numbers);
            if (follows.Ok)
                foreach (var (kind, value) in Items(follows.Body!.Value).SelectMany(Breakdown))
                    day.Followers += kind switch { "FOLLOWER" => value, "NON_FOLLOWER" => -value, _ => 0 };
            return null;
        }
    }

    /// <summary>
    /// Asks for several numbers at once. Meta retires some from time to time, and one it no longer knows makes the whole call fail;
    /// then they are asked for one by one, and the ones that work are kept (and stay in <paramref name="metrics"/> for next time).
    /// </summary>
    private async Task<(List<JsonElement> Results, GraphResult? Failed)> MetricsAsync(string path, List<string> metrics, string token, string platform, CancellationToken ct)
    {
        if (metrics.Count == 0) return ([], null);
        var all = await GetAsync($"{path}&metric={string.Join(',', metrics)}", token, ct, platform, Act.Numbers);
        if (all.Ok) return ([all.Body!.Value], null);
        if (all.Code != 100 || metrics.Count == 1) return ([], all);

        var found = new List<JsonElement>();
        var works = new List<string>();
        foreach (var m in metrics)
        {
            var one = await GetAsync($"{path}&metric={m}", token, ct, platform, Act.Numbers);
            if (one.Ok) { found.Add(one.Body!.Value); works.Add(m); }
            else if (one.Code != 100) return ([], one);
        }
        if (works.Count == 0) return ([], all);
        logger.LogWarning("{Platform} no longer reports: {Metrics}. The other statistics still work.", platform, string.Join(", ", metrics.Except(works)));
        metrics.Clear();
        metrics.AddRange(works);
        return (found, null);
    }

    /// <summary>Spreads one number's daily values over the days. Meta stamps each value with the midnight that ends its day.</summary>
    private static void PerDay(JsonElement item, Dictionary<DateOnly, DayNumbers> days, Action<DayNumbers, int> set, DateOnly from, DateOnly to, bool onlyKnown = false)
    {
        if (!item.TryGetProperty("values", out var values) || values.ValueKind != JsonValueKind.Array) return;
        foreach (var v in values.EnumerateArray())
        {
            if (Str(v, "end_time") is null) continue;
            var day = TimeZones.LocalDate(When(v, "end_time").UtcDateTime.AddHours(-12), Pacific);
            if (day < from || day > to) continue;
            if (!days.TryGetValue(day, out var row))
            {
                if (onlyKnown) continue;
                days[day] = row = new DayNumbers(day);
            }
            set(row, Number(v, "value"));
        }
    }

    /// <summary>One number for a whole stretch of time or for a post: {"total_value":{"value":5}} or {"values":[{"value":5}]}.</summary>
    private static int? Total(JsonElement item)
    {
        if (item.TryGetProperty("total_value", out var total) && total.ValueKind == JsonValueKind.Object && total.TryGetProperty("value", out _)) return Number(total, "value");
        return item.TryGetProperty("values", out var values) && values.ValueKind == JsonValueKind.Array && values.GetArrayLength() > 0 ? Number(values[0], "value") : null;
    }

    private static IEnumerable<(string Kind, int Value)> Breakdown(JsonElement item)
    {
        if (!item.TryGetProperty("total_value", out var total) || total.ValueKind != JsonValueKind.Object
            || !total.TryGetProperty("breakdowns", out var parts) || parts.ValueKind != JsonValueKind.Array) yield break;
        foreach (var part in parts.EnumerateArray())
            if (part.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
                foreach (var r in results.EnumerateArray())
                    if (r.TryGetProperty("dimension_values", out var names) && names.ValueKind == JsonValueKind.Array && names.GetArrayLength() > 0)
                        yield return (AsText(names[0]) ?? "", Number(r, "value"));
    }

    // ================================================================== posts

    private const string PagePostFields = "id,message,created_time,permalink_url,attachments.limit(1){media_type},shares,reactions.summary(total_count).limit(0),comments.summary(total_count).limit(0)";
    private static readonly string[] PagePostMetrics = ["post_total_media_view_unique", "post_media_view", "post_clicks"];
    private static readonly string[] InstagramPostMetrics = ["reach", "views", "saved", "shares", "total_interactions"];
    private static readonly string[] InstagramStoryMetrics = ["reach", "views", "replies", "shares"];

    /// <summary>
    /// The newest posts since a date with their numbers. Also says whether the list is complete back to that date, so posts that are
    /// missing from it are known to be deleted.
    /// </summary>
    public async Task<(RemoteList<PostNumbers> Posts, bool Complete)> PostNumbersAsync(SocialPlatform platform, string accountId, string token, DateTimeOffset since, int max, CancellationToken ct)
    {
        var name = platform.ToString();
        var id = Uri.EscapeDataString(accountId);
        var res = platform == SocialPlatform.Facebook
            ? await GetAsync($"{id}/published_posts?fields={PagePostFields}&since={since.ToUnixTimeSeconds()}&limit={max}", token, ct, name, Act.Numbers)
            : await GetAsync($"{id}/media?fields=id,caption,media_type,media_product_type,permalink,timestamp,like_count,comments_count&limit={max}", token, ct, name, Act.Numbers);
        if (!res.Ok) return (RemoteList<PostNumbers>.Failed(res), false);

        var rows = Items(res.Body!.Value).ToList();
        var complete = rows.Count < max || (platform == SocialPlatform.Instagram && rows.Count > 0 && When(rows[^1], "timestamp") < since);
        var posts = (platform == SocialPlatform.Facebook ? rows.Select(PagePost) : rows.Select(InstagramPost)).Where(p => p.At >= since && p.Id.Length > 0).ToList();

        if (platform == SocialPlatform.Instagram)
        {
            // Stories are only listed (and only have numbers) while they are up, so they are noted whenever they are seen.
            var stories = await GetAsync($"{id}/stories?fields=id,caption,media_type,permalink,timestamp,like_count,comments_count", token, ct, name, Act.Numbers);
            if (stories.Ok) posts.AddRange(Items(stories.Body!.Value).Select(s => InstagramPost(s) with { Kind = "story", Comments = 0 }));
        }

        using var slots = new SemaphoreSlim(4);
        var full = await Task.WhenAll(posts.Select(async p =>
        {
            await slots.WaitAsync(ct);
            try { return await WithNumbersAsync(p, platform, token, ct); }
            finally { slots.Release(); }
        }));
        return (RemoteList<PostNumbers>.From(full), complete);
    }

    /// <summary>Adds reach, views and so on. A post Meta has no numbers for is kept as it is.</summary>
    private async Task<PostNumbers> WithNumbersAsync(PostNumbers p, SocialPlatform platform, string token, CancellationToken ct)
    {
        List<string> metrics = platform == SocialPlatform.Facebook ? [.. PagePostMetrics] : p.Kind == "story" ? [.. InstagramStoryMetrics] : [.. InstagramPostMetrics];
        var (results, failed) = await MetricsAsync($"{Uri.EscapeDataString(p.Id)}/insights?period=lifetime", metrics, token, platform.ToString(), ct);
        if (failed is not null) return p;
        var got = false;
        foreach (var item in results.SelectMany(Items))
        {
            if (Total(item) is not { } v) continue;
            got = true;
            p = Str(item, "name") switch
            {
                "post_total_media_view_unique" or "reach" => p with { Reach = v },
                "post_media_view" or "views" => p with { Views = v },
                "post_clicks" => p with { Clicks = v },
                "saved" => p with { Saves = v },
                "shares" => p with { Shares = v },
                "replies" => p with { Comments = v },
                _ => p
            };
        }
        return p with { HasNumbers = got };
    }

    private static PostNumbers PagePost(JsonElement m)
    {
        var kind = Under(m, "attachments").Select(a => Str(a, "media_type")).FirstOrDefault() switch
        {
            "album" => "album",
            "video" => (Str(m, "permalink_url") ?? "").Contains("/reel/", StringComparison.OrdinalIgnoreCase) ? "reel" : "video",
            "photo" => "photo",
            _ => "text"
        };
        return new PostNumbers(Str(m, "id") ?? "", kind, Str(m, "message") ?? "", Str(m, "permalink_url"), When(m, "created_time"), 0, 0,
            Count(m, "reactions"), Count(m, "comments"), m.TryGetProperty("shares", out var s) ? Number(s, "count") : 0, 0, 0, false);

        static int Count(JsonElement e, string field) => e.TryGetProperty(field, out var f) && f.ValueKind == JsonValueKind.Object && f.TryGetProperty("summary", out var sum) ? Number(sum, "total_count") : 0;
    }

    private static PostNumbers InstagramPost(JsonElement m)
    {
        var kind = Str(m, "media_product_type") == "REELS" ? "reel" : Str(m, "media_type") switch { "CAROUSEL_ALBUM" => "album", "VIDEO" => "video", _ => "photo" };
        return new PostNumbers(Str(m, "id") ?? "", kind, Str(m, "caption") ?? "", Str(m, "permalink"), When(m, "timestamp"), 0, 0,
            Number(m, "like_count"), Number(m, "comments_count"), 0, 0, 0, false);
    }

    /// <summary>How many followers the account has now, or null when Meta didn't say.</summary>
    public async Task<int?> FollowersAsync(string accountId, string token, SocialPlatform platform, CancellationToken ct)
    {
        var res = await GetAsync($"{Uri.EscapeDataString(accountId)}?fields=followers_count", token, ct, platform.ToString(), Act.Numbers);
        return res.Ok && res.Body!.Value.TryGetProperty("followers_count", out _) ? Number(res.Body.Value, "followers_count") : null;
    }

    /// <summary>The address of a post's picture (a video's cover), on Meta's picture servers. It stops working after a while, so it is never stored.</summary>
    public async Task<string?> PostPictureAsync(SocialPlatform platform, string postId, string token, CancellationToken ct)
    {
        var res = await GetAsync($"{Uri.EscapeDataString(postId)}?fields={(platform == SocialPlatform.Facebook ? "full_picture" : "media_type,media_url,thumbnail_url")}", token, ct, platform.ToString(), Act.Numbers);
        if (!res.Ok) return null;
        var b = res.Body!.Value;
        return platform == SocialPlatform.Facebook ? Str(b, "full_picture") : Str(b, "thumbnail_url") ?? (Str(b, "media_type") == "VIDEO" ? null : Str(b, "media_url"));
    }
}
