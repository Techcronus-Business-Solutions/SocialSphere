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
        row.DisplayName = req.DisplayName.Trim();
        row.ExternalAccountId = accountId;

        var tokenChanged = false;
        if (!string.IsNullOrWhiteSpace(req.AccessToken))
        {
            row.ProtectedAccessToken = _protector.Protect(req.AccessToken.Trim());
            row.TokenUpdatedAtUtc = DateTime.UtcNow;
            tokenChanged = true;
        }

        // Any change to identity or credentials invalidates the previous verification.
        if (idChanged || tokenChanged)
            ApplyVerification(row, new VerificationResult());

        await _db.SaveChangesAsync(ct);
        return ToStored(row);
    }

    public async Task UpdateVerificationAsync(SocialPlatform platform, VerificationResult result, CancellationToken ct = default)
    {
        var uid = _current.Id;
        var row = await _db.SocialAccounts.FirstOrDefaultAsync(a => a.UserId == uid && a.Platform == platform, ct);
        if (row is null) return;
        ApplyVerification(row, result);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<bool> DeleteAsync(SocialPlatform platform, CancellationToken ct = default)
    {
        var uid = _current.Id;
        var row = await _db.SocialAccounts.FirstOrDefaultAsync(a => a.UserId == uid && a.Platform == platform, ct);
        if (row is null) return false;
        _db.SocialAccounts.Remove(row);
        await _db.SaveChangesAsync(ct);
        return true;
    }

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

    // ---------- mapping between the table row and the service model ----------

    private static StoredAccount ToStored(SocialAccount a) => new()
    {
        Platform = a.Platform,
        DisplayName = a.DisplayName,
        AccountId = a.ExternalAccountId,
        ProtectedAccessToken = a.ProtectedAccessToken,
        TokenUpdatedAt = Utc(a.TokenUpdatedAtUtc),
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
