namespace SocialSphere.Api.Options;

/// <summary>Bound from the "Registration" configuration section. Controls the public "Create your account" page.</summary>
public sealed class RegistrationOptions
{
    public const string Section = "Registration";

    /// <summary>Turn off to stop new sign-ups (the register page then says so). Existing accounts are unaffected.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How many sign-up attempts one IP address may make in an hour. Slows down scripts that try many emails or create junk accounts.</summary>
    public int MaxPerHourPerIp { get; set; } = 10;
}
