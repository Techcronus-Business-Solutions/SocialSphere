using System.Collections.Concurrent;

namespace SocialSphere.Api.Auth;

/// <summary>
/// Slows down password guessing: after too many failed sign-ins for the same email the account is
/// locked for a few minutes. In-memory, so it resets when the API restarts (fine for a local demo).
/// </summary>
public sealed class LoginThrottle(TimeProvider time)
{
    public const int MaxFailures = 8;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<string, (int Failures, DateTimeOffset WindowStart)> _state = new();

    /// <summary>Seconds until another attempt is allowed, or 0 if allowed now.</summary>
    public int RetryAfterSeconds(string key)
    {
        if (!_state.TryGetValue(key, out var s)) return 0;
        var now = time.GetUtcNow();
        if (now - s.WindowStart >= Window) { _state.TryRemove(key, out _); return 0; }
        return s.Failures >= MaxFailures ? (int)Math.Ceiling((s.WindowStart + Window - now).TotalSeconds) : 0;
    }

    public void RecordFailure(string key)
    {
        var now = time.GetUtcNow();
        _state.AddOrUpdate(key,
            _ => (1, now),
            (_, s) => now - s.WindowStart >= Window ? (1, now) : (s.Failures + 1, s.WindowStart));
    }

    public void Reset(string key) => _state.TryRemove(key, out _);
}
