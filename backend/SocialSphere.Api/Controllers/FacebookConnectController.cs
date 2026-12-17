using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Models;
using SocialSphere.Api.Options;
using SocialSphere.Api.Services;

namespace SocialSphere.Api.Controllers;

public sealed record FacebookLoginStartDto(string Url);

public sealed record FacebookPageDto(string Id, string Name);

public sealed record FacebookPagesDto(IReadOnlyList<FacebookPageDto> Pages);

public sealed class SelectFacebookPageRequest
{
    [Required, StringLength(40, MinimumLength = 1)]
    public string PageId { get; set; } = "";
}

/// <summary>
/// "Connect with Facebook": the person approves SocialSphere on Facebook once, and the server turns that into a long-lived
/// Page token it can keep renewing. Nothing is pasted anywhere and no token ever reaches the browser.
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
    IOptions<MetaOptions> options,
    CurrentUser current,
    ILogger<FacebookConnectController> logger) : ControllerBase
{
    [HttpPost("start")]
    public ActionResult<FacebookLoginStartDto> Start()
    {
        var o = options.Value;
        if (!o.HasAppCredentials)
            return Problem(title: "Meta__AppId and Meta__AppSecret aren't set on the server, so Connect with Facebook can't start. Add them to .env and restart the API.", statusCode: 400);
        if (o.EffectiveRedirectUri is not { } redirect)
            return Problem(title: "Meta__AppUrl (or Meta__OAuthRedirectUri) isn't a valid web address, so Connect with Facebook can't start.", statusCode: 400);

        var state = logins.Begin(current.Id);

        var query = new List<string>
        {
            "client_id=" + Uri.EscapeDataString(o.AppId!),
            "redirect_uri=" + Uri.EscapeDataString(redirect),
            "state=" + Uri.EscapeDataString(state),
            "response_type=code",
            // Facebook Login for Business apps name a configuration instead of listing permissions.
            string.IsNullOrWhiteSpace(o.LoginConfigId)
                ? "scope=" + Uri.EscapeDataString(MetaOptions.LoginScopes)
                : "config_id=" + Uri.EscapeDataString(o.LoginConfigId.Trim())
        };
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
        if (logins.Redeem(state) is not { } userId)
            return Back("expired");

        if (!string.IsNullOrEmpty(error))
            return Back(error == "access_denied" ? "denied" : "failed");
        if (string.IsNullOrWhiteSpace(code) || code.Length > 2000 || o.EffectiveRedirectUri is not { } redirect)
            return Back("failed");

        var shortLived = await graph.ExchangeCodeAsync(code, redirect, ct);
        if (!shortLived.Ok)
            return Failed("exchanging the login code", shortLived.Error, shortLived.Unreachable);

        // The long-lived user token is what makes the Page tokens below last, and it is kept for renewals.
        var longLived = await graph.ExchangeForLongLivedAsync(shortLived.Token!, ct);
        if (!longLived.Ok)
            return Failed("making the long-lived token", longLived.Error, longLived.Unreachable);

        var pages = await graph.ListPagesAsync(longLived.Token!, ct);
        if (!pages.Ok)
            return Failed("listing the Pages", pages.Error, pages.Unreachable);
        if (pages.Pages.Count == 0)
        {
            logger.LogInformation("A Facebook login finished, but Facebook shared no Pages with the app.");
            return Back("nopages");
        }

        var session = logins.Hold(userId, longLived.Token!, pages.Pages);
        logger.LogInformation("A Facebook login finished. {Count} Page(s) were offered.", pages.Pages.Count);
        return Back("choose", session);
    }

    [HttpGet("session/{id}")]
    public ActionResult<FacebookPagesDto> GetSession(string id)
    {
        if (logins.Peek(id, current.Id) is not { } pending) return NotFound(Gone());
        return new FacebookPagesDto([.. pending.Pages.Select(p => new FacebookPageDto(p.Id, p.Name))]);
    }

    [HttpPost("session/{id}/select")]
    public async Task<ActionResult<AccountStatusDto>> Select(string id, SelectFacebookPageRequest req, CancellationToken ct)
    {
        if (logins.Peek(id, current.Id) is not { } pending) return NotFound(Gone());

        // Only a Page Facebook actually offered for this login can be picked, whatever the browser sends.
        var page = pending.Pages.FirstOrDefault(p => p.Id == req.PageId.Trim());
        if (page is null)
            return Problem(title: "That Page wasn't one of the Pages Facebook shared for this login.", statusCode: 400);

        await store.SaveConnectedAsync(SocialPlatform.Facebook, page.Name, page.Id, page.Token, pending.UserToken, ct);
        logins.Forget(id);

        // Check it with Meta straight away so the card shows the truth (Verified, permissions, Live or not).
        await keeper.KeepLiveAsync(ct);
        return await status.GetStatusAsync(SocialPlatform.Facebook, ct);
    }

    private IActionResult Failed(string step, string? why, bool unreachable)
    {
        logger.LogWarning("Connect with Facebook failed while {Step}: {Reason}", step, why);
        return Back(unreachable ? "unreachable" : "failed");
    }

    private RedirectResult Back(string result, string? session = null)
    {
        var app = options.Value.EffectiveAppUrl ?? "";
        var url = $"{app}/settings/accounts?facebook={result}" + (session is null ? "" : "&session=" + Uri.EscapeDataString(session));
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        return Redirect(url);
    }

    private static ProblemDetails Gone() =>
        new() { Title = "That Facebook login ended or was already used. Click Connect with Facebook again.", Status = 404 };
}
