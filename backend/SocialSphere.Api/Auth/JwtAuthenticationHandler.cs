using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Persistence;

namespace SocialSphere.Api.Auth;

/// <summary>
/// Reads "Authorization: Bearer &lt;jwt&gt;", validates it and signs the request in as that user.
/// An expired token gets its own error code ("token_expired") so the Angular app can say
/// "your session expired" instead of a generic failure.
/// </summary>
public sealed class JwtAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    JwtTokenService tokens,
    AppDbContext db)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Bearer";
    private const string FailureKey = "auth_failure";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (string.IsNullOrEmpty(header)) return AuthenticateResult.NoResult();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return AuthenticateResult.NoResult();

        var result = tokens.Validate(header["Bearer ".Length..].Trim());
        switch (result.Status)
        {
            case TokenStatus.Expired:
                Context.Items[FailureKey] = "token_expired";
                return AuthenticateResult.Fail("Token expired.");
            case TokenStatus.Invalid:
                Context.Items[FailureKey] = "token_invalid";
                return AuthenticateResult.Fail(result.Reason ?? "Invalid token.");
        }

        // A valid token for a user that no longer exists (for example after a database reset) must not work.
        if (!await db.Users.AnyAsync(u => u.Id == result.UserId, Context.RequestAborted))
        {
            Context.Items[FailureKey] = "token_invalid";
            return AuthenticateResult.Fail("User no longer exists.");
        }

        var principal = tokens.ToPrincipal(result, SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        var code = Context.Items[FailureKey] as string ?? "unauthenticated";
        var (title, wwwAuth) = code switch
        {
            "token_expired" => ("Your session has expired. Please sign in again.", "Bearer error=\"invalid_token\", error_description=\"The token expired\""),
            "token_invalid" => ("Your sign-in is no longer valid. Please sign in again.", "Bearer error=\"invalid_token\""),
            _ => ("Sign in to continue.", "Bearer")
        };

        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = wwwAuth;
        var problem = new ProblemDetails { Status = 401, Title = title };
        problem.Extensions["code"] = code;
        await Response.WriteAsJsonAsync(problem, (System.Text.Json.JsonSerializerOptions?)null, "application/problem+json");
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }
}
