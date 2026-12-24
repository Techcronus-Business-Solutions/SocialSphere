using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Infrastructure;
using SocialSphere.Api.Models;
using SocialSphere.Api.Options;
using SocialSphere.Api.Persistence;
using SocialSphere.Api.Services.Media;

namespace SocialSphere.Api.Services;

/// <summary>
/// The Profiles page. For Facebook it reads the connected Page's details and settings, changes them, and keeps the old value of
/// everything it changes so it can be undone. For Instagram, which lets apps read a profile but not change it, it keeps the
/// text the person is about to put in place and checks the live profile against it.
///
/// Changes go through the same gate as publishing: the account must be verified, live posting switched on, and the plan has to
/// include real accounts. Otherwise the page can be looked at but not changed.
/// </summary>
public sealed class ProfileService(
    AppDbContext db,
    CurrentUser current,
    AccountStatusService accounts,
    AccountStore store,
    MetaGraphClient graph,
    MediaStore media,
    PublicImageLinks links,
    IOptions<MetaOptions> options,
    TimeProvider time)
{
    private const string PictureField = "picture";
    private const string CoverField = "cover";

    /// <summary>An answer that couldn't be given, with a sentence for the person and an HTTP status.</summary>
    public sealed class Refused(string message, int status = 409) : Exception(message)
    {
        public int Status { get; } = status;
    }

    // ================================================================== Facebook

    public async Task<FacebookProfileDto> FacebookAsync(CancellationToken ct)
    {
        var (status, account) = await accounts.GetWithAccountAsync(SocialPlatform.Facebook, ct);
        var token = account is null ? null : store.UnprotectToken(account);
        if (account is null || token is null)
            return Empty("Connect your Facebook Page to see and edit its details here.");

        var read = await graph.GetPageDetailsAsync(account.AccountId, token, ct);
        if (!read.Ok) return Empty(read.Error ?? "We couldn't read your Page right now. Please try again in a moment.", connected: true);
        var page = read.Body!.Value;

        var allowed = MetaFeatures.IsOn(SocialPlatform.Facebook, MetaFeatures.Profile, account.Verification);
        var why = status.PublishMode != PublishMode.Live ? NotLive(status)
            : !allowed ? "Turn on “Page details and settings” to edit your Page from here." : null;

        var fields = PageFields.Details.Select(f => Describe(f, PageFields.Read(f, page))).ToList();
        var settings = new List<PageFieldDto>();
        if (allowed)
        {
            var (_, found) = await graph.GetPageSettingsAsync(account.AccountId, token, ct);
            settings = [.. PageFields.Settings.Where(f => found.ContainsKey(f.Key)).Select(f => Describe(f, PageFields.ReadSetting(f, found[f.Key])))];
        }

        var hasPicture = page.TryGetProperty("picture", out var pic) && pic.TryGetProperty("data", out var pd) && !(pd.TryGetProperty("is_silhouette", out var none) && none.ValueKind == JsonValueKind.True);
        var hasCover = page.TryGetProperty("cover", out var cover) && cover.ValueKind == JsonValueKind.Object;
        var missing = new List<string>();
        if (!hasPicture) missing.Add("Profile picture");
        if (!hasCover) missing.Add("Cover photo");
        missing.AddRange(PageFields.Details.Where(f => f.Core && fields.First(d => d.Key == f.Key).Value.Length == 0).Select(f => f.Label));
        var total = PageFields.Details.Count(f => f.Core) + 2;

        return new FacebookProfileDto(true, why is null, why, why is not null && status.PublishMode == PublishMode.Live && options.Value.Offers(MetaFeatures.Profile) ? MetaFeatures.Profile : null,
            Text(page, "name"), Text(page, "username"), Text(page, "link"), Text(page, "category"),
            int.TryParse(Text(page, "followers_count") ?? Text(page, "fan_count"), out var n) ? n : 0,
            Text(page, "verification_status") is "blue_verified" or "gray_verified", hasPicture, hasCover,
            CanChangeCover: why is null && MetaFeatures.IsOn(SocialPlatform.Facebook, MetaFeatures.Cover, account.Verification),
            fields, settings, missing, (int)Math.Round((total - missing.Count) * 100.0 / total), await HistoryAsync(account.AccountId, ct));
    }

    private static FacebookProfileDto Empty(string why, bool connected = false) =>
        new(connected, false, why, null, null, null, null, null, 0, false, false, false, false, [], [], [], 0, []);

    private static PageFieldDto Describe(PageFields.Field f, string value) => new(f.Key, f.Label, f.Help, f.Kind, f.Group, value, f.Max, f.Choices, f.Warn);

    /// <summary>Changes details of the Page, one at a time, so one that Facebook refuses doesn't take the others down with it.</summary>
    public async Task<(List<string> Saved, Dictionary<string, string> Failed)> SaveDetailsAsync(IReadOnlyDictionary<string, string?> changes, CancellationToken ct)
    {
        var (account, token) = await OpenPageAsync(ct);
        var read = await graph.GetPageDetailsAsync(account.AccountId, token, ct);
        if (!read.Ok) throw new Refused(read.Error!, 502);

        var saved = new List<string>();
        var failed = new Dictionary<string, string>();
        foreach (var (key, raw) in changes)
        {
            if (PageFields.Detail(key) is not { } f) { failed[key] = "This can't be changed here."; continue; }
            // Emptying an address or the opening hours is done by sending nothing at all.
            var (value, error) = string.IsNullOrWhiteSpace(raw) && f.Kind is "address" or "hours" ? ("", null) : PageFields.Check(f, raw);
            if (error is not null) { failed[key] = error; continue; }

            var before = PageFields.Read(f, read.Body!.Value);
            if (before == value) { saved.Add(key); continue; }
            var res = await graph.UpdatePageAsync(account.AccountId, PageFields.Write(f, value!), token, ct);
            if (!res.Ok) { failed[key] = res.Error!; continue; }
            saved.Add(key);
            await RememberAsync(account.AccountId, key, f.Label, before, value, false, ct);
        }
        return (saved, failed);
    }

    /// <summary>Changes one setting of the Page.</summary>
    public async Task SaveSettingAsync(string key, string? raw, CancellationToken ct)
    {
        var f = PageFields.Setting(key) ?? throw new Refused("That setting can't be changed here.", 404);
        var (value, error) = PageFields.Check(f, raw);
        if (error is not null) throw new Refused(error, 400);
        var (account, token) = await OpenPageAsync(ct);

        var (read, found) = await graph.GetPageSettingsAsync(account.AccountId, token, ct);
        if (!read.Ok) throw new Refused(read.Error!, 502);
        if (!found.TryGetValue(key, out var now)) throw new Refused("Your Page doesn't have this setting.", 404);
        var before = PageFields.ReadSetting(f, now);
        if (before == value) return;

        var res = await graph.SetPageSettingAsync(account.AccountId, key, PageFields.WriteSetting(f, value!), token, ct);
        if (!res.Ok) throw new Refused(res.Error!, 502);
        await RememberAsync(account.AccountId, "setting:" + key, f.Label, before, value, false, ct);
    }

    public async Task SetPictureAsync(string imageName, CancellationToken ct)
    {
        var (account, token) = await OpenPageAsync(ct);
        var res = await graph.SetPagePictureAsync(account.AccountId, Picture(imageName), token, ct);
        if (!res.Ok) throw new Refused(res.Error!, 502);
        // Facebook doesn't say which photo was the profile picture before, so this one can't be undone from here.
        await RememberAsync(account.AccountId, PictureField, "Profile picture", null, "A new picture", false, ct);
    }

    public async Task SetCoverAsync(string imageName, CancellationToken ct)
    {
        var (account, token) = await OpenPageAsync(ct);
        if (!MetaFeatures.IsOn(SocialPlatform.Facebook, MetaFeatures.Cover, account.Verification))
            throw new Refused("Turn on “Cover photo” on the Social accounts page first. Facebook asks for that one separately.");
        var before = await CoverIdAsync(account.AccountId, token, ct);
        var (res, photo) = await graph.SetPageCoverAsync(account.AccountId, Picture(imageName), token, ct);
        if (!res.Ok) throw new Refused(res.Error!, 502);
        await RememberAsync(account.AccountId, CoverField, "Cover photo", before, photo, false, ct);
    }

    private async Task<string?> CoverIdAsync(string pageId, string token, CancellationToken ct)
    {
        var read = await graph.GetPageDetailsAsync(pageId, token, ct);
        return read.Ok && read.Body!.Value.TryGetProperty("cover", out var c) && c.ValueKind == JsonValueKind.Object ? Text(c, "cover_id") ?? Text(c, "id") : null;
    }

    private SendItem Picture(string name)
    {
        if (!MediaStore.IsImageName(name) || !media.Exists(current.Id, name)) throw new Refused("That picture isn't available any more. Upload it again.", 404);
        return SendItems.From(media, links, current.Id, name, null, null, needsLink: true);
    }

    /// <summary>Puts back what was there before a change.</summary>
    public async Task UndoAsync(Guid id, CancellationToken ct)
    {
        var uid = current.Id;
        var change = await db.ProfileChanges.FirstOrDefaultAsync(c => c.Id == id && c.UserId == uid, ct) ?? throw new Refused("That change doesn't exist.", 404);
        var (account, token) = await OpenPageAsync(ct);
        if (change.AccountId != account.AccountId) throw new Refused("That change was made on another Page.");
        if (!CanUndo(change)) throw new Refused("This change can't be undone from here.");

        MetaGraphClient.GraphResult res;
        if (change.Field == CoverField)
            res = await graph.UpdatePageAsync(account.AccountId, new Dictionary<string, string> { ["cover"] = change.OldValue!, ["no_feed_story"] = "true" }, token, ct);
        else if (change.Field.StartsWith("setting:", StringComparison.Ordinal))
        {
            var f = PageFields.Setting(change.Field["setting:".Length..]) ?? throw new Refused("This change can't be undone from here.");
            res = await graph.SetPageSettingAsync(account.AccountId, f.Key, PageFields.WriteSetting(f, change.OldValue ?? ""), token, ct);
        }
        else
        {
            var f = PageFields.Detail(change.Field) ?? throw new Refused("This change can't be undone from here.");
            res = await graph.UpdatePageAsync(account.AccountId, PageFields.Write(f, change.OldValue ?? ""), token, ct);
        }
        if (!res.Ok) throw new Refused(res.Error!, 502);
        await RememberAsync(account.AccountId, change.Field, change.Label, change.NewValue, change.OldValue, true, ct);
    }

    private static bool CanUndo(ProfileChange c) => c.Field != PictureField && !(c.Field == CoverField && string.IsNullOrEmpty(c.OldValue));

    private async Task RememberAsync(string accountId, string field, string label, string? before, string? after, bool undo, CancellationToken ct)
    {
        db.ProfileChanges.Add(new ProfileChange
        {
            Id = Guid.NewGuid(), UserId = current.Id, Platform = SocialPlatform.Facebook, AccountId = accountId, Field = field, Label = label,
            OldValue = before, NewValue = after, IsUndo = undo, CreatedAtUtc = time.GetUtcNow().UtcDateTime
        });
        await db.SaveChangesAsync(ct);
    }

    private async Task<IReadOnlyList<ProfileChangeDto>> HistoryAsync(string accountId, CancellationToken ct)
    {
        var uid = current.Id;
        var rows = await db.ProfileChanges.Where(c => c.UserId == uid && c.AccountId == accountId).OrderByDescending(c => c.CreatedAtUtc).Take(30).ToListAsync(ct);
        // The IDs of cover photos mean nothing to a person.
        return [.. rows.Select(c => new ProfileChangeDto(c.Id, c.Field, c.Label, c.Field == CoverField ? null : c.OldValue, c.Field == CoverField ? "A new photo" : c.NewValue, c.IsUndo, CanUndo(c), c.CreatedAtUtc.AsUtc()))];
    }

    /// <summary>The Page and its token, once every condition for changing it is met.</summary>
    private async Task<(StoredAccount Account, string Token)> OpenPageAsync(CancellationToken ct)
    {
        var (status, account) = await accounts.GetWithAccountAsync(SocialPlatform.Facebook, ct);
        var token = account is null ? null : store.UnprotectToken(account);
        if (account is null || token is null) throw new Refused("Connect your Facebook Page on the Social accounts page first.");
        if (status.PublishMode != PublishMode.Live) throw new Refused(NotLive(status));
        if (!MetaFeatures.IsOn(SocialPlatform.Facebook, MetaFeatures.Profile, account.Verification))
            throw new Refused("Turn on “Page details and settings” on the Social accounts page first.");
        return (account, token);
    }

    private static string NotLive(AccountStatusDto s) =>
        s.Notices.Count > 0 ? s.Notices[0] : $"Your {s.Platform} account isn't live right now, so it can't be changed from here.";

    // ================================================================== Instagram

    public async Task<InstagramProfileDto> InstagramAsync(CancellationToken ct)
    {
        var account = await store.GetAsync(SocialPlatform.Instagram, ct);
        var token = account is null ? null : store.UnprotectToken(account);
        if (account is null || token is null) return NoInstagram("Connect your Instagram account to see its profile here.");

        var (res, p) = await graph.GetInstagramProfileAsync(account.AccountId, token, ct);
        if (p is null) return NoInstagram(res.Error ?? "We couldn't read your profile right now. Please try again in a moment.", connected: true);

        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(p.PictureUrl)) missing.Add("Profile picture");
        if (string.IsNullOrWhiteSpace(p.Name)) missing.Add("Name");
        if (string.IsNullOrWhiteSpace(p.Bio)) missing.Add("Bio");
        if (string.IsNullOrWhiteSpace(p.Website)) missing.Add("Link");
        return new InstagramProfileDto(true, null, p.Username, p.Name, p.Bio, p.Website, !string.IsNullOrWhiteSpace(p.PictureUrl), p.Followers, p.Following, p.Posts,
            await PlanAsync(p, ct), missing, (4 - missing.Count) * 25,
            CanSwitchComments: MetaFeatures.IsOn(SocialPlatform.Instagram, MetaFeatures.Comments, account.Verification));
    }

    private static InstagramProfileDto NoInstagram(string why, bool connected = false) =>
        new(connected, why, null, null, null, null, false, 0, 0, 0, null, [], 0, false);

    private async Task<InstagramPlanDto?> PlanAsync(InstagramProfile live, CancellationToken ct)
    {
        var row = await InstagramRowAsync(ct);
        if (row?.PlannedAtUtc is not { } at) return null;
        var name = row.PlannedName is null || Same(row.PlannedName, live.Name);
        var bio = row.PlannedBio is null || Same(row.PlannedBio, live.Bio);
        var site = row.PlannedWebsite is null || SameLink(row.PlannedWebsite, live.Website);
        return new InstagramPlanDto(row.PlannedName, row.PlannedBio, row.PlannedWebsite, at.AsUtc(), name, bio, site, name && bio && site);
    }

    public async Task SavePlanAsync(InstagramPlanRequest req, CancellationToken ct)
    {
        var row = await InstagramRowAsync(ct) ?? throw new Refused("Connect your Instagram account first.");
        string? site = null;
        if (!string.IsNullOrWhiteSpace(req.Website))
        {
            var (value, error) = PageFields.Check(PageFields.Detail("website")!, req.Website);
            if (error is not null) throw new Refused(error, 400);
            site = value;
        }
        row.PlannedName = Blank(req.Name);
        row.PlannedBio = Blank(req.Bio?.Replace("\r\n", "\n"));
        row.PlannedWebsite = site;
        row.PlannedAtUtc = row.PlannedName is null && row.PlannedBio is null && row.PlannedWebsite is null ? null : time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
    }

    public async Task ClearPlanAsync(CancellationToken ct)
    {
        if (await InstagramRowAsync(ct) is not { } row) return;
        row.PlannedName = row.PlannedBio = row.PlannedWebsite = null;
        row.PlannedAtUtc = null;
        await db.SaveChangesAsync(ct);
    }

    private Task<SocialAccount?> InstagramRowAsync(CancellationToken ct)
    {
        var uid = current.Id;
        return db.SocialAccounts.FirstOrDefaultAsync(a => a.UserId == uid && a.Platform == SocialPlatform.Instagram, ct);
    }

    public async Task<IReadOnlyList<InstagramPostSwitchDto>> InstagramPostsAsync(CancellationToken ct)
    {
        var account = await store.GetAsync(SocialPlatform.Instagram, ct) ?? throw new Refused("Connect your Instagram account first.");
        var token = store.UnprotectToken(account) ?? throw new Refused("Your Instagram connection needs to be set up again.");
        var list = await graph.ListInstagramPostsAsync(account.AccountId, token, ct);
        if (!list.Ok) throw new Refused(list.Error!, 502);
        return [.. list.Items.Select(p => new InstagramPostSwitchDto(p.Id, p.Text.Length > 90 ? p.Text[..90].TrimEnd() + "…" : p.Text, p.Permalink, p.At, p.Likes, p.Comments, p.CommentsOn))];
    }

    /// <summary>Turns comments on or off for one of the account's posts, wherever it was posted from.</summary>
    public async Task SwitchCommentsAsync(string mediaId, bool on, CancellationToken ct)
    {
        var (status, account) = await accounts.GetWithAccountAsync(SocialPlatform.Instagram, ct);
        var token = account is null ? null : store.UnprotectToken(account);
        if (account is null || token is null) throw new Refused("Connect your Instagram account first.");
        if (status.PublishMode != PublishMode.Live) throw new Refused(NotLive(status));
        if (!MetaFeatures.IsOn(SocialPlatform.Instagram, MetaFeatures.Comments, account.Verification)) throw new Refused("Turn on “Comments” for Instagram on the Social accounts page first.");
        // Only a post Instagram lists for this account, never whatever ID the browser sends.
        var list = await graph.ListInstagramPostsAsync(account.AccountId, token, ct);
        if (!list.Ok) throw new Refused(list.Error!, 502);
        if (list.Items.All(p => p.Id != mediaId)) throw new Refused("That post isn't among your newest ones any more.", 404);

        var res = await graph.SetInstagramCommentsAsync(mediaId, on, token, ct);
        if (!res.Ok) throw new Refused(res.Error!, 502);
        var uid = current.Id;
        if (await db.Posts.FirstOrDefaultAsync(p => p.UserId == uid && p.ExternalId == mediaId, ct) is { } post)
        {
            post.CommentsOff = !on;
            await db.SaveChangesAsync(ct);
        }
    }

    // ================================================================== pictures

    /// <summary>The profile picture or cover, fetched from Meta by the server so the browser never has to contact Meta itself.</summary>
    public async Task<(byte[] Bytes, string ContentType)?> ImageAsync(SocialPlatform platform, string kind, CancellationToken ct)
    {
        var account = await store.GetAsync(platform, ct);
        var token = account is null ? null : store.UnprotectToken(account);
        if (account is null || token is null) return null;

        string? url;
        if (platform == SocialPlatform.Instagram)
            url = kind == "picture" ? (await graph.GetInstagramProfileAsync(account.AccountId, token, ct)).Profile?.PictureUrl : null;
        else
        {
            var page = await graph.GetPageDetailsAsync(account.AccountId, token, ct);
            if (!page.Ok) return null;
            var b = page.Body!.Value;
            url = kind == "cover"
                ? b.TryGetProperty("cover", out var c) && c.ValueKind == JsonValueKind.Object ? Text(c, "source") : null
                : b.TryGetProperty("picture", out var p) && p.TryGetProperty("data", out var d) ? Text(d, "url") : null;
        }
        return await graph.DownloadPictureAsync(url, ct);
    }

    // ================================================================== helpers

    private static string? Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? MetaGraphClient.AsText(v) : null;
    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static bool Same(string a, string? b) => Squash(a) == Squash(b);

    /// <summary>Instagram trims spaces at the ends of lines, so those don't count as a difference.</summary>
    private static string Squash(string? s) => string.Join('\n', (s ?? "").Replace("\r\n", "\n").Split('\n').Select(l => l.Trim())).Trim();

    private static bool SameLink(string a, string? b)
    {
        static string Norm(string? s) => (s ?? "").Trim().ToLowerInvariant().Replace("https://", "").Replace("http://", "").Replace("www.", "").TrimEnd('/');
        return Norm(a) == Norm(b);
    }
}
