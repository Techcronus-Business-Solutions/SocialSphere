namespace SocialSphere.Api.Infrastructure;

public static class DateTimes
{
    /// <summary>Database timestamps are UTC; this marks them as such so JSON carries an explicit "Z".</summary>
    public static DateTimeOffset AsUtc(this DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    public static DateTimeOffset? AsUtc(this DateTime? value) => value is { } v ? v.AsUtc() : null;
}
