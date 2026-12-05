using System.ComponentModel.DataAnnotations;
using SocialSphere.Api.Domain;

namespace SocialSphere.Api.Models;

public sealed class LoginRequest
{
    [Required, EmailAddress, StringLength(254)]
    public string Email { get; set; } = "";

    [Required, StringLength(200, MinimumLength = 1)]
    public string Password { get; set; } = "";
}

/// <summary>Who is signed in. Never contains the password hash.</summary>
public sealed record UserDto(Guid Id, string DisplayName, string Email, string? BusinessName, string TimeZone, bool IsDemo, PlanTier Plan);

public sealed record LoginResponse(string Token, DateTimeOffset ExpiresAt, UserDto User);

/// <summary>Lets the login page decide whether to offer the demo button and the "Create an account" link. Never includes the demo password.</summary>
public sealed record AuthOptionsDto(bool DemoEnabled, string? DemoEmail, bool RegistrationEnabled);
