namespace SocialSphere.Api.Options;

/// <summary>The seeded demo workspace (a neighborhood coffee shop). Everything here is sample data.</summary>
public sealed class DemoOptions
{
    public const string Section = "Demo";

    /// <summary>Allows the one-click "Use the demo account" sign-in and the "Reset demo data" action. Turn off for any shared deployment.</summary>
    public bool Enabled { get; set; } = true;

    public string Email { get; set; } = "demo@socialsphere.ai";
    public string Password { get; set; } = "Demo@12345";
    public string DisplayName { get; set; } = "Maya Rivera";
    public string BusinessName { get; set; } = "Maple & Bean Coffee";

    /// <summary>IANA time zone the demo shop schedules in. Every scheduled time is shown with this zone.</summary>
    public string TimeZone { get; set; } = "Asia/Kolkata";
}
