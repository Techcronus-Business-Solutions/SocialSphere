using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Options;

namespace SocialSphere.Api.Auth;

public enum TokenStatus { Valid, Expired, Invalid }

public sealed record TokenValidation(TokenStatus Status, Guid UserId = default, string? Email = null, string? Name = null, string? Reason = null);

/// <summary>
/// Creates and checks standard JWTs (RFC 7519, HS256) using only the .NET base library, so the demo
/// needs no extra packages. Only HS256 is accepted, the signature is compared in constant time, and
/// issuer, audience, expiry and not-before are all enforced. The tokens work with any JWT library,
/// so this can be swapped for Microsoft.AspNetCore.Authentication.JwtBearer without changing the app.
/// </summary>
public sealed class JwtTokenService
{
    private static readonly byte[] HeaderJson = Encoding.UTF8.GetBytes("""{"alg":"HS256","typ":"JWT"}""");
    private static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(30);

    private readonly byte[] _key;
    private readonly JwtOptions _options;
    private readonly TimeProvider _time;

    public JwtTokenService(IOptions<JwtOptions> options, TimeProvider time, ILogger<JwtTokenService> logger)
    {
        _options = options.Value;
        _time = time;

        var key = _options.SigningKey;
        if (string.IsNullOrWhiteSpace(key) || key.Length < 32)
            throw new InvalidOperationException("Jwt:SigningKey must be at least 32 characters. Set Jwt__SigningKey in .env.");
        _key = Encoding.UTF8.GetBytes(key);

        if (key.StartsWith("replace-with", StringComparison.OrdinalIgnoreCase))
            logger.LogWarning("Jwt__SigningKey is still the placeholder from .env.example. Fine for a local demo; use a random value anywhere else.");
    }

    public (string Token, DateTimeOffset ExpiresAt) Create(User user)
    {
        var now = _time.GetUtcNow();
        var expires = now.AddMinutes(_options.ExpiryMinutes);

        using var payload = new MemoryStream();
        using (var w = new Utf8JsonWriter(payload))
        {
            w.WriteStartObject();
            w.WriteString("sub", user.Id.ToString());
            w.WriteString("email", user.Email);
            w.WriteString("name", user.DisplayName);
            w.WriteString("iss", _options.Issuer);
            w.WriteString("aud", _options.Audience);
            w.WriteNumber("iat", now.ToUnixTimeSeconds());
            w.WriteNumber("nbf", now.ToUnixTimeSeconds());
            w.WriteNumber("exp", expires.ToUnixTimeSeconds());
            w.WriteString("jti", Guid.NewGuid().ToString("N"));
            w.WriteEndObject();
        }

        var signingInput = $"{WebEncoders.Base64UrlEncode(HeaderJson)}.{WebEncoders.Base64UrlEncode(payload.ToArray())}";
        var signature = HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes(signingInput));
        return ($"{signingInput}.{WebEncoders.Base64UrlEncode(signature)}", expires);
    }

    public TokenValidation Validate(string token)
    {
        try
        {
            var parts = token.Split('.');
            if (parts.Length != 3) return Invalid("Malformed token.");

            // The header must be exactly what we issue: this rejects "alg":"none" and algorithm-swap tricks.
            if (!CryptographicOperations.FixedTimeEquals(WebEncoders.Base64UrlDecode(parts[0]), HeaderJson))
                return Invalid("Unsupported token header.");

            var expected = HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"));
            var actual = WebEncoders.Base64UrlDecode(parts[2]);
            if (!CryptographicOperations.FixedTimeEquals(expected, actual))
                return Invalid("Bad signature.");

            using var doc = JsonDocument.Parse(WebEncoders.Base64UrlDecode(parts[1]));
            var root = doc.RootElement;

            if (Str(root, "iss") != _options.Issuer || Str(root, "aud") != _options.Audience)
                return Invalid("Wrong issuer or audience.");
            if (!Guid.TryParse(Str(root, "sub"), out var userId))
                return Invalid("Missing subject.");

            var now = _time.GetUtcNow();
            if (!root.TryGetProperty("exp", out var exp) || !exp.TryGetInt64(out var expSeconds))
                return Invalid("Missing expiry.");
            if (now > DateTimeOffset.FromUnixTimeSeconds(expSeconds) + ClockSkew)
                return new TokenValidation(TokenStatus.Expired, userId, Reason: "Token expired.");
            if (root.TryGetProperty("nbf", out var nbf) && nbf.TryGetInt64(out var nbfSeconds)
                && now < DateTimeOffset.FromUnixTimeSeconds(nbfSeconds) - ClockSkew)
                return Invalid("Token not valid yet.");

            return new TokenValidation(TokenStatus.Valid, userId, Str(root, "email"), Str(root, "name"));
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException)
        {
            return Invalid("Unreadable token.");
        }
    }

    public ClaimsPrincipal ToPrincipal(TokenValidation v, string scheme)
    {
        var identity = new ClaimsIdentity(scheme, ClaimTypes.Name, ClaimTypes.Role);
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, v.UserId.ToString()));
        if (v.Email is not null) identity.AddClaim(new Claim(ClaimTypes.Email, v.Email));
        if (v.Name is not null) identity.AddClaim(new Claim(ClaimTypes.Name, v.Name));
        return new ClaimsPrincipal(identity);
    }

    private static TokenValidation Invalid(string reason) => new(TokenStatus.Invalid, Reason: reason);

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
}
