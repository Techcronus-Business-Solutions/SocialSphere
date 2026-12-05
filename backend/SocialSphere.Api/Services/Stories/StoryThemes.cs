namespace SocialSphere.Api.Services.Stories;

/// <summary>A colour scheme the writer can pick for a slide. Every one keeps its text readable (text colour against both ends).</summary>
public sealed record StoryTheme(string Name, string From, string To, int Angle, string Text);

public static class StoryThemes
{
    public static readonly IReadOnlyList<StoryTheme> All =
    [
        new("sunset", "#ea580c", "#be185d", 160, "#ffffff"),
        new("ocean", "#0369a1", "#4338ca", 165, "#ffffff"),
        new("forest", "#15803d", "#064e3b", 170, "#ffffff"),
        new("berry", "#7c3aed", "#be185d", 150, "#ffffff"),
        new("midnight", "#0f172a", "#3730a3", 165, "#ffffff"),
        new("cream", "#fef3c7", "#fdba74", 160, "#3b2410"),
        new("coffee", "#78350f", "#451a03", 170, "#ffffff"),
        new("mint", "#99f6e4", "#bef264", 160, "#134e4a"),
    ];

    public static StoryTheme? Find(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : All.FirstOrDefault(t => t.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>A theme by position, wrapping around, for when the writer gave none or an unknown one.</summary>
    public static StoryTheme At(int index) => All[((index % All.Count) + All.Count) % All.Count];

    /// <summary>The order of themes that suit a tone, so a story reads as one piece.</summary>
    public static IReadOnlyList<string> ForTone(string tone) => tone switch
    {
        "professional" => ["midnight", "ocean", "cream", "forest"],
        "playful" => ["berry", "sunset", "mint", "ocean"],
        "urgent" => ["sunset", "midnight", "coffee", "berry"],
        _ => ["sunset", "mint", "ocean", "cream"],
    };

    public static string Names => string.Join(", ", All.Select(t => t.Name));
}
