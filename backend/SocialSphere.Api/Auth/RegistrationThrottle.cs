using System.Collections.Concurrent;

namespace SocialSphere.Api.Auth;

/// <summary>
/// Limits how many sign-ups one IP address can attempt in an hour. In-memory (resets when the API restarts, which is
/// fine for a local demo). Only attempts that got as far as being checked against the database are counted, so
/// fixing typos in the form does not use up the allowance.
/// </summary>
public sealed class RegistrationThrottle(TimeProvider time)
{
    private static readonly TimeSpan Window = TimeSpan.FromHours(1);
    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _hits = new();

    /// <summary>Records an attempt and returns 0, or returns how many seconds to wait.</summary>
    public int TryAcquire(string key, int limit)
    {
        limit = Math.Max(1, limit);
        var now = time.GetUtcNow();
        var queue = _hits.GetOrAdd(key, _ => new Queue<DateTimeOffset>());
        lock (queue)
        {
            while (queue.Count > 0 && now - queue.Peek() >= Window) queue.Dequeue();
            if (queue.Count >= limit)
                return Math.Max(1, (int)Math.Ceiling((queue.Peek() + Window - now).TotalSeconds));
            queue.Enqueue(now);
            return 0;
        }
    }
}
