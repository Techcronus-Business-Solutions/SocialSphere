using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Models;
using SocialSphere.Api.Options;
using SocialSphere.Api.Persistence;

namespace SocialSphere.Api.Services;

/// <summary>
/// Makes sure Facebook connections are still live. It runs <see cref="MetaTokenKeeper"/> for a person when they sign in
/// (the sign-in waits a few seconds at most, then carries on while the check finishes), and for everyone who has a
/// Facebook account every <c>Meta:TokenCheckHours</c> hours, so scheduled posts keep working while nobody is signed in.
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

    // One check per person at a time: a sign-in and the background pass must not renew the same token together.
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _gates = new();
    private CancellationToken _stopping;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _stopping = stoppingToken;
        var hours = options.Value.EffectiveTokenCheckHours;
        if (hours == 0)
        {
            logger.LogInformation("The background Facebook token check is turned off (Meta:TokenCheckHours = 0). Tokens are still checked when someone signs in.");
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
                    logger.LogError(ex, "The Facebook token check hit an error and will try again later.");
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

        var work = Task.Run(() => CheckUserAsync(userId, _stopping), CancellationToken.None);
        try { await work.WaitAsync(SignInWait, requestAborted); }
        catch (TimeoutException) { }
        catch (OperationCanceledException) { }
    }

    private async Task CheckEveryoneAsync(CancellationToken ct)
    {
        if (!options.Value.LivePublishingEnabled) return;

        List<Guid> users;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            users = await db.SocialAccounts
                .Where(a => a.Platform == SocialPlatform.Facebook && a.ProtectedAccessToken != null)
                .Select(a => a.UserId)
                .ToListAsync(ct);
        }

        foreach (var userId in users.Distinct())
        {
            ct.ThrowIfCancellationRequested();
            await CheckUserAsync(userId, ct);
        }
    }

    /// <summary>Runs the keeper for one person, as that person. Never throws, so it is safe to run in the background.</summary>
    private async Task CheckUserAsync(Guid userId, CancellationToken ct)
    {
        var gate = _gates.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
        if (!await gate.WaitAsync(0, CancellationToken.None)) return; // someone is already checking this person's token
        try
        {
            using var scope = scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<CurrentUser>().RunAs(userId);
            var result = await scope.ServiceProvider.GetRequiredService<MetaTokenKeeper>().KeepLiveAsync(ct);

            switch (result.Outcome)
            {
                case KeepOutcome.Renewed:
                    logger.LogInformation("A Facebook token was renewed.");
                    break;
                case KeepOutcome.Expired:
                    logger.LogWarning("A Facebook token no longer works and could not be renewed: {Reason}", result.Detail);
                    break;
                case KeepOutcome.Unreachable:
                    logger.LogInformation("The Facebook token check could not reach Meta; the account was left as it was.");
                    break;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The Facebook token check failed. The account was left as it was.");
        }
        finally
        {
            gate.Release();
        }
    }
}
