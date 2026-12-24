using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Infrastructure;
using SocialSphere.Api.Models;
using SocialSphere.Api.Options;
using SocialSphere.Api.Persistence;
using SocialSphere.Api.Services;

namespace SocialSphere.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(
    AppDbContext db,
    IPasswordHasher<User> hasher,
    JwtTokenService tokens,
    LoginThrottle throttle,
    CurrentUser current,
    IOptions<DemoOptions> demo,
    IOptions<RegistrationOptions> registration,
    RegistrationThrottle registrationThrottle,
    DemoDataService demoData,
    TokenKeepAliveService tokenKeepAlive,
    TimeProvider time,
    ILogger<AuthController> logger) : ControllerBase
{
    // A real hash of a random password, checked when the email is unknown so that "no such user" and
    // "wrong password" take about the same time.
    private static readonly string DummyHash = new PasswordHasher<User>().HashPassword(new User(), Guid.NewGuid().ToString("N"));

    [AllowAnonymous]
    [HttpGet("options")]
    public AuthOptionsDto Options() =>
        new(demo.Value.Enabled, demo.Value.Enabled ? demo.Value.Email : null, registration.Value.Enabled);

    [AllowAnonymous]
    [HttpPost("login")]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest req, CancellationToken ct)
    {
        var normalized = Normalize(req.Email);

        var wait = throttle.RetryAfterSeconds(normalized);
        if (wait > 0)
        {
            Response.Headers.RetryAfter = wait.ToString();
            return Problem(
                title: $"Too many sign-in attempts. Please wait {Math.Max(1, (wait + 59) / 60)} minute(s) and try again.",
                statusCode: StatusCodes.Status429TooManyRequests);
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.NormalizedEmail == normalized, ct);
        // The demo workspace's password is public, so it is no way in once the demo is turned off.
        if (user is { IsDemo: true } && !demo.Value.Enabled) user = null;
        var verdict = hasher.VerifyHashedPassword(user ?? new User(), user?.PasswordHash ?? DummyHash, req.Password);

        if (user is null || verdict == PasswordVerificationResult.Failed)
        {
            throttle.RecordFailure(normalized);
            logger.LogInformation("Failed sign-in attempt.");
            return Problem(title: "That email and password don't match.", statusCode: StatusCodes.Status401Unauthorized);
        }

        throttle.Reset(normalized);
        if (verdict == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = hasher.HashPassword(user, req.Password);
            await db.SaveChangesAsync(ct);
        }

        // Make sure the Facebook connection is live now that someone is here (renews the token if it is running out).
        await tokenKeepAlive.CheckOnSignInAsync(user.Id, ct);
        return IssueToken(user);
    }

    /// <summary>
    /// Creates a new account on the plan the person chose and signs them in. Nothing is charged for any plan: this demo
    /// never collects card details, and a paid plan only needs the person to confirm they understand that.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("register")]
    public async Task<ActionResult<LoginResponse>> Register(RegisterRequest req, CancellationToken ct)
    {
        if (!registration.Value.Enabled)
            return Problem(title: "New sign-ups are paused right now. If you already have an account, sign in.", statusCode: StatusCodes.Status403Forbidden);

        var tier = req.Plan!.Value;
        var name = req.DisplayName.Trim();
        var email = req.Email.Trim();
        var organization = string.IsNullOrWhiteSpace(req.OrganizationName) ? null : req.OrganizationName.Trim();
        var zone = TimeZones.Find(req.TimeZone);

        var errors = new Dictionary<string, string[]>();
        if (name.Length < 2 || name.Any(char.IsControl)) errors["displayName"] = ["Enter your name (at least 2 characters)."];
        if (!Enum.IsDefined(tier)) errors["plan"] = ["Choose one of the plans."];
        if (organization is { Length: < 2 } || organization?.Any(char.IsControl) == true)
            errors["organizationName"] = ["Enter the name of your business or organization."];
        else if (tier != PlanTier.Demo && organization is null)
            errors["organizationName"] = [$"Tell us which business or organization this {tier} account is for."];
        if (PasswordRules.Check(req.Password, email, name) is { } weak) errors["password"] = [weak];
        if (zone is null) errors["timeZone"] = ["Choose your time zone from the list."];
        if (tier != PlanTier.Demo && !req.AcknowledgeSimulatedBilling)
            errors["acknowledgeSimulatedBilling"] = ["Please confirm you understand that billing is in preview and nothing is charged yet."];
        if (errors.Count > 0) return ValidationProblem(new ValidationProblemDetails(errors));

        // Only attempts that passed the checks above use up the allowance, so fixing typos is free.
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var wait = registrationThrottle.TryAcquire(ip, registration.Value.MaxPerHourPerIp);
        if (wait > 0)
        {
            Response.Headers.RetryAfter = wait.ToString();
            return Problem(
                title: $"Too many accounts have been created from this network recently. Please wait {Math.Max(1, (wait + 59) / 60)} minute(s) and try again.",
                statusCode: StatusCodes.Status429TooManyRequests);
        }

        var normalized = Normalize(email);
        if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalized, ct)) return EmailTaken();

        var user = new User
        {
            Id = Guid.NewGuid(),
            DisplayName = name,
            Email = email,
            NormalizedEmail = normalized,
            BusinessName = organization,
            TimeZone = TimeZones.IanaId(zone!),
            IsDemo = false,
            Plan = tier,
            PlanChangedAtUtc = time.GetUtcNow().UtcDateTime
        };
        user.PasswordHash = hasher.HashPassword(user, req.Password);
        db.Users.Add(user);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two sign-ups with the same email at the same moment: the database's unique index lets only one through.
            if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalized, ct)) return EmailTaken();
            throw;
        }

        if (req.StartWithSampleContent)
        {
            try { await demoData.ResetContentAsync(user.Id, ct); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The account exists and works; it just starts empty.
                logger.LogWarning("Could not add the sample content to a new account: {Reason}", ex.Message);
            }
        }

        logger.LogInformation("New account created on the {Plan} plan.", tier);
        return Created("/api/auth/me", IssueToken(user));
    }

    private ObjectResult EmailTaken() =>
        Problem(title: "An account with that email already exists. Sign in instead.", statusCode: StatusCodes.Status409Conflict);

    /// <summary>One-click sign-in as the seeded demo user. Only exists while Demo:Enabled is true.</summary>
    [AllowAnonymous]
    [HttpPost("demo")]
    public async Task<ActionResult<LoginResponse>> DemoLogin(CancellationToken ct)
    {
        if (!demo.Value.Enabled)
            return Problem(title: "The demo account isn't available.", statusCode: StatusCodes.Status404NotFound);

        var user = await db.Users.FirstOrDefaultAsync(u => u.NormalizedEmail == Normalize(demo.Value.Email) && u.IsDemo, ct);
        if (user is null)
            return Problem(
                title: "The demo account isn't ready yet. Please try again in a moment.",
                statusCode: StatusCodes.Status503ServiceUnavailable);

        await tokenKeepAlive.CheckOnSignInAsync(user.Id, ct);
        return IssueToken(user);
    }

    [HttpGet("me")]
    public async Task<ActionResult<UserDto>> Me(CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == current.Id, ct);
        return user is null ? Unauthorized() : ToDto(user);
    }

    private LoginResponse IssueToken(User user)
    {
        var (token, expires) = tokens.Create(user);
        return new LoginResponse(token, expires, ToDto(user));
    }

    public static UserDto ToDto(User u) => new(u.Id, u.DisplayName, u.Email, u.BusinessName, u.TimeZone, u.IsDemo, u.Plan);
    public static string Normalize(string email) => email.Trim().ToUpperInvariant();
}
