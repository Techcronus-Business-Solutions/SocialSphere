namespace SocialSphere.Api.Infrastructure;

/// <summary>Resolves IANA time zone ids ("Asia/Kolkata") and converts local wall-clock times to exact UTC instants.</summary>
public static class TimeZones
{
    public static TimeZoneInfo? Find(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        try { return TimeZoneInfo.FindSystemTimeZoneById(id.Trim()); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { return null; }
    }

    /// <summary>
    /// The IANA name ("Asia/Kolkata") of a zone. On Windows .NET reports its own names ("India Standard Time"),
    /// which browsers don't understand, so those are converted. Stored and returned times always use the IANA name.
    /// </summary>
    public static string IanaId(TimeZoneInfo zone)
    {
        if (zone.HasIanaId) return zone.Id;
        return TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : zone.Id;
    }

    /// <summary>The zone for a user's saved id. Falls back to UTC (never silently to the server's local zone).</summary>
    public static TimeZoneInfo FindOrUtc(string? id) => Find(id) ?? TimeZoneInfo.Utc;

    public static DateOnly LocalDate(DateTime utcNow, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), zone));

    /// <summary>Wall-clock time in <paramref name="zone"/> to a UTC DateTime (Kind = Utc, as Npgsql requires).</summary>
    public static DateTime ToUtc(DateOnly date, TimeOnly time, TimeZoneInfo zone)
    {
        var local = DateTime.SpecifyKind(date.ToDateTime(time), DateTimeKind.Unspecified);
        // A time that doesn't exist (spring-forward gap) moves forward an hour instead of throwing.
        if (zone.IsInvalidTime(local)) local = local.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }
}
