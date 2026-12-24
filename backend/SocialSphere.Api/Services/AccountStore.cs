using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Models;
using SocialSphere.Api.Persistence;

namespace SocialSphere.Api.Services;

/// <summary>
/// Connected Instagram/Facebook accounts, stored in the social_accounts table and always filtered to the
/// signed-in user. Access tokens are encrypted with ASP.NET Core Data Protection before they reach the
/// database and are only decrypted inside the backend when calling Meta.
/// </summary>
public sealed class AccountStore
{
    private readonly AppDbContext _db;
    private readonly CurrentUser _current;
    private readonly IDataProtector _protector;
    private readonly ILogger<AccountStore> _logger;

    public AccountStore(AppDbContext db, CurrentUser current, IDataProtectionProvider dp, ILogger<AccountStore> logger)
    {
        _db = db;
        _current = current;
        _protector = dp.CreateProtector("SocialSphere.AccountTokens.v1");
        _logger = logger;
    }

    public async Task<StoredAccount?> GetAsync(SocialPlatform platform, CancellationToken ct = default)
    {
        var uid = _current.Id;
        var row = await _db.SocialAccounts.FirstOrDefaultAsync(a => a.UserId == uid && a.Platform == platform, ct);
        return row is null ? null : ToStored(row);
    }

    public async Task<StoredAccount> SaveAsync(SocialPlatform platform, SaveAccountRequest req, CancellationToken ct = default)
    {
        var uid = _current.Id;
        var row = await _db.SocialAccounts.FirstOrDefaultAsync(a => a.UserId == uid && a.Platform == platform, ct);
        if (row is null)
        {
            row = new SocialAccount { Id = Guid.NewGuid(), UserId = uid, Platform = platform };
            _db.SocialAccounts.Add(row);
        }

        var accountId = req.AccountId.Trim();
        var idChanged = row.ExternalAccountId != accountId;
        if (idChanged) await ForgetNumbersAsync(row, ct);
        row.DisplayName = req.DisplayName.Trim();
        row.ExternalAccountId = accountId;

        var tokenChanged = false;
        if (!string.IsNullOrWhiteSpace(req.AccessToken))
        {
            row.ProtectedAccessToken = _protector.Protect(req.AccessToken.Trim());
            row.TokenUpdatedAtUtc = DateTime.UtcNow;
            // A token the person pastes starts a new chain: what we kept to renew the old one no longer applies.
            row.ProtectedUserToken = null;
            row.TokenExpiresAtUtc = null;
            tokenChanged = true;
        }

        // Any change to identity or credentials invalidates the previous verification.
        if (idChanged || tokenChanged)
            ApplyVerification(row, new VerificationResult());

        await _db.SaveChangesAsync(ct);
        return ToStored(row);
    }

    /// <summary>
    /// Saves a Page picked through "Connect with Facebook": the Page, its token, and the long-lived user token kept to
    /// renew it, all in one write. Whatever was verified before no longer applies, so the caller checks the account next.
    /// </summary>
    public async Task SaveConnectedAsync(SocialPlatform platform, string displayName, string accountId, string pageToken, string userToken, CancellationToken ct = default)
    {
        var uid = _current.Id;
        var row = await _db.SocialAccounts.FirstOrDefaultAsync(a => a.UserId == uid && a.Platform == platform, ct);
        if (row is null)
        {
            row = new SocialAccount { Id = Guid.NewGuid(), UserId = uid, Platform = platform };
            _db.SocialAccounts.Add(row);
        }

        if (row.ExternalAccountId != accountId.Trim()) await ForgetNumbersAsync(row, ct);
        row.DisplayName = displayName.Trim();
        row.ExternalAccountId = accountId.Trim();
        // Whatever stopped the statistics before may be fixed by this login, so they are tried again.
        row.StatsError = null;
        row.ProtectedAccessToken = _protector.Protect(pageToken);
        row.ProtectedUserToken = _protector.Protect(userToken);
        row.TokenUpdatedAtUtc = DateTime.UtcNow;
        row.TokenExpiresAtUtc = null;
        ApplyVerification(row, new VerificationResult());
        await _db.SaveChangesAsync(ct);
    }

    public async Task UpdateVerificationAsync(SocialPlatform platform, VerificationResult result, CancellationToken ct = default)
    {
        var uid = _current.Id;
        var row = await _db.SocialAccounts.FirstOrDefaultAsync(a => a.UserId == uid && a.Platform == platform, ct);
        if (row is null) return;
        ApplyVerification(row, result);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Stores the tokens made by a renewal: the Page token that posts, the long-lived user token it came from and when the
    /// Page token ends (null if it doesn't). The verification result is left alone; the caller checks the account next.
    /// </summary>
    public async Task SaveTokensAsync(SocialPlatform platform, string pageToken, string userToken, DateTimeOffset? pageTokenEndsAt, CancellationToken ct = default)
    {
        var row = await FindAsync(platform, ct);
        if (row is null) return;
        row.ProtectedAccessToken = _protector.Protect(pageToken);
        row.ProtectedUserToken = _protector.Protect(userToken);
        row.TokenExpiresAtUtc = pageTokenEndsAt?.UtcDateTime;
        row.TokenUpdatedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Replaces only the long-lived user token (the one kept for renewals).</summary>
    public async Task SaveUserTokenAsync(SocialPlatform platform, string userToken, CancellationToken ct = default)
    {
        var row = await FindAsync(platform, ct);
        if (row is null) return;
        row.ProtectedUserToken = _protector.Protect(userToken);
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Records when Meta says the saved token ends (null when it reports no end date).</summary>
    public async Task SetTokenExpiryAsync(SocialPlatform platform, DateTimeOffset? endsAt, CancellationToken ct = default)
    {
        var row = await FindAsync(platform, ct);
        if (row is null) return;
        var value = endsAt?.UtcDateTime;
        if (row.TokenExpiresAtUtc == value) return;
        row.TokenExpiresAtUtc = value;
        await _db.SaveChangesAsync(ct);
    }

    private Task<SocialAccount?> FindAsync(SocialPlatform platform, CancellationToken ct)
    {
        var uid = _current.Id;
        return _db.SocialAccounts.FirstOrDefaultAsync(a => a.UserId == uid && a.Platform == platform, ct);
    }

    public async Task<bool> DeleteAsync(SocialPlatform platform, CancellationToken ct = default)
    {
        var uid = _current.Id;
        var row = await _db.SocialAccounts.FirstOrDefaultAsync(a => a.UserId == uid && a.Platform == platform, ct);
        if (row is null) return false;
        await ForgetNumbersAsync(row, ct);
        _db.SocialAccounts.Remove(row);
        await _db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Deletes everything that was copied from the account: its statistics, the posts' numbers and the planned profile. Done when it
    /// is disconnected and when another Page or account takes its place, so one account's numbers can never show up as another's.
    /// </summary>
    private async Task ForgetNumbersAsync(SocialAccount row, CancellationToken ct)
    {
        var (uid, platform) = (row.UserId, row.Platform);
        _db.AnalyticsRecords.RemoveRange(await _db.AnalyticsRecords.Where(a => a.UserId == uid && a.Platform == platform && !a.IsSample).ToListAsync(ct));
        _db.RemotePosts.RemoveRange(await _db.RemotePosts.Where(p => p.UserId == uid && p.Platform == platform).ToListAsync(ct));
        _db.InboxMarks.RemoveRange(await _db.InboxMarks.Where(m => m.UserId == uid && m.Platform == platform).ToListAsync(ct));
        row.Followers = null;
        row.StatsSyncedAtUtc = null;
        row.StatsError = null;
        row.PlannedName = row.PlannedBio = row.PlannedWebsite = null;
        row.PlannedAtUtc = null;
    }

    /// <summary>The service model of a row that has already been loaded.</summary>
    public StoredAccount Read(SocialAccount row) => ToStored(row);

    /// <summary>Decrypts the stored token. Backend use only; never return the result from a controller.</summary>
    public string? UnprotectToken(StoredAccount account)
    {
        if (string.IsNullOrEmpty(account.ProtectedAccessToken)) return null;
        try { return _protector.Unprotect(account.ProtectedAccessToken); }
        catch (Exception ex)
        {
            // Happens if the Data Protection keys were deleted or moved to another machine.
            _logger.LogWarning(ex, "Stored access token for {Platform} could not be decrypted; re-enter it.", account.Platform);
            return null;
        }
    }

    /// <summary>Decrypts the long-lived user token kept for renewals, or null if there is none or it can't be read.</summary>
    public string? UnprotectUserToken(StoredAccount account)
    {
        if (string.IsNullOrEmpty(account.ProtectedUserToken)) return null;
        try { return _protector.Unprotect(account.ProtectedUserToken); }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "The saved renewal token for {Platform} could not be decrypted.", account.Platform);
            return null;
        }
    }

    // ---------- mapping between the table row and the service model ----------

    private static StoredAccount ToStored(SocialAccount a) => new()
    {
        Platform = a.Platform,
        DisplayName = a.DisplayName,
        AccountId = a.ExternalAccountId,
        ProtectedAccessToken = a.ProtectedAccessToken,
        ProtectedUserToken = a.ProtectedUserToken,
        TokenUpdatedAt = Utc(a.TokenUpdatedAtUtc),
        TokenExpiresAt = Utc(a.TokenExpiresAtUtc),
        CreatedAt = Utc(a.CreatedAtUtc) ?? default,
        UpdatedAt = Utc(a.UpdatedAtUtc) ?? default,
        Verification = new VerificationResult
        {
            State = a.VerificationState,
            // "VerifiedAtUtc" records when the last check ran, whether it passed or failed.
            CheckedAt = Utc(a.VerifiedAtUtc),
            RemoteName = a.RemoteName,
            GrantedPermissions = [.. a.GrantedPermissions],
            PermissionsConfirmed = a.PermissionsConfirmed,
            Error = a.VerificationError
        }
    };

    private static void ApplyVerification(SocialAccount a, VerificationResult v)
    {
        a.VerificationState = v.State;
        a.VerifiedAtUtc = v.CheckedAt?.UtcDateTime;
        a.RemoteName = Truncate(v.RemoteName, 200);
        a.GrantedPermissions = [.. v.GrantedPermissions];
        a.PermissionsConfirmed = v.PermissionsConfirmed;
        a.VerificationError = Truncate(v.Error, 1000);
    }

    private static DateTimeOffset? Utc(DateTime? value) =>
        value is { } v ? new DateTimeOffset(DateTime.SpecifyKind(v, DateTimeKind.Utc)) : null;

    private static string? Truncate(string? s, int max) => s is null || s.Length <= max ? s : s[..(max - 1)] + "…";
}
