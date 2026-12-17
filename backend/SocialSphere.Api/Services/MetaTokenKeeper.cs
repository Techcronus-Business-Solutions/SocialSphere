using Microsoft.Extensions.Options;
using SocialSphere.Api.Models;
using SocialSphere.Api.Options;

namespace SocialSphere.Api.Services;

public enum KeepOutcome
{
    /// <summary>No Facebook account, or no token that can be read. The account card already says what is missing.</summary>
    NoAccount,
    /// <summary>Meta couldn't be reached, so nothing was changed. The account keeps the state it had.</summary>
    Unreachable,
    /// <summary>The token works. The account was checked again and its state is current.</summary>
    Ok,
    /// <summary>The token was (or was about to be) running out, and a new long-lived one was made and saved.</summary>
    Renewed,
    /// <summary>The token no longer works and couldn't be replaced. The account is marked failed, with the reason.</summary>
    Expired
}

public sealed record KeepResult(KeepOutcome Outcome, string? Detail = null);

/// <summary>
/// Keeps the signed-in user's Facebook connection able to post. A pasted Explorer token only lasts an hour or two, so
/// this turns a user token into the long-lived kind: the user token is exchanged for a 60-day one, and the Page token
/// made from that does not expire. The long-lived user token is kept (encrypted) so a Page token that stops working can
/// be replaced without asking anyone. It runs when a token is saved, when "Verify connection" is clicked, when the person
/// signs in, and every few hours in the background (see <see cref="TokenKeepAliveService"/>).
///
/// It never flips a working connection to "failed" because Meta was unreachable: only Meta saying the token is invalid
/// does that.
/// </summary>
public sealed class MetaTokenKeeper(
    AccountStore store,
    MetaGraphClient graph,
    IOptions<MetaOptions> options,
    TimeProvider time,
    ILogger<MetaTokenKeeper> logger)
{
    private const SocialPlatform Platform = SocialPlatform.Facebook;

    /// <summary>Checks the token, renews it if needed and re-verifies the account. Never throws (apart from cancellation).</summary>
    public async Task<KeepResult> KeepLiveAsync(CancellationToken ct)
    {
        try { return await RunAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Checking the Facebook token failed unexpectedly. The account was left as it was.");
            return new KeepResult(KeepOutcome.Unreachable, "The check could not finish.");
        }
    }

    private async Task<KeepResult> RunAsync(CancellationToken ct)
    {
        var acc = await store.GetAsync(Platform, ct);
        if (acc is null) return new KeepResult(KeepOutcome.NoAccount);
        var token = store.UnprotectToken(acc);
        if (token is null) return new KeepResult(KeepOutcome.NoAccount);

        var now = time.GetUtcNow();
        var renewBefore = TimeSpan.FromDays(options.Value.EffectiveRenewBeforeDays);

        var check = await graph.CheckTokenAsync(token, ct);
        if (check.State == MetaGraphClient.TokenState.Unknown) return new KeepResult(KeepOutcome.Unreachable, check.Error);

        var isUserToken = check.State == MetaGraphClient.TokenState.Valid && check.Type == "USER";
        var renewed = false;

        // Three cases need a new Page token: the token stopped working, the person pasted a user token where a Page
        // token belongs, or it stops working soon. A user token to start from is either the pasted one or the one we kept.
        if (check.State == MetaGraphClient.TokenState.Invalid || isUserToken || EndsSoon(check.ExpiresAt, now, renewBefore))
        {
            var seed = isUserToken ? token : store.UnprotectUserToken(acc);
            var made = seed is null ? null : await MakePageTokenAsync(acc.AccountId, seed, ct);

            if (made is { Unreachable: true })
                return new KeepResult(KeepOutcome.Unreachable, made.Error);

            if (made is { Ok: true })
            {
                await store.SaveTokensAsync(Platform, made.PageToken!, made.UserToken!, made.PageCheck!.EndsAt, ct);
                token = made.PageToken!;
                renewed = true;
                logger.LogInformation("The Facebook token was renewed. Meta {Ends}.",
                    made.PageCheck.EndsAt is { } e ? $"ends its access on {e:yyyy-MM-dd}" : "reports no end date");
            }
            else if (check.State == MetaGraphClient.TokenState.Invalid)
            {
                var why = check.Error ?? "Meta says the saved token is no longer valid.";
                await MarkFailedAsync(
                    $"Facebook says the saved token has expired or was revoked ({why}). Click Reconnect with Facebook on this page (or save a new user token).", now, ct);
                return new KeepResult(KeepOutcome.Expired, why);
            }
            else if (isUserToken)
            {
                // A user token can't post to a Page, and it couldn't be turned into a Page token. Say so plainly.
                var why = made?.Error ?? "the server has no Meta app ID and secret to exchange it with";
                await MarkFailedAsync($"The saved token is a user token, not a Page token, and it couldn't be turned into one: {why}", now, ct);
                return new KeepResult(KeepOutcome.Expired, why);
            }
            else
            {
                // Still works, but it can't be renewed (no app ID and secret, or no user token kept). Remember when it ends.
                await store.SetTokenExpiryAsync(Platform, check.EndsAt, ct);
            }
        }
        else
        {
            await store.SetTokenExpiryAsync(Platform, check.EndsAt, ct);
            await KeepUserTokenFreshAsync(acc, now, renewBefore, ct);
        }

        // Last, ask Meta about the account with the token we now hold, so the card (and "Live") is true today.
        var verification = await graph.VerifyAsync(Platform, acc.AccountId, token, ct);
        if (verification.Unreachable) return new KeepResult(KeepOutcome.Unreachable, verification.Error);
        await store.UpdateVerificationAsync(Platform, verification, ct);
        return new KeepResult(renewed ? KeepOutcome.Renewed : KeepOutcome.Ok);
    }

    private sealed record PageTokenResult(bool Ok, string? PageToken, string? UserToken, MetaGraphClient.TokenCheck? PageCheck, string? Error, bool Unreachable);

    /// <summary>User token, to long-lived user token, to Page token. Any step failing returns the reason.</summary>
    private async Task<PageTokenResult> MakePageTokenAsync(string pageId, string userToken, CancellationToken ct)
    {
        static PageTokenResult Failed(string? error, bool unreachable) => new(false, null, null, null, error, unreachable);

        if (!graph.HasAppCredentials)
            return Failed("the server has no Meta app ID and secret (Meta__AppId, Meta__AppSecret) to exchange it with", false);

        var longLived = await graph.ExchangeForLongLivedAsync(userToken, ct);
        if (!longLived.Ok) return Failed(longLived.Error, longLived.Unreachable);

        var page = await graph.GetPageTokenAsync(pageId, longLived.Token!, ct);
        if (!page.Ok) return Failed(page.Error, page.Unreachable);

        var pageCheck = await graph.CheckTokenAsync(page.Token!, ct);
        if (pageCheck.State == MetaGraphClient.TokenState.Unknown) return Failed(pageCheck.Error, true);
        if (pageCheck.State == MetaGraphClient.TokenState.Invalid) return Failed(pageCheck.Error ?? "the new Page token was refused", false);

        return new PageTokenResult(true, page.Token, longLived.Token, pageCheck, null, false);
    }

    /// <summary>Keeps the long-lived user token (the spare key) from running out while the Page token is fine.</summary>
    private async Task KeepUserTokenFreshAsync(StoredAccount acc, DateTimeOffset now, TimeSpan renewBefore, CancellationToken ct)
    {
        var userToken = store.UnprotectUserToken(acc);
        if (userToken is null || !graph.HasAppCredentials) return;

        var check = await graph.CheckTokenAsync(userToken, ct);
        if (check.State != MetaGraphClient.TokenState.Valid || !EndsSoon(check.ExpiresAt, now, renewBefore)) return;

        var again = await graph.ExchangeForLongLivedAsync(userToken, ct);
        if (again.Ok) await store.SaveUserTokenAsync(Platform, again.Token!, ct);
    }

    private Task MarkFailedAsync(string message, DateTimeOffset now, CancellationToken ct) =>
        store.UpdateVerificationAsync(Platform, new VerificationResult
        {
            State = VerificationState.Failed,
            CheckedAt = now,
            Error = message
        }, ct);

    private static bool EndsSoon(DateTimeOffset? endsAt, DateTimeOffset now, TimeSpan window) =>
        endsAt is { } e && e - now < window;
}
