using System.Collections.Concurrent;

namespace SocialSphere.Api.Services.Studio;

/// <summary>
/// Caps how many AI requests one user can make in ten minutes, so a stuck button or a script cannot run up the
/// OpenAI bill. In-memory (resets when the API restarts). Only applies while OpenAI is actually in use.
/// </summary>
public sealed class StudioThrottle(TimeProvider time)
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
    private readonly ConcurrentDictionary<Guid, Queue<DateTimeOffset>> _hits = new();

    /// <summary>
    /// Records a request and returns 0, or returns how many seconds the user must wait.
    /// <paramref name="limit"/> is how many requests the user may make in ten minutes (decided by their plan).
    /// </summary>
    public int TryAcquire(Guid userId, int limit)
    {
        limit = Math.Max(1, limit);
        var now = time.GetUtcNow();
        var queue = _hits.GetOrAdd(userId, _ => new Queue<DateTimeOffset>());

        lock (queue)
        {
            while (queue.Count > 0 && now - queue.Peek() >= Window) queue.Dequeue();
            if (queue.Count >= limit)
                return Math.Max(1, (int)Math.Ceiling((queue.Peek() + Window - now).TotalSeconds));
            queue.Enqueue(now);
            return 0;
        }
    }

    /// <summary>How many requests the user has made in the last ten minutes.</summary>
    public int RecentCount(Guid userId)
    {
        if (!_hits.TryGetValue(userId, out var queue)) return 0;
        var now = time.GetUtcNow();
        lock (queue)
        {
            while (queue.Count > 0 && now - queue.Peek() >= Window) queue.Dequeue();
            return queue.Count;
        }
    }
}
