using System.ComponentModel.DataAnnotations;

namespace SocialSphere.Api.Models;

/// <summary>One choice of a setting with a fixed list of answers.</summary>
public sealed record ChoiceDto(string Value, string Label);

/// <summary>
/// One detail or setting of a Facebook Page that can be edited here. <paramref name="Value"/> is always text: an address and
/// opening hours are small blocks of JSON (see <c>PageFields</c>), a switch is "true" or "false".
/// </summary>
/// <param name="Kind">text | longtext | phone | email | url | address | hours | toggle | choice | words</param>
/// <param name="Group">about | contact | hours | more, or for settings: people | safety | visibility</param>
/// <param name="Warn">A question to ask before the change is made, for the few that can have a big effect.</param>
public sealed record PageFieldDto(string Key, string Label, string Help, string Kind, string Group, string Value, int? Max, IReadOnlyList<ChoiceDto>? Choices, string? Warn);

public sealed record ProfileChangeDto(Guid Id, string Field, string Label, string? OldValue, string? NewValue, bool IsUndo, bool CanUndo, DateTimeOffset At);

/// <summary>The connected Facebook Page: what it says now, what can be changed, and what was changed from here before.</summary>
/// <param name="CanEdit">Changes can really be made. When false, <paramref name="Why"/> says why not and <paramref name="TurnOn"/> names the feature that would help.</param>
public sealed record FacebookProfileDto(
    bool Connected,
    bool CanEdit,
    string? Why,
    string? TurnOn,
    string? Name,
    string? Username,
    string? Link,
    string? Category,
    int Followers,
    bool Verified,
    bool HasPicture,
    bool HasCover,
    bool CanChangeCover,
    IReadOnlyList<PageFieldDto> Fields,
    IReadOnlyList<PageFieldDto> Settings,
    IReadOnlyList<string> Missing,
    int Complete,
    IReadOnlyList<ProfileChangeDto> History);

public sealed class SaveProfileRequest
{
    /// <summary>The details to change, by key. Anything left out stays as it is.</summary>
    [Required, MaxLength(40)]
    public Dictionary<string, string?> Changes { get; set; } = [];
}

/// <summary>What happened to each change. The rest are saved even when one is refused.</summary>
public sealed record SaveProfileResultDto(IReadOnlyList<string> Saved, IReadOnlyDictionary<string, string> Failed, FacebookProfileDto Profile);

public sealed class ProfilePictureRequest
{
    [Required, RegularExpression(SocialSphere.Api.Services.Media.MediaStore.ImageNamePatternText, ErrorMessage = "That isn't a valid image name.")]
    public string ImageName { get; set; } = "";
}

/// <summary>The Instagram text being put in place: written here, pasted into Instagram by the person, then checked.</summary>
/// <param name="Live">For each part, whether Instagram already shows it.</param>
public sealed record InstagramPlanDto(string? Name, string? Bio, string? Website, DateTimeOffset SavedAt, bool NameLive, bool BioLive, bool WebsiteLive, bool AllLive);

/// <summary>The connected Instagram account's profile. Instagram lets apps read it but not change it.</summary>
public sealed record InstagramProfileDto(
    bool Connected,
    string? Why,
    string? Username,
    string? Name,
    string? Bio,
    string? Website,
    bool HasPicture,
    int Followers,
    int Following,
    int Posts,
    InstagramPlanDto? Plan,
    IReadOnlyList<string> Missing,
    int Complete,
    bool CanSwitchComments);

public sealed class InstagramPlanRequest
{
    [StringLength(64, ErrorMessage = "Instagram allows up to 64 characters in the name.")]
    public string? Name { get; set; }

    [StringLength(150, ErrorMessage = "Instagram allows up to 150 characters in the bio.")]
    public string? Bio { get; set; }

    [StringLength(300)]
    public string? Website { get; set; }
}

public sealed record InstagramPostSwitchDto(string Id, string Text, string? Link, DateTimeOffset At, int Likes, int Comments, bool CommentsOn);

/// <summary>What the AI needs to write a short profile text.</summary>
public sealed class ProfileSuggestRequest
{
    /// <summary>instagram-bio | instagram-name | facebook-about | facebook-description</summary>
    [Required, RegularExpression("^(instagram-bio|instagram-name|facebook-about|facebook-description)$", ErrorMessage = "Choose which text to write.")]
    public string For { get; set; } = "";

    /// <summary>What the business does, in the person's own words.</summary>
    [Required, StringLength(300, MinimumLength = 3)]
    public string About { get; set; } = "";

    [StringLength(100)]
    public string? Place { get; set; }

    /// <summary>What visitors should do ("Book on WhatsApp").</summary>
    [StringLength(100)]
    public string? CallToAction { get; set; }

    [RegularExpression(Tones.Pattern, ErrorMessage = "Tone must be friendly, professional, playful or urgent.")]
    public string Tone { get; set; } = "friendly";

    public bool Emojis { get; set; } = true;

    /// <summary>The text there now, so the AI can improve on it.</summary>
    [StringLength(2_000)]
    public string? Current { get; set; }
}

/// <summary>Short texts to choose from, and who wrote them.</summary>
public sealed record SuggestionsDto(Domain.ContentSource Source, string SourceLabel, string? Notice, IReadOnlyList<string> Options, string? Kind = null);
