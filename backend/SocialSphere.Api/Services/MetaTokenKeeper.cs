using Microsoft.Extensions.Options;
using SocialSphere.Api.Models;
using SocialSphere.Api.Options;

namespace SocialSphere.Api.Services;

public enum KeepOutcome
{
    /// <summary>No account for the platform, or no token that can be read. The account card already says what is missing.</summary>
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
/// Keeps the signed-in user's Facebook or Instagram connection able to post. A pasted Explorer token only lasts an hour or two, so
/// this turns a user token into the long-lived kind: the user token is exchanged for a 60-day one, and the Page token
/// made from that does not expire. The long-lived user token is kept (encrypted) so a Page token that stops working can
/// be replaced without asking anyone. It runs when a token is saved, when "Verify connection" is clicked, when the person
/// signs in, and every few hours in the background (see <see cref="TokenKeepAliveService"/>).
///
/// Instagram is handled the same way. Instagram posts through the Page token of the Facebook Page its professional
/// account is linked to, so a new Page token is found by asking Meta for the person's Pages (with the long-lived user
/// token) and picking the one whose linked Instagram account is this one.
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
    /// <summary>Checks the token, renews it if needed and re-verifies the account. Never throws (apart from cancellation).</summary>
    public async Task<KeepResult> KeepLiveAsync(SocialPlatform platform, CancellationToken ct)
    {
        try { return await RunAsync(platform, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Checking the {Platform} token failed unexpectedly. The account was left as it was.", platform);
            return new KeepResult(KeepOutcome.Unreachable, "The check could not finish.");
        }
    }

    private async Task<KeepResult> RunAsync(SocialPlatform platform, CancellationToken ct)
    {
        var acc = await store.GetAsync(platform, ct);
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
            var made = seed is null ? null : await MakePageTokenAsync(platform, acc.AccountId, seed, ct);

            if (made is { Unreachable: true })
                return new KeepResult(KeepOutcome.Unreachable, made.Error);

            if (made is { Ok: true })
            {
                await store.SaveTokensAsync(platform, made.PageToken!, made.UserToken!, made.PageCheck!.EndsAt, ct);
                token = made.PageToken!;
                renewed = true;
                logger.LogInformation("The {Platform} token was renewed. Meta {Ends}.", platform,
                    made.PageCheck.EndsAt is { } e ? $"ends its access on {e:yyyy-MM-dd}" : "reports no end date");
            }
            else if (check.State == MetaGraphClient.TokenState.Invalid)
            {
                var why = check.Error ?? "the saved token is no longer valid";
                // When a spare user token was tried and the renewal failed for a reason of its own (an Instagram account that
                // isn't linked to any of the person's Pages any more, say), that reason is the useful part.
                var renewalWhy = made?.Error is { Length: > 0 } e && e != why ? $" It couldn't be renewed: {e}." : "";
                logger.LogWarning("The saved {Platform} token no longer works ({Why}).{RenewalWhy}", platform, why, renewalWhy);
                await MarkFailedAsync(platform, made?.NotLinked == true ? NotLinkedText : $"Your connection to {platform} has ended. Click Reconnect with {platform} to start posting again.", now, ct);
                return new KeepResult(KeepOutcome.Expired, why);
            }
            else if (isUserToken)
            {
                // A user token can't post to a Page, and it couldn't be turned into a Page token. Say so plainly.
                var why = made?.Error ?? "the server has no Meta app ID and secret to exchange it with";
                logger.LogWarning("The saved {Platform} token is a user token and couldn't be turned into a Page token: {Why}", platform, why);
                await MarkFailedAsync(platform, made?.NotLinked == true ? NotLinkedText : $"We couldn't finish setting up your {platform} connection. Click Reconnect with {platform} to try again.", now, ct);
                return new KeepResult(KeepOutcome.Expired, why);
            }
            else
            {
                // Still works, but it can't be renewed (no app ID and secret, or no user token kept). Remember when it ends.
                await store.SetTokenExpiryAsync(platform, check.EndsAt, ct);
            }
        }
        else
        {
            await store.SetTokenExpiryAsync(platform, check.EndsAt, ct);
            await KeepUserTokenFreshAsync(platform, acc, now, renewBefore, ct);
        }

        // Last, ask Meta about the account with the token we now hold, so the card (and "Live") is true today.
        var verification = await graph.VerifyAsync(platform, acc.AccountId, token, ct);
        if (verification.Unreachable) return new KeepResult(KeepOutcome.Unreachable, verification.Error);
        await store.UpdateVerificationAsync(platform, verification, ct);
        return new KeepResult(renewed ? KeepOutcome.Renewed : KeepOutcome.Ok);
    }

    private const string NotLinkedText = "Your Instagram account isn't linked to a Facebook Page you manage any more. Link it again in Instagram, then click Reconnect with Instagram.";

    private sealed record PageTokenResult(bool Ok, string? PageToken, string? UserToken, MetaGraphClient.TokenCheck? PageCheck, string? Error, bool Unreachable, bool NotLinked = false);

    /// <summary>User token, to long-lived user token, to Page token. Any step failing returns the reason.</summary>
    private async Task<PageTokenResult> MakePageTokenAsync(SocialPlatform platform, string accountId, string userToken, CancellationToken ct)
    {
        static PageTokenResult Failed(string? error, bool unreachable, bool notLinked = false) => new(false, null, null, null, error, unreachable, notLinked);

        if (!graph.HasAppCredentials)
            return Failed("This connection can't be renewed automatically right now. Please reconnect when asked.", false);

        var longLived = await graph.ExchangeForLongLivedAsync(userToken, ct);
        if (!longLived.Ok) return Failed(longLived.Error, longLived.Unreachable);

        // Facebook: the account ID is the Page, so ask for its token. Instagram: the account ID is the Instagram account,
        // which posts through the token of the Page it is linked to, so find that Page among the person's Pages.
        MetaGraphClient.TokenResult page;
        if (platform == SocialPlatform.Instagram)
        {
            var pages = await graph.ListPagesAsync(longLived.Token!, ct, includeInstagram: true);
            if (!pages.Ok) return Failed(pages.Error, pages.Unreachable);
            var linked = pages.Pages.FirstOrDefault(p => p.InstagramId == accountId);
            if (linked is null)
                return Failed("none of the Pages this login manages is linked to that Instagram account. Click Reconnect with Instagram and tick the Page it is linked to", false, notLinked: true);
            page = new MetaGraphClient.TokenResult(true, linked.Token, null, false);
        }
        else
        {
            page = await graph.GetPageTokenAsync(accountId, longLived.Token!, ct);
            if (!page.Ok) return Failed(page.Error, page.Unreachable);
        }

        var pageCheck = await graph.CheckTokenAsync(page.Token!, ct);
        if (pageCheck.State == MetaGraphClient.TokenState.Unknown) return Failed(pageCheck.Error, true);
        if (pageCheck.State == MetaGraphClient.TokenState.Invalid) return Failed(pageCheck.Error ?? "the new Page token was refused", false);

        return new PageTokenResult(true, page.Token, longLived.Token, pageCheck, null, false);
    }

    /// <summary>Keeps the long-lived user token (the spare key) from running out while the Page token is fine.</summary>
    private async Task KeepUserTokenFreshAsync(SocialPlatform platform, StoredAccount acc, DateTimeOffset now, TimeSpan renewBefore, CancellationToken ct)
    {
        var userToken = store.UnprotectUserToken(acc);
        if (userToken is null || !graph.HasAppCredentials) return;

        var check = await graph.CheckTokenAsync(userToken, ct);
        if (check.State != MetaGraphClient.TokenState.Valid || !EndsSoon(check.ExpiresAt, now, renewBefore)) return;

        var again = await graph.ExchangeForLongLivedAsync(userToken, ct);
        if (again.Ok) await store.SaveUserTokenAsync(platform, again.Token!, ct);
    }

    private Task MarkFailedAsync(SocialPlatform platform, string message, DateTimeOffset now, CancellationToken ct) =>
        store.UpdateVerificationAsync(platform, new VerificationResult
        {
            State = VerificationState.Failed,
            CheckedAt = now,
            Error = message
        }, ct);

    private static bool EndsSoon(DateTimeOffset? endsAt, DateTimeOffset now, TimeSpan window) =>
        endsAt is { } e && e - now < window;
}
