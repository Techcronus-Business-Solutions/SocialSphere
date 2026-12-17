using Microsoft.Extensions.Options;
using SocialSphere.Api.Models;
using SocialSphere.Api.Options;
using SocialSphere.Api.Services.Plans;

namespace SocialSphere.Api.Services;

/// <summary>Turns a stored account into the public status DTO and decides the publish mode.</summary>
public sealed class AccountStatusService(AccountStore store, IOptions<MetaOptions> options, PlanService plans)
{
    public async Task<AccountStatusDto> GetStatusAsync(SocialPlatform platform, CancellationToken ct = default)
    {
        var acc = await store.GetAsync(platform, ct);
        return Build(platform, acc, await plans.AllowsLivePublishingAsync(ct));
    }

    public async Task<(AccountStatusDto status, StoredAccount? account)> GetWithAccountAsync(SocialPlatform platform, CancellationToken ct = default)
    {
        var acc = await store.GetAsync(platform, ct);
        return (Build(platform, acc, await plans.AllowsLivePublishingAsync(ct)), acc);
    }

    private AccountStatusDto Build(SocialPlatform platform, StoredAccount? acc, bool planAllowsLive)
    {
        var required = PlatformRules.RequiredPermissions(platform);
        var notices = new List<string>();

        if (acc is null)
        {
            notices.Add($"No {platform} account is configured. Content is labeled as demo and publishing is simulated.");
            return new AccountStatusDto(platform, false, null, null, false, null, VerificationState.NotVerified, null, null,
                required, [], required, false, PublishMode.Demo, notices);
        }

        var v = acc.Verification;
        var hasToken = !string.IsNullOrEmpty(acc.ProtectedAccessToken) && store.UnprotectToken(acc) is not null;
        var missing = v.PermissionsConfirmed ? required.Except(v.GrantedPermissions).ToList() : [];

        if (!hasToken)
            notices.Add(string.IsNullOrEmpty(acc.ProtectedAccessToken)
                ? "No access token saved yet. Add one to verify the account."
                : "The saved access token can't be decrypted on this machine. Re-enter it.");
        else if (v.State == VerificationState.NotVerified)
            notices.Add("Not verified yet. Run “Verify connection” to check the token with Meta.");
        else if (v.State == VerificationState.Failed)
            notices.Add($"Verification failed: {v.Error}");

        if (v.State == VerificationState.Verified)
        {
            if (!v.PermissionsConfirmed)
                notices.Add("Meta didn't report this token's permissions, so they couldn't be confirmed. Publishing may still fail.");
            else if (missing.Count > 0)
                notices.Add($"Missing permissions: {string.Join(", ", missing)}.");
        }

        // When Meta ends this connection's access. The server renews what it can, but Meta only extends the "data access"
        // date when the person signs in to Facebook again, so a new user token has to be saved before that day.
        if (hasToken && v.State != VerificationState.Failed && acc.TokenExpiresAt is { } ends)
        {
            var left = ends - DateTimeOffset.UtcNow;
            if (left <= TimeSpan.Zero)
                notices.Add($"Facebook's access for this connection ended on {ends:d MMM yyyy}. Click Reconnect with Facebook (or save a new user token).");
            else if (left < TimeSpan.FromDays(7))
                notices.Add($"Facebook's access for this connection ends on {ends:d MMM yyyy}. Click Reconnect with Facebook before then (or save a new user token).");
        }
        if (platform == SocialPlatform.Facebook && hasToken && options.Value.LivePublishingEnabled && !options.Value.HasAppCredentials)
            notices.Add("Meta__AppId and Meta__AppSecret aren't set on the server, so this token can't be renewed automatically. Add them, restart the API, then click Reconnect with Facebook.");

        if (!options.Value.LivePublishingEnabled)
            notices.Add("Live publishing is turned off on the server (Meta:LivePublishingEnabled = false). Publishing is simulated.");

        // Posting to a real account is part of the paid plans. The Demo plan always publishes in simulation.
        if (!planAllowsLive)
            notices.Add("Your Demo plan publishes in simulation only. Upgrade to Enterprise or Organization on the Plan & usage page to post to a real account.");

        var canGoLive = hasToken && v.State == VerificationState.Verified && missing.Count == 0 && options.Value.LivePublishingEnabled && planAllowsLive;
        var mode = canGoLive ? PublishMode.Live : PublishMode.Simulated;

        return new AccountStatusDto(platform, true, acc.DisplayName, acc.AccountId, hasToken, acc.TokenUpdatedAt,
            v.State, v.CheckedAt, v.RemoteName, required, v.GrantedPermissions, missing, v.PermissionsConfirmed, mode, notices);
    }
}
