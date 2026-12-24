namespace SocialSphere.Api.Options;

/// <summary>The seeded demo workspace (a neighborhood coffee shop). Everything here is sample data.</summary>
public sealed class DemoOptions
{
    public const string Section = "Demo";

    /// <summary>
    /// Creates the demo workspace in an empty database and allows signing in to it and "Reset demo data". Its password is public,
    /// so a published server has it turned off (appsettings.Production.json).
    /// </summary>
    public bool Enabled { get; set; } = true;

    public string Email { get; set; } = "demo@socialsphere.ai";
    public string Password { get; set; } = "Demo@12345";
    public string DisplayName { get; set; } = "Maya Rivera";
    public string BusinessName { get; set; } = "Maple & Bean Coffee";

    /// <summary>IANA time zone the demo shop schedules in. Every scheduled time is shown with this zone.</summary>
    public string TimeZone { get; set; } = "Asia/Kolkata";
}
