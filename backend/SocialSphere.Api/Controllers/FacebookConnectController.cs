using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Models;
using SocialSphere.Api.Options;
using SocialSphere.Api.Services;
using SocialSphere.Api.Services.Analytics;

namespace SocialSphere.Api.Controllers;

public sealed record FacebookLoginStartDto(string Url);

/// <summary>A Page on offer. For an Instagram login, <paramref name="InstagramUsername"/> is the linked Instagram account.</summary>
public sealed record FacebookPageDto(string Id, string Name, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? InstagramUsername = null);

/// <param name="Current">
/// Set when the login was opened to turn a feature on and the account that is connected already is on the list: the page
/// picks that one by itself, so nobody has to choose their own Page again.
/// </param>
public sealed record FacebookPagesDto(IReadOnlyList<FacebookPageDto> Pages, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Current = null);

public sealed class SelectFacebookPageRequest
{
    [Required, StringLength(40, MinimumLength = 1)]
    public string PageId { get; set; } = "";
}

/// <summary>
/// "Connect with Facebook" and "Connect with Instagram": the person approves SocialSphere on Facebook once, and the server
/// turns that into a long-lived Page token it can keep renewing. Nothing is pasted anywhere and no token ever reaches the
/// browser. Both buttons use the same steps (and the same return address, so the Meta app needs no second entry). Instagram
/// posts through the Page its professional account is linked to, so an Instagram login lists only the Pages that have one
/// and saves the Instagram account, with that Page's token, in place of the Page.
///
///   1. POST start        signed in. Returns the Facebook address to open (with a one-time state).
///   2. GET  callback     Facebook sends the browser here with a one-time code. No sign-in header is possible on a redirect,
///                        so the state (tied to the person who clicked Connect) is what identifies them. It exchanges the code
///                        for a long-lived user token, lists the Pages, then sends the browser back to the Accounts page.
///   3. GET  session/{id}         signed in. The Pages on offer (names and IDs only).
///   4. POST session/{id}/select  signed in. Saves the chosen Page and checks it with Meta.
/// </summary>
[ApiController]
[Route("api/accounts/facebook/connect")]
public sealed class FacebookConnectController(
    FacebookLoginStore logins,
    MetaGraphClient graph,
    AccountStore store,
    AccountStatusService status,
    MetaTokenKeeper keeper,
    StatsJobs stats,
    IOptions<MetaOptions> options,
    CurrentUser current,
    ILogger<FacebookConnectController> logger) : ControllerBase
{
    /// <param name="features">
    /// Features to turn on, separated by commas (see <see cref="MetaFeatures"/>). Their permissions are asked for along with
    /// everything the account can do already. Leave it out to simply connect or reconnect.
    /// </param>
    [HttpPost("start")]
    public async Task<ActionResult<FacebookLoginStartDto>> Start([FromQuery] SocialPlatform platform = SocialPlatform.Facebook, [FromQuery] string? features = null, CancellationToken ct = default)
    {
        var o = options.Value;
        var turnOn = (features ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (turnOn.Any(f => MetaFeatures.Find(platform, f) is null || !o.Offers(f)))
            return Problem(title: "That feature isn't available.", statusCode: 400);
        if (!o.HasAppCredentials)
            {
                logger.LogWarning("Connect with {Platform} can't start: Meta__AppId and Meta__AppSecret aren't set. Add them to .env and restart the API.", platform);
                return Problem(title: $"Connecting {platform} isn't available right now. Please try again later.", statusCode: 400);
            }
        if (o.EffectiveRedirectUri is not { } redirect)
            {
                logger.LogWarning("Connect with {Platform} can't start: Meta__AppUrl (or Meta__OAuthRedirectUri) isn't a valid web address.", platform);
                return Problem(title: $"Connecting {platform} isn't available right now. Please try again later.", statusCode: 400);
            }

        var account = await store.GetAsync(platform, ct);
        var state = logins.Begin(current.Id, platform, addingFeatures: turnOn.Length > 0 && account is not null);

        var query = new List<string>
        {
            "client_id=" + Uri.EscapeDataString(o.AppId!),
            "redirect_uri=" + Uri.EscapeDataString(redirect),
            "state=" + Uri.EscapeDataString(state),
            "response_type=code",
            // Facebook Login for Business apps name a configuration instead of listing permissions.
            string.IsNullOrWhiteSpace(o.LoginConfigId)
                ? "scope=" + Uri.EscapeDataString(MetaFeatures.ScopesFor(platform, turnOn, account?.Verification, o))
                : "config_id=" + Uri.EscapeDataString(o.LoginConfigId.Trim())
        };
        // Without this, Facebook doesn't ask again about a permission the person said no to before.
        if (turnOn.Length > 0) query.Add("auth_type=rerequest");
        return new FacebookLoginStartDto($"https://www.facebook.com/{o.GraphApiVersion}/dialog/oauth?" + string.Join('&', query));
    }

    /// <summary>
    /// Where Facebook sends the browser. Always ends by redirecting to the Accounts page with a short result word, never
    /// with Facebook's own text, the code, or a token in the address.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("callback")]
    public async Task<IActionResult> Callback([FromQuery] string? code, [FromQuery] string? state, [FromQuery] string? error, CancellationToken ct)
    {
        var o = options.Value;

        // The state ties this return to a person who clicked Connect, once, recently. Without a good one, do nothing.
        // It also fixes which platform this login is for, so a return can't be turned into the other one.
        if (logins.Redeem(state) is not { } login)
            return Back("expired", SocialPlatform.Facebook);
        var (userId, platform) = (login.UserId, login.Platform);

        if (!string.IsNullOrEmpty(error))
            return Back(error == "access_denied" ? "denied" : "failed", platform);
        if (string.IsNullOrWhiteSpace(code) || code.Length > 2000 || o.EffectiveRedirectUri is not { } redirect)
            return Back("failed", platform);

        var shortLived = await graph.ExchangeCodeAsync(code, redirect, ct);
        if (!shortLived.Ok)
            return Failed(platform, "exchanging the login code", shortLived.Error, shortLived.Unreachable);

        // The long-lived user token is what makes the Page tokens below last, and it is kept for renewals.
        var longLived = await graph.ExchangeForLongLivedAsync(shortLived.Token!, ct);
        if (!longLived.Ok)
            return Failed(platform, "making the long-lived token", longLived.Error, longLived.Unreachable);

        var pages = await graph.ListPagesAsync(longLived.Token!, ct, includeInstagram: platform == SocialPlatform.Instagram);
        if (!pages.Ok && pages.PermissionDenied)
        {
            logger.LogInformation("A {Platform} login finished, but Meta says it didn't include a permission needed to list the Pages: {Reason}", platform, pages.Error);
            return Back("nopermission", platform);
        }
        if (!pages.Ok)
            return Failed(platform, "listing the Pages", pages.Error, pages.Unreachable);
        if (pages.Pages.Count == 0)
        {
            logger.LogInformation("A {Platform} login finished, but Facebook shared no Pages with the app.", platform);
            return Back("nopages", platform);
        }

        // For Instagram, only a Page with a linked Instagram professional account is any use.
        IReadOnlyList<MetaGraphClient.FacebookPage> offered = platform == SocialPlatform.Instagram
            ? pages.Pages.Where(p => p.InstagramId is not null).ToList()
            : pages.Pages;
        if (offered.Count == 0)
        {
            logger.LogInformation("An Instagram login finished, but none of the {Count} Page(s) shared has a linked Instagram professional account. The Pages Facebook shared: {Pages}. Check that the Instagram account is a professional account linked to one of them, and that you can manage that Page.",
                pages.Pages.Count, string.Join(", ", pages.Pages.Take(20).Select(p => $"\"{p.Name}\" ({p.Id})")));
            return Back("noinstagram", platform);
        }

        var session = logins.Hold(userId, platform, longLived.Token!, offered, login.AddingFeatures);
        logger.LogInformation("A {Platform} login finished. {Count} account(s) were offered.", platform, offered.Count);
        return Back("choose", platform, session);
    }

    [HttpGet("session/{id}")]
    public async Task<ActionResult<FacebookPagesDto>> GetSession(string id, CancellationToken ct)
    {
        if (logins.Peek(id, current.Id) is not { } pending) return NotFound(Gone());

        string? same = null;
        if (pending.AddingFeatures && await store.GetAsync(pending.Platform, ct) is { } acc)
            same = pending.Pages.FirstOrDefault(p => (pending.Platform == SocialPlatform.Instagram ? p.InstagramId : p.Id) == acc.AccountId)?.Id;
        return new FacebookPagesDto([.. pending.Pages.Select(p => new FacebookPageDto(p.Id, p.Name, p.InstagramUsername))], same);
    }

    [HttpPost("session/{id}/select")]
    public async Task<ActionResult<AccountStatusDto>> Select(string id, SelectFacebookPageRequest req, CancellationToken ct)
    {
        if (logins.Peek(id, current.Id) is not { } pending) return NotFound(Gone());

        // Only a Page Facebook actually offered for this login can be picked, whatever the browser sends.
        var page = pending.Pages.FirstOrDefault(p => p.Id == req.PageId.Trim());
        if (page is null)
            return Problem(title: "That Page wasn't part of this connection. Click Connect to start again.", statusCode: 400);

        // Which platform this is comes from the login that was started, never from what the browser sends now.
        var platform = pending.Platform;
        if (platform == SocialPlatform.Instagram)
        {
            // Instagram posts through the Page's token, but the account that is saved (and posted to) is the Instagram one.
            if (page.InstagramId is null)
                return Problem(title: "That Page doesn't have an Instagram account linked to it.", statusCode: 400);
            var name = string.IsNullOrWhiteSpace(page.InstagramUsername) ? page.Name : "@" + page.InstagramUsername;
            await store.SaveConnectedAsync(platform, name, page.InstagramId, page.Token, pending.UserToken, ct);
        }
        else
        {
            await store.SaveConnectedAsync(platform, page.Name, page.Id, page.Token, pending.UserToken, ct);
        }
        logins.Forget(id);

        // Check it with Meta straight away so the card shows the truth (Verified, permissions, Live or not).
        await keeper.KeepLiveAsync(platform, ct);
        var now = await status.GetStatusAsync(platform, ct);
        var off = now.Features.Where(f => f is { Offered: true, On: false } && f.Missing.Count > 0).SelectMany(f => f.Missing).Distinct().ToList();
        if (pending.AddingFeatures && off.Count > 0)
            logger.LogWarning("After turning features on for {Platform}, these permissions are still missing: {Permissions}. {Advice}", platform, string.Join(", ", off),
                string.IsNullOrWhiteSpace(options.Value.LoginConfigId)
                    ? "If Facebook's window didn't ask for them, add them to a use case of your Meta app first."
                    : "The login uses the configuration in Meta__LoginConfigId, and Facebook asks only for what is in it. Add them there: your Meta app, Facebook Login for Business, Configurations.");
        // So the Analytics page has real numbers by the time the person opens it.
        if (now.Features.Any(f => f.Key == MetaFeatures.Insights && f.On)) stats.Start(current.Id, always: true);
        return now;
    }

    private IActionResult Failed(SocialPlatform platform, string step, string? why, bool unreachable)
    {
        logger.LogWarning("Connect with {Platform} failed while {Step}: {Reason}", platform, step, why);
        return Back(unreachable ? "unreachable" : "failed", platform);
    }

    /// <summary>The Accounts page address for a result: ?facebook=word or ?instagram=word, so the page knows which card it is about.</summary>
    private RedirectResult Back(string result, SocialPlatform platform, string? session = null)
    {
        var app = options.Value.EffectiveAppUrl ?? "";
        var key = platform == SocialPlatform.Instagram ? "instagram" : "facebook";
        var url = $"{app}/settings/accounts?{key}={result}" + (session is null ? "" : "&session=" + Uri.EscapeDataString(session));
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        return Redirect(url);
    }

    private static ProblemDetails Gone() =>
        new() { Title = "That connection attempt timed out. Click Connect to start again.", Status = 404 };
}
