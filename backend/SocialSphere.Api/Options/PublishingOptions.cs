namespace SocialSphere.Api.Options;

/// <summary>
/// Bound from the "Publishing" configuration section (Publishing__BackgroundEnabled and so on). Controls the
/// background publisher that sends scheduled posts when their time comes. Whether a post goes to a real account or
/// is only simulated is decided separately, by the account, plan and Meta:LivePublishingEnabled checks.
/// </summary>
public sealed class PublishingOptions
{
    public const string Section = "Publishing";

    /// <summary>Turn the background publisher off to keep scheduled posts scheduled (for example while testing).</summary>
    public bool BackgroundEnabled { get; set; } = true;

    /// <summary>How often the publisher looks for posts that are due.</summary>
    public int PollSeconds { get; set; } = 30;

    /// <summary>How many times a failing post is tried before it is taken off the schedule and returned to drafts.</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>Wait before the second try; it doubles after each further failure (120 seconds, then 240, and so on).</summary>
    public int RetryBaseSeconds { get; set; } = 120;

    /// <summary>
    /// A scheduled post whose time passed longer ago than this (the server was off, say) is left alone instead of being
    /// published late. It stays scheduled with a "time has passed" note, and its owner can publish or reschedule it.
    /// </summary>
    public int LateGraceMinutes { get; set; } = 720;

    public int EffectiveRetryBaseSeconds => Math.Clamp(RetryBaseSeconds, 1, 3600);
    public int EffectivePollSeconds => Math.Clamp(PollSeconds, 1, 600);
    public int EffectiveMaxAttempts => Math.Clamp(MaxAttempts, 1, 10);
    public int EffectiveLateGraceMinutes => Math.Clamp(LateGraceMinutes, 1, 60 * 24 * 7);
}
