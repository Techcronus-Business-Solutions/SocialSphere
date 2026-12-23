using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Models;
using SocialSphere.Api.Options;
using SocialSphere.Api.Persistence;

namespace SocialSphere.Api.Services;

/// <summary>
/// Makes sure Facebook and Instagram connections are still live. It runs <see cref="MetaTokenKeeper"/> for a person when
/// they sign in (the sign-in waits a few seconds at most, then carries on while the check finishes), and for everyone who
/// has a Facebook or Instagram account every <c>Meta:TokenCheckHours</c> hours, so scheduled posts keep working while
/// nobody is signed in.
/// Both only run when live publishing is switched on (Meta:LivePublishingEnabled), because otherwise nothing is posted
/// and an offline demo shouldn't wait on Meta.
/// </summary>
public sealed class TokenKeepAliveService(
    IServiceScopeFactory scopes,
    IOptions<MetaOptions> options,
    ILogger<TokenKeepAliveService> logger) : BackgroundService
{
    private static readonly TimeSpan SignInWait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan FirstPassDelay = TimeSpan.FromSeconds(30);

    private static readonly SocialPlatform[] Platforms = [SocialPlatform.Facebook, SocialPlatform.Instagram];

    // One check per person and platform at a time: a sign-in and the background pass must not renew the same token together.
    private readonly ConcurrentDictionary<(Guid, SocialPlatform), SemaphoreSlim> _gates = new();
    private CancellationToken _stopping;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _stopping = stoppingToken;
        var hours = options.Value.EffectiveTokenCheckHours;
        if (hours == 0)
        {
            logger.LogInformation("The background Facebook and Instagram token check is turned off (Meta:TokenCheckHours = 0). Tokens are still checked when someone signs in.");
            return;
        }

        try
        {
            await Task.Delay(FirstPassDelay, stoppingToken);
            using var timer = new PeriodicTimer(TimeSpan.FromHours(hours));
            do
            {
                try { await CheckEveryoneAsync(stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "The Facebook and Instagram token check hit an error and will try again later.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// Called when someone signs in. Waits a few seconds for the answer so the Accounts page is current right after sign-in;
    /// if Meta is slow the sign-in does not wait any longer and the check finishes in the background.
    /// </summary>
    public async Task CheckOnSignInAsync(Guid userId, CancellationToken requestAborted)
    {
        if (!options.Value.LivePublishingEnabled) return;

        var work = Task.Run(async () =>
        {
            // The two platforms are independent, so they are checked side by side.
            await Task.WhenAll(Platforms.Select(p => CheckUserAsync(userId, p, _stopping)));
        }, CancellationToken.None);
        try { await work.WaitAsync(SignInWait, requestAborted); }
        catch (TimeoutException) { }
        catch (OperationCanceledException) { }
    }

    private async Task CheckEveryoneAsync(CancellationToken ct)
    {
        if (!options.Value.LivePublishingEnabled) return;

        List<(Guid UserId, SocialPlatform Platform)> accounts;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            accounts = (await db.SocialAccounts
                .Where(a => a.ProtectedAccessToken != null)
                .Select(a => new { a.UserId, a.Platform })
                .ToListAsync(ct))
                .Select(a => (a.UserId, a.Platform))
                .Distinct()
                .ToList();
        }

        foreach (var (userId, platform) in accounts)
        {
            ct.ThrowIfCancellationRequested();
            await CheckUserAsync(userId, platform, ct);
        }
    }

    /// <summary>Runs the keeper for one person and platform, as that person. Never throws, so it is safe to run in the background.</summary>
    private async Task CheckUserAsync(Guid userId, SocialPlatform platform, CancellationToken ct)
    {
        var gate = _gates.GetOrAdd((userId, platform), _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, CancellationToken.None)) return; // someone is already checking this person's token
        try
        {
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<CurrentUser>().RunAs(userId);
            var result = await scope.ServiceProvider.GetRequiredService<MetaTokenKeeper>().KeepLiveAsync(platform, ct);

            switch (result.Outcome)
            {
                case KeepOutcome.Renewed:
                    logger.LogInformation("A {Platform} token was renewed.", platform);
                    break;
                case KeepOutcome.Expired:
                    logger.LogWarning("A {Platform} token no longer works and could not be renewed: {Reason}", platform, result.Detail);
                    break;
                case KeepOutcome.Unreachable:
                    logger.LogInformation("The {Platform} token check could not reach Meta; the account was left as it was.", platform);
                    break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The {Platform} token check failed. The account was left as it was.", platform);
        }
        finally
        {
            gate.Release();
        }
    }
}
