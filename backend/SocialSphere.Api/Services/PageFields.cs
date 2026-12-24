using System.Net.Mail;
using System.Text.Json;
using System.Text.RegularExpressions;
using SocialSphere.Api.Models;

namespace SocialSphere.Api.Services;

/// <summary>
/// The details and settings of a Facebook Page that can be edited from here: what they are called, how a value is checked,
/// and how it is written the way Facebook wants it. A value travels through the app as plain text. Two kinds are small blocks
/// of JSON: an address, {"street","city","zip","country"}, and opening hours, {"always":false,"days":{"mon":[["08:00","18:00"]]}}.
/// </summary>
public static partial class PageFields
{
    public sealed record Field(string Key, string Label, string Help, string Kind, string Group, int? Max = null, IReadOnlyList<ChoiceDto>? Choices = null, string? Warn = null, bool Core = false);

    public static readonly IReadOnlyList<string> Days = ["mon", "tue", "wed", "thu", "fri", "sat", "sun"];

    /// <summary>Core details are the ones a visitor looks for first; they count towards "how complete is your Page".</summary>
    public static readonly IReadOnlyList<Field> Details =
    [
        new("about", "Short description", "The first line people read at the top of your Page.", "text", "about", 100, Core: true),
        new("description", "About your business", "What you offer, who it is for and what makes you different.", "longtext", "about", 5_000, Core: true),
        new("phone", "Phone", "With the country code, for example +91 79 4000 1111.", "phone", "contact", 40, Core: true),
        new("emails", "Email", "An address customers can write to.", "email", "contact", 120, Core: true),
        new("website", "Website", "Your own site, shop or booking page.", "url", "contact", 300, Core: true),
        new("location", "Address", "Shown with a map when Facebook recognises it.", "address", "contact", Core: true),
        new("hours", "Opening hours", "Shown as “Open now” or “Closed” on your Page.", "hours", "hours", Core: true),
        new("temporary_status", "Right now", "Tell people if you are closed for a while.", "choice", "hours", Choices:
            [new("OPERATING_AS_USUAL", "Open as usual"), new("DIFFERENTLY_OPEN", "Open, with changes"), new("TEMPORARILY_CLOSED", "Temporarily closed")]),
        new("price_range", "Price range", "A quick idea of what you cost.", "choice", "hours", Choices:
            [new("Unspecified", "Not shown"), new("$", "$ · Inexpensive"), new("$$", "$$ · Moderate"), new("$$$", "$$$ · Expensive"), new("$$$$", "$$$$ · Very expensive")]),
        new("company_overview", "Company overview", "A longer story about the company. Some Pages don’t show it.", "longtext", "more", 5_000),
        new("mission", "Mission", "Why the business exists. Some Pages don’t show it.", "longtext", "more", 2_000),
        new("general_info", "Other information", "Anything else worth knowing. Some Pages don’t show it.", "longtext", "more", 5_000),
        new("impressum", "Legal notice", "Needed in some countries, such as Germany and Austria.", "longtext", "more", 5_000),
    ];

    private static readonly IReadOnlyList<ChoiceDto> Ages =
    [
        new("Public", "Everyone"), new("People 17 and over", "17 and over"), new("People 18 and over", "18 and over"), new("People 19 and over", "19 and over"),
        new("People 21 and over", "21 and over"), new("People 24 and over", "24 and over"), new("Alcohol-Related", "Alcohol-related (by each country’s age limit)")
    ];

    public static readonly IReadOnlyList<Field> Settings =
    [
        new("USERS_CAN_MESSAGE", "People can message your Page", "Shows a Message button.", "toggle", "people"),
        new("USERS_CAN_POST", "Visitors can post on your Page", "Lets other people write posts on it.", "toggle", "people"),
        new("USERS_CAN_POST_PHOTOS", "Visitors can add photos and videos", "In the posts they write on your Page.", "toggle", "people"),
        new("REVIEW_POSTS_BY_OTHER", "Check visitors’ posts first", "Their posts stay hidden until you allow them.", "toggle", "people"),
        new("USERS_CAN_TAG_PHOTOS", "People can tag your photos", "Lets them tag people in the photos you post.", "toggle", "people"),
        new("PROFANITY_FILTER", "Swear word filter", "Hides comments with common swear words.", "choice", "safety", Choices: [new("Off", "Off"), new("Medium", "Medium"), new("Strong", "Strong")]),
        new("PAGE_MODERATION_BLACKLIST", "Blocked words", "Comments and posts with these words are hidden by themselves. Separate them with commas.", "words", "safety", 5_000),
        new("AGE_RESTRICTIONS", "Who can see your Page, by age", "Younger people won’t find it at all.", "choice", "visibility", Choices: Ages,
            Warn: "People under the age you choose won’t be able to see your Page or its posts. Change it?"),
        new("APPEARS_IN_RELATED_PAGES", "Suggest your Page to others", "Facebook can show it next to similar Pages.", "toggle", "visibility"),
        new("AUTO_PUBLISH_PAGE_INFO_UPDATES", "Post when your details change", "Facebook writes a post when you change your phone, address, hours or website.", "toggle", "visibility"),
        new("IS_PUBLISHED", "Your Page is public", "Turn this off to hide the whole Page from everyone but its managers.", "toggle", "visibility",
            Warn: "Turning this off hides your whole Page from the public until you turn it on again. Hide it?"),
    ];

    public static Field? Detail(string key) => Details.FirstOrDefault(f => f.Key == key);
    public static Field? Setting(string key) => Settings.FirstOrDefault(f => f.Key == key);

    // ================================================================== checking what was typed

    /// <summary>The value tidied up, or a sentence saying what is wrong with it.</summary>
    public static (string? Value, string? Error) Check(Field f, string? raw)
    {
        var text = (raw ?? "").Replace("\r\n", "\n").Trim();
        if (f.Max is { } max && text.Length > max) return (null, $"{f.Label} can be up to {max:N0} characters. This is {text.Length:N0}.");
        switch (f.Kind)
        {
            case "text":
                return (Regex.Replace(text, @"\s+", " "), null);
            case "longtext":
                return (text, null);
            case "phone":
                if (text.Length > 0 && (!PhonePattern().IsMatch(text) || text.Count(char.IsDigit) < 5)) return (null, "Write the phone number with digits, for example +91 79 4000 1111.");
                return (text, null);
            case "email":
                if (text.Length > 0 && !(MailAddress.TryCreate(text, out var mail) && mail.Address == text && mail.Host.Contains('.'))) return (null, "That doesn’t look like an email address.");
                return (text, null);
            case "url":
                if (text.Length == 0) return ("", null);
                if (!text.Contains("://")) text = "https://" + text;
                return Uri.TryCreate(text, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.Host.Contains('.') ? (text, null) : (null, "That doesn’t look like a web address.");
            case "toggle":
                return text is "true" or "false" ? (text, null) : (null, "Choose on or off.");
            case "choice":
                return f.Choices!.Any(c => c.Value == text) ? (text, null) : (null, "Choose one of the options.");
            case "words":
                return (string.Join(", ", text.Split(new[] { ',', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)), null);
            case "address":
                return CheckAddress(text);
            case "hours":
                return CheckHours(text);
            default:
                return (null, "This can’t be changed here.");
        }
    }

    public sealed record Address(string Street, string City, string Zip, string Country);

    private static (string?, string?) CheckAddress(string json)
    {
        Address? a;
        try { a = JsonSerializer.Deserialize<Address>(json, Web); } catch (JsonException) { a = null; }
        if (a is null) return (null, "Write the address again.");
        a = new Address((a.Street ?? "").Trim(), (a.City ?? "").Trim(), (a.Zip ?? "").Trim(), (a.Country ?? "").Trim());
        if (new[] { a.Street, a.City, a.Zip, a.Country }.Any(p => p.Length > 150)) return (null, "One part of the address is too long.");
        if (a.City.Length == 0 || a.Country.Length == 0) return (null, "An address needs at least a city and a country.");
        return (JsonSerializer.Serialize(a, Web), null);
    }

    public sealed record Hours(bool Always, Dictionary<string, List<string[]>> Days);

    private static (string?, string?) CheckHours(string json)
    {
        Hours? h;
        try { h = JsonSerializer.Deserialize<Hours>(json, Web); } catch (JsonException) { h = null; }
        if (h is null) return (null, "Set the opening hours again.");
        if (h.Always) return (JsonSerializer.Serialize(new Hours(true, []), Web), null);

        var clean = new Dictionary<string, List<string[]>>();
        foreach (var day in Days)
        {
            if (h.Days is null || !h.Days.TryGetValue(day, out var spans) || spans is null || spans.Count == 0) continue;
            if (spans.Count > 2) return (null, $"{Name(day)} can have up to two opening times.");
            var kept = new List<string[]>();
            foreach (var s in spans)
            {
                if (s is not { Length: 2 } || !TimePattern().IsMatch(s[0] ?? "") || !TimePattern().IsMatch(s[1] ?? "")) return (null, $"Set both the opening and the closing time for {Name(day)}.");
                if (s[0] == s[1]) return (null, $"{Name(day)} opens and closes at the same time. Change one of them.");
                kept.Add([s[0], s[1]]);
            }
            // A second period has to come after the first (09:00–13:00, then 15:00–19:00).
            if (kept.Count == 2 && string.CompareOrdinal(kept[1][0], kept[0][1]) <= 0) return (null, $"The second opening time on {Name(day)} must start after the first one ends.");
            clean[day] = kept;
        }
        return (JsonSerializer.Serialize(new Hours(false, clean), Web), null);
    }

    public static string Name(string day) => day switch
    {
        "mon" => "Monday", "tue" => "Tuesday", "wed" => "Wednesday", "thu" => "Thursday", "fri" => "Friday", "sat" => "Saturday", _ => "Sunday"
    };

    // ================================================================== to and from Facebook's own shapes

    /// <summary>The value of a detail in a Page read from Facebook, in our own form.</summary>
    public static string Read(Field f, JsonElement page)
    {
        JsonElement v;
        switch (f.Key)
        {
            case "emails":
                return page.TryGetProperty("emails", out v) && v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0 ? v[0].GetString() ?? "" : "";
            case "location":
                if (!page.TryGetProperty("location", out v) || v.ValueKind != JsonValueKind.Object) return "";
                string Part(string n) => v.TryGetProperty(n, out var x) ? MetaGraphClient.AsText(x) ?? "" : "";
                var a = new Address(Part("street"), Part("city"), Part("zip"), Part("country"));
                return a is { Street: "", City: "", Zip: "", Country: "" } ? "" : JsonSerializer.Serialize(a, Web);
            case "hours":
                if (page.TryGetProperty("is_always_open", out v) && v.ValueKind == JsonValueKind.True) return JsonSerializer.Serialize(new Hours(true, []), Web);
                var days = new Dictionary<string, List<string[]>>();
                if (page.TryGetProperty("hours", out v) && v.ValueKind == JsonValueKind.Object)
                    foreach (var day in Days)
                        for (var i = 1; i <= 2; i++)
                            if (v.TryGetProperty($"{day}_{i}_open", out var open) && v.TryGetProperty($"{day}_{i}_close", out var close) && open.GetString() is { } o && close.GetString() is { } c)
                                (days.TryGetValue(day, out var list) ? list : days[day] = []).Add([o, c]);
                return days.Count == 0 ? "" : JsonSerializer.Serialize(new Hours(false, days), Web);
            case "temporary_status":
                var status = page.TryGetProperty(f.Key, out v) ? (v.GetString() ?? "").ToUpperInvariant() : "";
                return f.Choices!.Any(c => c.Value == status) ? status : "OPERATING_AS_USUAL";
            case "price_range":
                var price = page.TryGetProperty(f.Key, out v) ? v.GetString() ?? "" : "";
                // Facebook writes "$$ (10-30)" for some Pages.
                price = price.Split(' ')[0];
                return f.Choices!.Any(c => c.Value == price) ? price : "Unspecified";
            default:
                return page.TryGetProperty(f.Key, out v) ? MetaGraphClient.AsText(v) ?? "" : "";
        }
    }

    /// <summary>What to send to Facebook to give a detail this (checked) value.</summary>
    public static Dictionary<string, string> Write(Field f, string value)
    {
        switch (f.Key)
        {
            case "emails":
                return new() { ["emails"] = JsonSerializer.Serialize(value.Length == 0 ? Array.Empty<string>() : [value]) };
            case "location":
                return new() { ["location"] = value.Length == 0 ? "{}" : value };
            case "hours":
                var h = value.Length == 0 ? new Hours(false, []) : JsonSerializer.Deserialize<Hours>(value, Web)!;
                if (h.Always) return new() { ["is_always_open"] = "true" };
                var flat = new Dictionary<string, string>();
                foreach (var (day, spans) in h.Days)
                    for (var i = 0; i < spans.Count; i++) { flat[$"{day}_{i + 1}_open"] = spans[i][0]; flat[$"{day}_{i + 1}_close"] = spans[i][1]; }
                return new() { ["is_always_open"] = "false", ["hours"] = JsonSerializer.Serialize(flat) };
            default:
                return new() { [f.Key] = value };
        }
    }

    public static string ReadSetting(Field f, JsonElement v) => f.Kind switch
    {
        "toggle" => v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.String && v.GetString() is "true" or "1") ? "true" : "false",
        "choice" => f.Choices!.FirstOrDefault(c => string.Equals(c.Value, MetaGraphClient.AsText(v), StringComparison.OrdinalIgnoreCase))?.Value ?? f.Choices![0].Value,
        _ => MetaGraphClient.AsText(v) ?? ""
    };

    public static object WriteSetting(Field f, string value) => f.Kind == "toggle" ? value == "true" : value;

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [GeneratedRegex(@"^[+\d][\d\s().\-/]*$")]
    private static partial Regex PhonePattern();

    [GeneratedRegex(@"^([01]\d|2[0-3]):[0-5]\d$")]
    private static partial Regex TimePattern();
}
