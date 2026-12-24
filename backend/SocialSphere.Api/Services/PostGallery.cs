using System.Text.Json;
using SocialSphere.Api.Domain;
using SocialSphere.Api.Models;
using SocialSphere.Api.Services.Media;

namespace SocialSphere.Api.Services;

/// <summary>
/// The pictures and videos of a post after the first one, stored as a small block of JSON on the post. The first picture (or
/// the first video and its cover) stays in the post's own columns, so calendars and statistics keep showing one picture.
/// </summary>
public static class PostGallery
{
    /// <summary>The most pictures and videos one post can have. Instagram and Facebook both take ten from an app.</summary>
    public const int Max = 10;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static List<PostMediaDto> Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return (JsonSerializer.Deserialize<List<PostMediaDto>>(json, Json) ?? []).Where(m => MediaStore.IsValidName(m.Name)).ToList();
        }
        catch (JsonException) { return []; }
    }

    public static string? Write(IReadOnlyCollection<PostMediaInput>? items) =>
        items is null || items.Count == 0
            ? null
            : JsonSerializer.Serialize(items.Select(m => new PostMediaDto(m.Name, string.IsNullOrWhiteSpace(m.Alt) ? null : m.Alt.Trim(), m.Cover)), Json);

    /// <summary>Every file the post uses: the first picture and video, and the rest with their covers.</summary>
    public static IEnumerable<string> FilesOf(Post p)
    {
        if (p.ImagePath is not null) yield return p.ImagePath;
        if (p.VideoPath is not null) yield return p.VideoPath;
        foreach (var name in MediaStore.NamesIn(p.GalleryJson)) yield return name;
    }

    /// <summary>How many pictures and videos the post shows, counting a video and its cover as one.</summary>
    public static int CountOf(Post p) => (p.ImagePath is null && p.VideoPath is null ? 0 : 1) + Read(p.GalleryJson).Count;

    public static bool HasVideo(Post p) => p.VideoPath is not null || Read(p.GalleryJson).Any(m => MediaStore.IsVideoName(m.Name));
}
