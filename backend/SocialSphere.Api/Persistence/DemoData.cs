using Microsoft.AspNetCore.Identity;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Infrastructure;
using SocialSphere.Api.Models;
using SocialSphere.Api.Options;
using SocialSphere.Api.Services.Stories;

namespace SocialSphere.Api.Persistence;

/// <summary>
/// Builds the demo workspace: a neighborhood coffee shop with campaigns, drafts, scheduled posts,
/// "published" (simulated) posts and 60 days of sample analytics. Dates are relative to "now" in the
/// shop's time zone, so the calendar always has upcoming posts. Output is deterministic apart from ids,
/// and every row is flagged IsSample so the UI can label it.
/// </summary>
public static class DemoData
{
    /// <summary>Fixed id so a sign-in survives a re-seed (the token's user still exists afterwards).</summary>
    public static readonly Guid DemoUserId = Guid.Parse("5eed0000-0000-4000-8000-000000000001");

    public sealed record SampleContent(
        List<Campaign> Campaigns, List<Post> Posts, List<AnalyticsRecord> Analytics, List<PublishRecord> PublishRecords, List<Story> Stories);

    public static User BuildUser(DemoOptions o, IPasswordHasher<User> hasher, TimeZoneInfo zone)
    {
        var user = new User
        {
            Id = DemoUserId,
            DisplayName = o.DisplayName,
            Email = o.Email.Trim(),
            NormalizedEmail = o.Email.Trim().ToUpperInvariant(),
            BusinessName = o.BusinessName,
            TimeZone = TimeZones.IanaId(zone),
            IsDemo = true,
            // The shared demo account shows everything the product can do.
            Plan = PlanTier.Organization,
            PlanChangedAtUtc = DateTime.UtcNow
        };
        user.PasswordHash = hasher.HashPassword(user, o.Password);
        return user;
    }

    public static SampleContent BuildContent(Guid userId, TimeZoneInfo zone, DateTime utcNow)
    {
        var today = TimeZones.LocalDate(utcNow, zone);

        // ---------- Campaigns ----------
        Campaign Camp(string name, string topic, string audience, SocialPlatform platform, string tone, string objective) => new()
        {
            Id = Guid.NewGuid(), UserId = userId, Name = name, Topic = topic, Audience = audience,
            Platform = platform, Tone = tone, Objective = objective, IsSample = true
        };

        var autumn = Camp("Autumn Spice Menu Launch",
            "Launching our pumpkin spice latte and maple oat cortado for autumn",
            "Neighborhood regulars and local office workers", SocialPlatform.Instagram, "playful",
            "Sell 150 seasonal drinks in the first two weeks");
        var loyalty = Camp("Loyalty Card Relaunch",
            "Our new digital loyalty card: every 8th drink is free",
            "Regular customers and students", SocialPlatform.Facebook, "friendly",
            "Get 200 loyalty card sign-ups by the end of the month");
        var workshop = Camp("Saturday Latte Art Workshops",
            "Monthly hands-on latte art class, 12 seats per session",
            "Home baristas and coffee lovers", SocialPlatform.Instagram, "friendly",
            "Fill all 12 seats for every session");
        var campaigns = new List<Campaign> { autumn, loyalty, workshop };

        // ---------- Posts ----------
        var posts = new List<Post>();
        var publishRecords = new List<PublishRecord>();

        Post Make(PostStatus status, int dayOffset, int hour, int minute, SocialPlatform platform, Campaign? campaign,
            string hook, string caption, string cta, string[] tags, string? alt = null)
        {
            var scheduled = status == PostStatus.Draft ? (DateTime?)null
                : TimeZones.ToUtc(today.AddDays(dayOffset), new TimeOnly(hour, minute), zone);
            return new Post
            {
                Id = Guid.NewGuid(), UserId = userId, CampaignId = campaign?.Id, Platform = platform,
                Hook = hook, Caption = caption, CallToAction = cta, Hashtags = [.. tags], ImageAltText = alt,
                Status = status,
                ScheduledAtUtc = scheduled,
                ScheduledTimeZone = scheduled is null ? null : TimeZones.IanaId(zone),
                PublishedAtUtc = status == PostStatus.PublishedSimulated ? scheduled : null,
                Source = ContentSource.Seed, IsSample = true
            };
        }

        // Published in the past (simulated): these carry the sample performance numbers.
        var published = new List<(Post Post, double Strength)>
        {
            (Make(PostStatus.PublishedSimulated, -27, 8, 0, SocialPlatform.Instagram, workshop,
                "Ever wanted to pour a perfect rosetta?",
                "Our latte art workshop is back! One Saturday a month, twelve seats, all the milk you can steam. Bring a friend and leave with a heart (or at least a blob) you're proud of.",
                "Reserve your seat at the counter or send us a DM.",
                ["#latteart", "#coffeeworkshop", "#localcoffee", "#maplebean", "#baristalife"],
                "A barista pouring a rosetta into a white cup"), 1.15),
            (Make(PostStatus.PublishedSimulated, -22, 12, 30, SocialPlatform.Facebook, loyalty,
                "Your 8th drink is on us.",
                "Our new digital loyalty card is live! Scan the QR code at the counter, earn a stamp with every drink and enjoy your 8th one free. No app to download, no paper card to lose.",
                "Scan the QR code next time you visit.",
                ["#maplebean"]), 1.0),
            (Make(PostStatus.PublishedSimulated, -17, 8, 15, SocialPlatform.Instagram, null,
                "Meet the people behind your morning cup.",
                "Every bag we brew comes from a small roaster two towns over. Their coffee arrives still warm from the drum, and we think you can taste the difference.",
                "Tell us your favourite roast in the comments.",
                ["#smallbatch", "#roastery", "#supportlocal", "#maplebean", "#coffeelovers"],
                "Burlap sacks of coffee beans next to the espresso machine"), 0.8),
            (Make(PostStatus.PublishedSimulated, -12, 8, 0, SocialPlatform.Instagram, autumn,
                "Something is brewing for autumn...",
                "Sneak peek: cinnamon, roasted pumpkin and a drizzle of real maple. Our autumn menu lands next week and the whole shop already smells like a hug.",
                "Follow along so you don't miss launch day.",
                ["#autumnmenu", "#pumpkinspice", "#cozyseason", "#maplebean", "#localcafe"],
                "Two steaming mugs with cinnamon sticks on a wooden table"), 1.35),
            (Make(PostStatus.PublishedSimulated, -7, 9, 0, SocialPlatform.Facebook, autumn,
                "It's here: the pumpkin spice latte.",
                "Our autumn menu is officially live. Try the pumpkin spice latte, the maple oat cortado or a cinnamon cold foam cold brew. Available all season while pumpkins last.",
                "Come in before 11am this week and get 15% off any seasonal drink.",
                ["#autumnmenu", "#maplebean"]), 1.25),
            (Make(PostStatus.PublishedSimulated, -3, 8, 30, SocialPlatform.Instagram, autumn,
                "The cortado everyone keeps asking about.",
                "Meet the maple oat cortado: a double shot, steamed oat milk and a little maple syrup. It's smooth, a bit sweet and small enough to enjoy before your first meeting.",
                "Tag someone who needs one today.",
                ["#cortado", "#oatmilk", "#maplesyrup", "#autumnmenu", "#maplebean", "#coffeetime"],
                "A cortado in a glass with latte art on a marble counter"), 1.9),
        };
        posts.AddRange(published.Select(p => p.Post));

        // Drafts.
        posts.Add(Make(PostStatus.Draft, 0, 0, 0, SocialPlatform.Instagram, autumn,
            "First sip reactions are in.",
            "We handed the pumpkin spice latte to ten regulars without telling them what it was. Their faces said it all. Swipe to see the reactions.",
            "Which seasonal drink are you trying first?",
            ["#pumpkinspicelatte", "#autumnmenu", "#maplebean", "#cafelife"]));
        posts.Add(Make(PostStatus.Draft, 0, 0, 0, SocialPlatform.Facebook, loyalty,
            "You're two drinks away.",
            "Quick reminder: if your loyalty card is at 6 stamps, two more visits unlock a free drink. Ask us to check your balance at the counter.",
            "Show us the QR code and we'll tell you how close you are.",
            ["#maplebean"]));
        posts.Add(Make(PostStatus.Draft, 0, 0, 0, SocialPlatform.Instagram, workshop,
            "Four seats left!",
            "Saturday's latte art workshop is almost full. We'll cover steaming, pouring a heart and a tulip, and you'll take home a recipe card.",
            "DM us to grab one of the last seats.",
            ["#latteart", "#coffeeworkshop", "#maplebean", "#saturdayplans"]));
        posts.Add(Make(PostStatus.Draft, 0, 0, 0, SocialPlatform.Instagram, null,
            "We switched our oat milk.",
            "After a month of taste tests we've changed oat milk brands. It steams better, tastes creamier and it's made nearer to us. Tell us what you think.",
            "Try it in a flat white and let us know.",
            ["#oatmilk", "#coffeelovers", "#localcoffee", "#maplebean"]));

        // Scheduled for the coming days.
        posts.Add(Make(PostStatus.Scheduled, 1, 8, 0, SocialPlatform.Instagram, autumn,
            "Rise and spice.",
            "Tomorrow's forecast: 100% chance of cinnamon. Pop in on your way to work and start the day with a pumpkin spice latte.",
            "Open from 7am, no queue before 8.",
            ["#risingandshining", "#pumpkinspice", "#autumnmenu", "#maplebean", "#morningcoffee"],
            "A pumpkin spice latte next to the shop's front window"));
        posts.Add(Make(PostStatus.Scheduled, 2, 12, 30, SocialPlatform.Facebook, loyalty,
            "Lunchtime treat?",
            "Did you know your loyalty stamp counts on food too? Pair a sandwich with any drink at lunch and collect two stamps at once this week.",
            "Scan your loyalty QR code when you order.",
            ["#maplebean"]));
        posts.Add(Make(PostStatus.Scheduled, 4, 9, 0, SocialPlatform.Instagram, workshop,
            "Learn to pour a heart.",
            "Join our next latte art workshop this Saturday. Small group, hands-on, and every attendee gets a free drink to practise with.",
            "Book through the link in our bio.",
            ["#latteart", "#coffeeworkshop", "#learnsomethingnew", "#maplebean"],
            "Hands steaming milk with a pitcher at the espresso machine"));
        posts.Add(Make(PostStatus.Scheduled, 6, 17, 30, SocialPlatform.Facebook, autumn,
            "Weekend plans sorted.",
            "Our autumn menu is still going strong. Bring someone you like to the shop this weekend and share a slice of maple pecan loaf with your latte.",
            "Tag the person you're bringing.",
            ["#autumnmenu", "#maplebean"]));
        posts.Add(Make(PostStatus.Scheduled, 9, 10, 0, SocialPlatform.Instagram, loyalty,
            "Free coffee, for real.",
            "Thanks to everyone who has joined our loyalty program! The first free drinks are being redeemed this week. Here's to the regulars who make this place feel like home.",
            "Not signed up yet? Ask at the counter.",
            ["#loyalty", "#thankyou", "#supportlocal", "#maplebean"],
            "A barista handing a cup across the counter"));

        // One simulated publish-log entry for every post that is already "published".
        foreach (var (post, _) in published)
        {
            publishRecords.Add(new PublishRecord
            {
                Id = Guid.NewGuid(), UserId = userId, PostId = post.Id, Platform = post.Platform,
                Mode = PublishMode.Demo, Success = true, Simulated = true,
                ExternalPostId = $"sim_{post.Platform.ToString().ToLowerInvariant()}_{post.Id:N}"[..28],
                Message = $"Simulated publish on {post.Platform} (sample data). Nothing was posted.",
                Reasons = ["Sample data created by the demo seed."],
                TextPreview = post.Caption.Length > 140 ? post.Caption[..140] + "…" : post.Caption,
                IsDemoContent = true,
                CreatedAtUtc = post.PublishedAtUtc!.Value
            });
        }

        return new SampleContent(campaigns, posts, BuildAnalytics(userId, zone, today, published), publishRecords, [BuildSampleStory(userId)]);
    }

    /// <summary>
    /// One finished example story (written by the built-in writer, with a poll and a link, three slides so it fits every plan) so the Story maker is not empty
    /// the first time it is opened. Labeled "Sample story" and flagged IsSample like every other sample row.
    /// </summary>
    public static Story BuildSampleStory(Guid userId)
    {
        var brief = new StoryBrief(
            Platform: SocialPlatform.Instagram, BusinessName: "Maple & Bean Coffee",
            Topic: "Our pumpkin spice latte is back for autumn", Audience: "neighborhood regulars", Tone: "playful",
            Objective: null, CallToAction: "Come try one this week", Link: "https://example.com/autumn-menu",
            IncludeEmojis: true, Slides: 3, Stickers: true, Round: 0);   // three slides fit every plan
        var copy = StoryDemoWriter.Write(brief);
        var themes = StoryThemes.ForTone(brief.Tone);
        var slides = copy.Slides.Select((c, i) =>
            StoryLayout.BuildSlide(c.Sticker is { Kind: "link" } ? c with { Sticker = c.Sticker with { Url = brief.Link } } : c, themes[i % themes.Count])).ToList();

        return new Story
        {
            Id = Guid.NewGuid(), UserId = userId,
            Title = "Sample story: pumpkin spice is back",
            Platform = brief.Platform, Topic = brief.Topic, Audience = brief.Audience, Tone = brief.Tone,
            Source = ContentSource.Seed, IsSample = true, SlidesJson = StoryJson.Write(slides),
        };
    }


    // ---------- Sample analytics ----------

    private static List<AnalyticsRecord> BuildAnalytics(
        Guid userId, TimeZoneInfo zone, DateOnly today, List<(Post Post, double Strength)> published)
    {
        var rng = new Random(20260101);
        var lastDay = today.AddDays(-1);        // platforms report with a delay: data runs up to yesterday
        const int days = 60;
        var firstDay = lastDay.AddDays(-(days - 1));
        var rows = new Dictionary<(DateOnly, SocialPlatform), AnalyticsRecord>();

        AnalyticsRecord Row(DateOnly date, SocialPlatform platform, Guid? postId)
        {
            var r = new AnalyticsRecord { Id = Guid.NewGuid(), UserId = userId, PostId = postId, Platform = platform, Date = date, IsSample = true };
            return r;
        }

        // Daily account-level baseline: slow growth, busier weekends, a little noise.
        for (var i = 0; i < days; i++)
        {
            var date = firstDay.AddDays(i);
            var weekend = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            foreach (var platform in new[] { SocialPlatform.Instagram, SocialPlatform.Facebook })
            {
                var ig = platform == SocialPlatform.Instagram;
                var baseReach = (ig ? 640 + i * 4.5 : 300 + i * 1.6) * (weekend ? 1.22 : 1.0);
                var reach = (int)Math.Round(baseReach * (0.92 + rng.NextDouble() * 0.16));
                var row = Row(date, platform, null);
                Fill(row, reach, rate: (ig ? 0.052 : 0.028) * (weekend ? 1.1 : 1.0) * (0.9 + rng.NextDouble() * 0.2), ig, rng);
                rows[(date, platform)] = row;
            }
        }

        // Posts from before the sample posts below existed: account-level bursts early in the window, so the
        // older weeks are not artificially quiet and period-over-period changes look like a real account.
        double[] decay0 = [1.0, 0.55, 0.30, 0.16, 0.08];
        foreach (var (offset, platform, peak) in new[]
                 { (3, SocialPlatform.Instagram, 1700.0), (8, SocialPlatform.Facebook, 640.0), (12, SocialPlatform.Instagram, 2000.0),
                   (17, SocialPlatform.Instagram, 1500.0), (21, SocialPlatform.Facebook, 700.0), (25, SocialPlatform.Instagram, 1900.0), (29, SocialPlatform.Instagram, 1400.0) })
        {
            var ig = platform == SocialPlatform.Instagram;
            for (var d = 0; d < decay0.Length; d++)
            {
                var date = firstDay.AddDays(offset + d);
                if (date > lastDay || !rows.TryGetValue((date, platform), out var dayRow)) continue;
                var burst = new AnalyticsRecord();
                Fill(burst, (int)Math.Round(peak * decay0[d] * (0.9 + rng.NextDouble() * 0.2)), (ig ? 0.07 : 0.038) * (0.9 + rng.NextDouble() * 0.2), ig, rng);
                dayRow.Reach += burst.Reach; dayRow.Impressions += burst.Impressions;
                dayRow.Likes += burst.Likes; dayRow.Comments += burst.Comments;
                dayRow.Shares += burst.Shares; dayRow.Saves += burst.Saves;
                dayRow.Clicks += burst.Clicks; dayRow.FollowersGained += burst.FollowersGained;
                dayRow.Engagements = dayRow.Likes + dayRow.Comments + dayRow.Shares + dayRow.Saves;
            }
        }

        // Each published post adds a burst that fades over about five days; it also gets its own per-post rows.
        var perPost = new List<AnalyticsRecord>();
        double[] decay = [1.0, 0.55, 0.30, 0.16, 0.08];
        foreach (var (post, strength) in published)
        {
            var ig = post.Platform == SocialPlatform.Instagram;
            var publishDate = TimeZones.LocalDate(post.PublishedAtUtc!.Value, zone);
            var peak = (ig ? 2300 : 880) * strength;
            for (var d = 0; d < decay.Length; d++)
            {
                var date = publishDate.AddDays(d);
                if (date > lastDay || !rows.TryGetValue((date, post.Platform), out var dayRow)) continue;

                var reach = (int)Math.Round(peak * decay[d] * (0.9 + rng.NextDouble() * 0.2));
                var postRow = Row(date, post.Platform, post.Id);
                Fill(postRow, reach, rate: (ig ? 0.074 : 0.041) * (0.9 + rng.NextDouble() * 0.2), ig, rng);
                perPost.Add(postRow);

                // The account total for that day includes the post's contribution.
                dayRow.Reach += postRow.Reach; dayRow.Impressions += postRow.Impressions;
                dayRow.Likes += postRow.Likes; dayRow.Comments += postRow.Comments;
                dayRow.Shares += postRow.Shares; dayRow.Saves += postRow.Saves;
                dayRow.Clicks += postRow.Clicks; dayRow.FollowersGained += postRow.FollowersGained;
                dayRow.Engagements = dayRow.Likes + dayRow.Comments + dayRow.Shares + dayRow.Saves;
            }
        }

        return [.. rows.Values.OrderBy(r => r.Date).ThenBy(r => r.Platform), .. perPost];
    }

    /// <summary>Derives a consistent set of metrics from reach: engagements are always likes + comments + shares + saves.</summary>
    private static void Fill(AnalyticsRecord r, int reach, double rate, bool instagram, Random rng)
    {
        r.Reach = reach;
        r.Impressions = (int)Math.Round(reach * (1.22 + rng.NextDouble() * 0.25));
        var engagements = (int)Math.Round(reach * rate);
        r.Likes = (int)Math.Round(engagements * 0.66);
        r.Comments = (int)Math.Round(engagements * 0.08);
        r.Shares = (int)Math.Round(engagements * (instagram ? 0.08 : 0.14));
        r.Saves = instagram ? Math.Max(0, engagements - r.Likes - r.Comments - r.Shares) : 0;
        r.Engagements = r.Likes + r.Comments + r.Shares + r.Saves;
        r.Clicks = (int)Math.Round(reach * (instagram ? 0.010 : 0.017) * (0.8 + rng.NextDouble() * 0.4));
        r.FollowersGained = (int)Math.Round(reach / (instagram ? 240.0 : 520.0) * (0.4 + rng.NextDouble() * 1.2));
    }
}
