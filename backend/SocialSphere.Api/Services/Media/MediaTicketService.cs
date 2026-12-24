using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Options;

namespace SocialSphere.Api.Services.Media;

/// <summary>
/// Short-lived links for playing a video.
///
/// A browser's video player cannot send the sign-in token with its requests, and downloading a whole video into
/// memory just to play it would be slow. So a signed-in user asks for a "ticket" for one of their own files and
/// gets back a link that works for a few minutes: <c>/api/media/play/{ticket}</c>. The ticket is not the sign-in
/// token and cannot be used for anything else. It names exactly one user and one file, it carries an expiry time,
/// and it is signed with a key derived from (but different to) the sign-in key, so it cannot be forged or altered.
/// Anyone who has the link can watch that one file until it expires, so treat it like any other private link.
///
/// The same kind of ticket also makes the short-lived public link Instagram needs to download a picture
/// (<see cref="IssueImageLink"/>) or, when it can't be sent directly, a video (<see cref="IssueVideoLink"/>). Each kind is
/// signed with its own key, so one kind of ticket can never be used as another, and they last a different time.
/// </summary>
public sealed class MediaTicketService
{
    private readonly byte[] _key;
    private readonly byte[] _imageKey;
    private readonly byte[] _videoKey;
    private readonly TimeProvider _time;
    private readonly TimeSpan _lifetime;
    private readonly TimeSpan _imageLifetime;

    public MediaTicketService(IOptions<JwtOptions> jwt, IOptions<MediaOptions> media, TimeProvider time)
    {
        _lifetime = TimeSpan.FromSeconds(Math.Clamp(media.Value.TicketSeconds, 1, 3600));
        _imageLifetime = TimeSpan.FromSeconds(Math.Clamp(media.Value.PublicLinkSeconds, 30, 3600));
        var signing = jwt.Value.SigningKey;
        if (string.IsNullOrWhiteSpace(signing) || signing.Length < 32)
            throw new InvalidOperationException("Jwt:SigningKey must be at least 32 characters. Set Jwt__SigningKey in .env.");
        // A different key from the one that signs login tokens, so one can never stand in for the other.
        _key = SHA256.HashData(Encoding.UTF8.GetBytes("socialsphere-media-ticket|" + signing));
        _imageKey = SHA256.HashData(Encoding.UTF8.GetBytes("socialsphere-media-public-image|" + signing));
        _videoKey = SHA256.HashData(Encoding.UTF8.GetBytes("socialsphere-media-public-video|" + signing));
        _time = time;
    }

    public (string Ticket, DateTimeOffset ExpiresAt) Issue(Guid userId, string name) => IssueWith(_key, _lifetime, userId, name);

    /// <summary>The user and file the ticket was issued for, or null if it is forged, damaged or out of date.</summary>
    public (Guid UserId, string Name)? Verify(string? ticket) => VerifyWith(_key, ticket);

    /// <summary>A short-lived ticket for one picture, to put in the public link Instagram downloads it from.</summary>
    public (string Ticket, DateTimeOffset ExpiresAt) IssueImageLink(Guid userId, string name) => IssueWith(_imageKey, _imageLifetime, userId, name);

    /// <summary>The user and picture a public link was issued for, or null if it is forged, damaged, out of date, or not a picture link.</summary>
    public (Guid UserId, string Name)? VerifyImageLink(string? ticket) => VerifyWith(_imageKey, ticket);

    /// <summary>A short-lived ticket for one video, to put in the public link Instagram downloads it from.</summary>
    public (string Ticket, DateTimeOffset ExpiresAt) IssueVideoLink(Guid userId, string name) => IssueWith(_videoKey, _imageLifetime, userId, name);

    public (Guid UserId, string Name)? VerifyVideoLink(string? ticket) => VerifyWith(_videoKey, ticket);

    private (string Ticket, DateTimeOffset ExpiresAt) IssueWith(byte[] key, TimeSpan lifetime, Guid userId, string name)
    {
        var expires = _time.GetUtcNow().Add(lifetime);
        var payload = $"{userId:N}|{name}|{expires.ToUnixTimeSeconds()}";
        var body = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(payload));
        return (body + "." + Sign(key, body), expires);
    }

    private (Guid UserId, string Name)? VerifyWith(byte[] key, string? ticket)
    {
        if (string.IsNullOrEmpty(ticket) || ticket.Length > 400) return null;
        var dot = ticket.IndexOf('.');
        if (dot <= 0 || dot == ticket.Length - 1) return null;

        var body = ticket[..dot];
        var given = ticket[(dot + 1)..];
        var expected = Sign(key, body);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(given), Encoding.ASCII.GetBytes(expected))) return null;

        string payload;
        try { payload = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(body)); }
        catch (FormatException) { return null; }

        var parts = payload.Split('|');
        if (parts.Length != 3) return null;
        if (!Guid.TryParseExact(parts[0], "N", out var userId)) return null;
        if (!MediaStore.IsValidName(parts[1])) return null;
        if (!long.TryParse(parts[2], out var exp) || _time.GetUtcNow().ToUnixTimeSeconds() >= exp) return null;
        return (userId, parts[1]);
    }

    private static string Sign(byte[] key, string body)
    {
        using var hmac = new HMACSHA256(key);
        return WebEncoders.Base64UrlEncode(hmac.ComputeHash(Encoding.ASCII.GetBytes(body)));
    }
}
