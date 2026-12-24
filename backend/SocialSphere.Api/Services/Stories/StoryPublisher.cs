using Microsoft.EntityFrameworkCore;
using SocialSphere.Api.Auth;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Models;
using SocialSphere.Api.Persistence;
using SocialSphere.Api.Services.Media;

namespace SocialSphere.Api.Services.Stories;

/// <summary>
/// Publishes a story: every slide in order, on each channel it is meant for. What happened to each slide is written down
/// straight away, so if something stops halfway the rest can be sent later and nothing goes up twice. It follows the same
/// rules as posts: only a verified, live account on a paid plan gets the real thing, and sample content only when the person
/// has confirmed it. Anything else is a labelled practice.
/// </summary>
public sealed class StoryPublisher(
    AppDbContext db,
    CurrentUser current,
    AccountStatusService accounts,
    AccountStore store,
    MetaGraphClient graph,
    MediaStore media,
    PublicImageLinks links,
    PublishLog log,
    PublishJobs jobs,
    PostPublishLock locks,
    TimeProvider time,
    ILogger<StoryPublisher> logger)
{
    /// <summary>Why these pictures and videos can't be sent, or null when they can.</summary>
    public string? Problem(IReadOnlyList<StoryFrame> frames, IEnumerable<string> channels)
    {
        var uid = current.Id;
        if (frames.Count == 0) return "The story has no slides to send.";
        for (var i = 0; i < frames.Count; i++)
        {
            var name = frames[i].Name;
            if (!MediaStore.IsValidName(name) || !media.Exists(uid, name)) return $"Slide {i + 1} isn't ready. Try again.";
            var item = SendItems.From(media, links, uid, name, null, null, needsLink: false);
            if (item.IsVideo)
            {
                if (item.Seconds is < 3) return $"The video on slide {i + 1} is too short. Stories need at least 3 seconds.";
                if (item.Seconds is > 60.5) return $"The video on slide {i + 1} is longer than 60 seconds, the most a story can have.";
                if (channels.Contains(nameof(SocialPlatform.Instagram)) && PostFit.Problem(SocialPlatform.Instagram, [item]) is { } unfit) return $"Slide {i + 1}: {unfit.Message}";
            }
            else if (item.ContentType != "image/jpeg" || item.Width != StoryFrames.Width || item.Height != StoryFrames.Height)
                return $"Slide {i + 1} isn't ready. Try again.";
        }
        return null;
    }

    /// <summary>Sends whatever hasn't been sent yet. The story is already marked "Publishing".</summary>
    /// <param name="scheduled">Its time has come, so nobody is watching: a connection that stopped working is a failure, not a practice.</param>
    public async Task SendAsync(Guid storyId, bool confirmDemoText, CancellationToken ct, bool scheduled = false)
    {
        using var gate = locks.TryEnter(storyId);
        if (gate is null) return;
        var uid = current.Id;
        var story = await db.Stories.FirstOrDefaultAsync(s => s.Id == storyId && s.UserId == uid && s.Status == PostStatus.Publishing, ct);
        if (story is null) return;

        var frames = StoryFrames.Read(story.FramesJson);
        var sends = StoryFrames.ReadSends(story.SendsJson);
        var channels = story.Channels.Select(c => Enum.TryParse<SocialPlatform>(c, out var p) ? p : (SocialPlatform?)null).OfType<SocialPlatform>().Distinct().ToList();
        var problem = Problem(frames, story.Channels);
        var demo = SampleText.OnlyPractice(story.IsSample, story.Source, confirmDemoText);

        var complete = problem is null && channels.Count > 0;
        var anyLive = false;
        if (problem is null)
            foreach (var channel in channels)
            {
                var (ok, live) = await SendToAsync(story, channel, frames, sends, demo, scheduled, ct);
                complete &= ok;
                anyLive |= live;
            }
        else await log.AddAsync(Line(story, channels.FirstOrDefault(), PublishMode.Simulated, false, false, $"The story couldn't be published. {problem}", [], demo), null, ct);

        story.SendsJson = StoryFrames.WriteSends(sends);
        story.ScheduledAtUtc = complete ? time.GetUtcNow().UtcDateTime : null;
        story.ScheduledTimeZone = complete ? story.ScheduledTimeZone ?? "UTC" : null;
        if (complete)
        {
            story.Status = anyLive ? PostStatus.Published : PostStatus.PublishedSimulated;
            story.PublishedAtUtc = time.GetUtcNow().UtcDateTime;
        }
        else story.Status = PostStatus.Draft;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Sends the slides that are still missing on one channel, in order. Stops at the first that fails: later slides out of order would make no sense.</summary>
    private async Task<(bool Complete, bool Live)> SendToAsync(Story story, SocialPlatform channel, List<StoryFrame> frames, List<StorySend> sends, bool demo, bool scheduled, CancellationToken ct)
    {
        var uid = current.Id;
        var (status, account) = await accounts.GetWithAccountAsync(channel, ct);
        var live = status.PublishMode == PublishMode.Live && !demo;
        var token = live ? store.UnprotectToken(account!) : null;

        if (!live && scheduled && !demo && await accounts.BrokenConnectionAsync(channel, ct) is { } broken)
        {
            await log.AddAsync(Line(story, channel, PublishMode.Live, false, false, $"The scheduled story wasn't sent to {channel}. {broken}", [], demo), null, ct);
            return (false, false);
        }

        if (!live)
        {
            for (var i = 0; i < frames.Count; i++)
                if (!Up(sends, channel, i)) Note(sends, new StorySend(channel, i, true, true, null, null));
            var why = demo && status.PublishMode == PublishMode.Live ? [SampleText.WhyNotSent(story.IsSample, story.Source, "story")] : status.Notices;
            await log.AddAsync(Line(story, channel, status.Configured ? PublishMode.Simulated : PublishMode.Demo, true, true, $"Practice story. Nothing was posted to {channel}.", why, demo), null, ct);
            return (true, false);
        }

        string? error = token is null ? $"Your {channel} connection needs to be set up again. Click Reconnect with {channel} on the Social accounts page." : null;
        if (error is null && channel == SocialPlatform.Instagram && !links.Configured && frames.Any(f => MediaStore.IsImageName(f.Name)))
        {
            logger.LogWarning("A story couldn't be sent to Instagram: Instagram downloads pictures from the internet and Meta__PublicBaseUrl isn't set.");
            error = "Live Instagram posting isn't available right now, so the story wasn't sent there. Please try again later.";
        }

        var unsure = false;
        for (var i = 0; i < frames.Count && error is null; i++)
        {
            if (Up(sends, channel, i)) continue;
            var number = i + 1;
            jobs.Report(story.Id, "publishing", null, $"Slide {number} of {frames.Count} on {channel}");
            var hooks = new SendHooks((stage, percent) => jobs.Report(story.Id, stage, percent, $"Slide {number} of {frames.Count} on {channel}"), _ => Task.CompletedTask);
            var item = SendItems.From(media, links, uid, frames[i].Name, null, null, needsLink: channel == SocialPlatform.Instagram);
            var sent = channel == SocialPlatform.Instagram
                ? await graph.SendInstagramStoryAsync(account!.AccountId, token!, item, hooks, ct)
                : await graph.SendFacebookStoryAsync(account!.AccountId, token!, item, hooks, ct);

            unsure = sent.Unsure;
            error = sent.Ok ? null
                : sent.Unsure ? $"We lost the connection while slide {number} was going up, so it may already be there. Look at your story on {channel}, then send the rest from here."
                : $"Slide {number} couldn't be sent. {sent.Error}";
            Note(sends, new StorySend(channel, i, sent.Ok, false, sent.Id, sent.Ok ? null : error, sent.Unsure));
            story.SendsJson = StoryFrames.WriteSends(sends);
            await db.SaveChangesAsync(ct);
        }

        var up = Enumerable.Range(0, frames.Count).Count(i => Up(sends, channel, i));
        var message = error is null
            ? $"Story published to {status.DisplayName} on {channel}. It stays up for 24 hours."
            : up == 0 && !unsure ? error : $"{up} of {frames.Count} slides are up on {channel}. {error}";
        if (error is not null) logger.LogWarning("A story stopped on {Channel} after {Up} of {Count} slides: {Error}", channel, up, frames.Count, error);
        await log.AddAsync(Line(story, channel, PublishMode.Live, error is null, false, message, [], demo: false) with { Unsure = unsure }, null, ct);
        return (error is null, up > 0);
    }

    /// <summary>A slide that is up, or that may be: neither is sent again without being asked.</summary>
    private static bool Up(List<StorySend> sends, SocialPlatform channel, int slide) => sends.Any(s => s.Channel == channel && s.Slide == slide && (s.Sent || s.Unsure));

    private static void Note(List<StorySend> sends, StorySend send)
    {
        sends.RemoveAll(s => s.Channel == send.Channel && s.Slide == send.Slide);
        sends.Add(send);
    }

    /// <summary>A story that was being sent when the app stopped: what went up is known, so the person can send the rest.</summary>
    public async Task RecoverAsync(Guid storyId, CancellationToken ct)
    {
        var uid = current.Id;
        var story = await db.Stories.FirstOrDefaultAsync(s => s.Id == storyId && s.UserId == uid && s.Status == PostStatus.Publishing, ct);
        if (story is null) return;
        var up = StoryFrames.ReadSends(story.SendsJson).Count(s => s.Sent);
        story.Status = PostStatus.Draft;
        story.ScheduledAtUtc = null;
        story.ScheduledTimeZone = null;
        await db.SaveChangesAsync(ct);
        await log.AddAsync(Line(story, Enum.TryParse<SocialPlatform>(story.Channels.FirstOrDefault(), out var p) ? p : story.Platform, PublishMode.Live, false, false,
            up == 0 ? "SocialSphere was restarted before the story was sent. You can publish it again." : $"SocialSphere was restarted while the story was going up. {up} slide(s) are up. Open the story to send the rest.", [], demo: false), null, ct);
    }

    /// <param name="demo">It is sample content nobody confirmed. Once somebody has, the log doesn't call it that any more.</param>
    private PublishResultDto Line(Story story, SocialPlatform channel, PublishMode mode, bool ok, bool simulated, string message, IReadOnlyList<string> reasons, bool demo) =>
        new(Guid.NewGuid(), channel, mode, ok, simulated, null, null, message, reasons, $"Story: {story.Title}", demo, time.GetUtcNow());
}
