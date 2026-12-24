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

    /// <summary>
    /// What is wrong with a connection that used to work and is all that keeps a post from going live, or null. Not for people
    /// whose posts are practice anyway: nothing connected, never checked, the Demo plan, or live posting paused.
    /// </summary>
    public async Task<string?> BrokenConnectionAsync(SocialPlatform platform, CancellationToken ct = default)
    {
        if (!options.Value.LivePublishingEnabled || await store.GetAsync(platform, ct) is not { } acc || string.IsNullOrEmpty(acc.ProtectedAccessToken)) return null;
        if (!await plans.AllowsLivePublishingAsync(ct)) return null;

        var v = acc.Verification;
        if (store.UnprotectToken(acc) is null) return $"Your {platform} connection needs to be set up again. Click Reconnect with {platform} on the Social accounts page.";
        if (v.State == VerificationState.Failed) return string.IsNullOrWhiteSpace(v.Error) ? $"Your {platform} connection isn't working. Click Reconnect with {platform} on the Social accounts page." : v.Error;
        if (v.State == VerificationState.Verified && v.PermissionsConfirmed && PlatformRules.RequiredPermissions(platform).Except(v.GrantedPermissions).Any())
            return $"SocialSphere is missing some permissions on {platform}. Click Reconnect with {platform} on the Social accounts page and keep every permission switched on.";
        return null;
    }

    private AccountStatusDto Build(SocialPlatform platform, StoredAccount? acc, bool planAllowsLive)
    {
        var required = PlatformRules.RequiredPermissions(platform);
        var notices = new List<string>();

        if (acc is null)
        {
            notices.Add($"{platform} isn't connected yet. Posts you publish are practice only and nothing is posted.");
            return new AccountStatusDto(platform, false, null, null, false, null, VerificationState.NotVerified, null, null,
                required, [], required, false, PublishMode.Demo, notices, MetaFeatures.Describe(platform, null, options.Value));
        }

        var v = acc.Verification;
        var hasToken = !string.IsNullOrEmpty(acc.ProtectedAccessToken) && store.UnprotectToken(acc) is not null;
        var missing = v.PermissionsConfirmed ? required.Except(v.GrantedPermissions).ToList() : [];

        if (!hasToken)
            notices.Add(string.IsNullOrEmpty(acc.ProtectedAccessToken)
                ? $"Your {platform} connection isn't finished. Click Connect with {platform} to finish it."
                : $"Your {platform} connection needs to be set up again. Click Reconnect with {platform}.");
        else if (v.State == VerificationState.NotVerified)
            notices.Add("This connection hasn't been checked yet. Click Check connection.");
        else if (v.State == VerificationState.Failed)
            notices.Add(string.IsNullOrWhiteSpace(v.Error) ? $"We couldn't check your {platform} connection. Click Check connection to try again." : v.Error!);

        if (v.State == VerificationState.Verified)
        {
            if (!v.PermissionsConfirmed)
                notices.Add($"We couldn't confirm that SocialSphere has every permission it needs on {platform}, so posting may fail. Click Reconnect with {platform} and keep every permission switched on.");
            else if (missing.Count > 0)
                notices.Add($"SocialSphere is missing some permissions on {platform}. Click Reconnect with {platform} and keep every permission switched on.");
        }

        // When Meta ends this connection's access. The server renews what it can, but Meta only extends the "data access"
        // date when the person signs in to Facebook again, so a new user token has to be saved before that day.
        if (hasToken && v.State != VerificationState.Failed && acc.TokenExpiresAt is { } ends)
        {
            var left = ends - DateTimeOffset.UtcNow;
            if (left <= TimeSpan.Zero)
                notices.Add($"Your {platform} connection ended on {ends:d MMM yyyy}. Click Reconnect with {platform} to keep posting.");
            else if (left < TimeSpan.FromDays(7))
                notices.Add($"Your {platform} connection ends on {ends:d MMM yyyy}. Click Reconnect with {platform} before then to keep posting.");
        }
        if (hasToken && options.Value.LivePublishingEnabled && !options.Value.HasAppCredentials)
            notices.Add($"Your {platform} connection can't renew itself right now, so you may need to reconnect from time to time.");

        // Instagram downloads each picture itself, so it can only be given a picture at a public address.
        if (platform == SocialPlatform.Instagram && hasToken && v.State == VerificationState.Verified && options.Value.LivePublishingEnabled &&
            options.Value.EffectivePublicBaseUrl is null)
            notices.Add("Live Instagram posting isn't available right now. Facebook posts are not affected.");

        if (!options.Value.LivePublishingEnabled)
            notices.Add("Live posting is paused right now, so posts are practice only.");

        // Posting to a real account is part of the paid plans. The Demo plan always publishes in simulation.
        if (!planAllowsLive)
            notices.Add("Your Demo plan is practice only. Upgrade to Enterprise or Organization on the Plan & usage page to post to your real accounts.");

        var canGoLive = hasToken && v.State == VerificationState.Verified && missing.Count == 0 && options.Value.LivePublishingEnabled && planAllowsLive;
        var mode = canGoLive ? PublishMode.Live : PublishMode.Simulated;

        return new AccountStatusDto(platform, true, acc.DisplayName, acc.AccountId, hasToken, acc.TokenUpdatedAt,
            v.State, v.CheckedAt, v.RemoteName, required, v.GrantedPermissions, missing, v.PermissionsConfirmed, mode, notices,
            MetaFeatures.Describe(platform, v, options.Value));
    }
}
