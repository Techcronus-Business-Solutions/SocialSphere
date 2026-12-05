using System.Globalization;
using System.Text.RegularExpressions;
using SocialSphere.Api.Infrastructure;

namespace SocialSphere.Api.Services.Scheduling;

/// <summary>The outcome of turning "this wall-clock time in this zone" into an exact moment.</summary>
public sealed record ScheduleResolution(DateTime? UtcAt, string? ZoneId, string? ErrorField, string? Error)
{
    public bool Ok => UtcAt is not null;
}

/// <summary>
/// Turns what the user picked (a date and time on the clock plus a time zone) into a UTC instant, and refuses
/// anything unclear instead of guessing: unknown zones, times that don't exist or happen twice when clocks change,
/// times in the past, and times too far ahead. Nothing is silently moved to another time.
/// </summary>
public static class ScheduleCalculator
{
    public static readonly TimeSpan MinLead = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan MaxLead = TimeSpan.FromDays(365);

    private static readonly string[] Formats = ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss"];
    private static readonly Regex ZoneText = new(@"^[A-Za-z0-9_+\-/]{1,64}$", RegexOptions.Compiled);

    public static ScheduleResolution Resolve(string? localText, string? zoneText, DateTimeOffset now)
    {
        var zoneName = zoneText?.Trim();
        if (string.IsNullOrEmpty(zoneName) || !ZoneText.IsMatch(zoneName) || TimeZones.Find(zoneName) is not { } zone)
            return Fail("timeZone", "Choose a valid time zone, for example Asia/Kolkata or America/New_York.");

        if (!DateTime.TryParseExact(localText?.Trim(), Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            return Fail("scheduledLocal", "Enter the date and time as year-month-day and hour:minute, without a time zone (for example 2026-12-10T09:30).");
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);

        var iana = TimeZones.IanaId(zone);
        var pretty = local.ToString("h:mm tt 'on' MMM d, yyyy", CultureInfo.InvariantCulture);

        if (zone.IsInvalidTime(local))
            return Fail("scheduledLocal", $"{pretty} doesn't exist in {iana}: the clocks skip forward at that time. Pick a different time.");
        if (zone.IsAmbiguousTime(local))
            return Fail("scheduledLocal", $"{pretty} happens twice in {iana}: the clocks go back at that time. Pick a time before or after it.");

        var utc = TimeZoneInfo.ConvertTimeToUtc(local, zone);
        var nowUtc = now.UtcDateTime;
        if (utc < nowUtc + MinLead)
        {
            var nowLocal = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone).ToString("h:mm tt 'on' MMM d", CultureInfo.InvariantCulture);
            return Fail("scheduledLocal", $"Pick a time in the future. It is {nowLocal} in {iana} right now.");
        }
        if (utc > nowUtc + MaxLead)
            return Fail("scheduledLocal", "Posts can be scheduled up to one year ahead.");

        return new ScheduleResolution(DateTime.SpecifyKind(utc, DateTimeKind.Utc), iana, null, null);
    }

    private static ScheduleResolution Fail(string field, string message) => new(null, null, field, message);
}
