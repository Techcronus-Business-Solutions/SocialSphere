using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Models;
using SocialSphere.Api.Options;

namespace SocialSphere.Api.Services;

/// <summary>
/// Remembers two short-lived things for "Connect with Facebook" (and "Connect with Instagram", which is the same login
/// asking for different permissions and ending in a different account), in memory only (nothing here is written to disk or the
/// database, and a restart of the API simply ends any login in progress):
///
/// 1. The login "state": a random one-time value created when the person clicks Connect and checked when Facebook sends
///    them back. It is tied to that person, works once and runs out quickly, which is what stops someone else's login from
///    being completed in this person's account (and the reverse).
/// 2. The Pages Facebook offered once the person approved, with the tokens for them, while they pick one. The browser is
///    only ever given a random session ID and the Pages' names and IDs, never a token.
///
/// This lives in one process. If SocialSphere ever ran on several servers, this would need a shared store.
/// </summary>
public sealed class FacebookLoginStore(TimeProvider time, IOptions<MetaOptions> options)
{
    /// <summary>A person can have a few logins open (another tab, a retry) but not an unlimited pile.</summary>
    private const int MaxOpenPerUser = 5;

    /// <param name="AddingFeatures">The login was opened to turn a feature on for the account that is connected already, not to connect a new one.</param>
    public sealed record Pending(Guid UserId, SocialPlatform Platform, string UserToken, IReadOnlyList<MetaGraphClient.FacebookPage> Pages, DateTimeOffset ExpiresAt, bool AddingFeatures);

    /// <summary>Who started a login and for which platform. The platform is fixed here, so a return can't be turned into the other one.</summary>
    public sealed record Login(Guid UserId, SocialPlatform Platform, bool AddingFeatures);

    private sealed record Started(Guid UserId, SocialPlatform Platform, DateTimeOffset ExpiresAt, bool AddingFeatures);

    private readonly ConcurrentDictionary<string, Started> _started = new();
    private readonly ConcurrentDictionary<string, Pending> _pending = new();

    private TimeSpan Lifetime => TimeSpan.FromSeconds(options.Value.EffectiveLoginSeconds);

    /// <summary>Starts a login for this person and returns the state to send to Facebook.</summary>
    public string Begin(Guid userId, SocialPlatform platform = SocialPlatform.Facebook, bool addingFeatures = false)
    {
        Sweep();

        // Over the limit: forget this person's oldest open logins to make room.
        var mine = _started.Where(kv => kv.Value.UserId == userId).OrderBy(kv => kv.Value.ExpiresAt).ToList();
        foreach (var old in mine.Take(Math.Max(0, mine.Count - (MaxOpenPerUser - 1))))
            _started.TryRemove(old.Key, out _);

        var state = NewKey();
        _started[state] = new Started(userId, platform, time.GetUtcNow() + Lifetime, addingFeatures);
        return state;
    }

    /// <summary>Uses up a state. Returns who started it and for which platform, or null if it is unknown, already used or too old.</summary>
    public Login? Redeem(string? state)
    {
        if (string.IsNullOrEmpty(state) || state.Length > 200) return null;
        if (!_started.TryRemove(state, out var s)) return null;
        return s.ExpiresAt > time.GetUtcNow() ? new Login(s.UserId, s.Platform, s.AddingFeatures) : null;
    }

    /// <summary>Holds the Pages Facebook offered while the person picks one. Returns the session ID for the browser.</summary>
    public string Hold(Guid userId, SocialPlatform platform, string userToken, IReadOnlyList<MetaGraphClient.FacebookPage> pages, bool addingFeatures = false)
    {
        Sweep();

        var mine = _pending.Where(kv => kv.Value.UserId == userId).OrderBy(kv => kv.Value.ExpiresAt).ToList();
        foreach (var old in mine.Take(Math.Max(0, mine.Count - (MaxOpenPerUser - 1))))
            _pending.TryRemove(old.Key, out _);

        var id = NewKey();
        _pending[id] = new Pending(userId, platform, userToken, pages, time.GetUtcNow() + Lifetime, addingFeatures);
        return id;
    }

    /// <summary>Looks up a held login. Only the person it was made for can see it; anyone else gets null, same as "not found".</summary>
    public Pending? Peek(string? sessionId, Guid userId)
    {
        if (string.IsNullOrEmpty(sessionId) || sessionId.Length > 200) return null;
        if (!_pending.TryGetValue(sessionId, out var p)) return null;
        return p.UserId == userId && p.ExpiresAt > time.GetUtcNow() ? p : null;
    }

    public void Forget(string sessionId) => _pending.TryRemove(sessionId, out _);

    private void Sweep()
    {
        var now = time.GetUtcNow();
        foreach (var kv in _started) if (kv.Value.ExpiresAt <= now) _started.TryRemove(kv.Key, out _);
        foreach (var kv in _pending) if (kv.Value.ExpiresAt <= now) _pending.TryRemove(kv.Key, out _);
    }

    /// <summary>32 random bytes, written so they are safe inside a web address.</summary>
    private static string NewKey() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
