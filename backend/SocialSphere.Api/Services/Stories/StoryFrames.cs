using System.Text.Json;
using SocialSphere.Api.Models;
using SocialSphere.Api.Services.Media;

namespace SocialSphere.Api.Services.Stories;

/// <summary>What is sent for one slide: the picture the browser drew of it, or the slide's own video.</summary>
public sealed record StoryFrame(string Name);

/// <summary>What happened to one slide on one channel.</summary>
/// <param name="Sent">It is up (or was a practice send).</param>
/// <param name="Unsure">The connection was lost while it was going up, so it may be. It is not sent again by itself.</param>
public sealed record StorySend(SocialPlatform Channel, int Slide, bool Sent, bool Simulated, string? Id, string? Error, bool Unsure = false);

public static class StoryFrames
{
    /// <summary>Slides are drawn at exactly this size, the one both channels recommend.</summary>
    public const int Width = 1080, Height = 1920;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public static List<StoryFrame> Read(string? json) => Parse<StoryFrame>(json).Where(f => MediaStore.IsValidName(f.Name)).ToList();
    public static string Write(IEnumerable<StoryFrame> frames) => JsonSerializer.Serialize(frames, Json);
    public static List<StorySend> ReadSends(string? json) => Parse<StorySend>(json);
    public static string WriteSends(IEnumerable<StorySend> sends) => JsonSerializer.Serialize(sends, Json);

    private static List<T> Parse<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<T>>(json, Json) ?? []; }
        catch (JsonException) { return []; }
    }
}
