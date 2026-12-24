using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Options;

namespace SocialSphere.Api.Services.Media;

/// <summary>
/// Keeps uploaded images and videos on disk, one folder per user, under file names the server chooses itself
/// (a random id plus the extension of the type it detected). Nothing the browser sends is ever part of a path.
/// A post or story stores only that file name.
/// </summary>
public sealed class MediaStore
{
    /// <summary>32 hex characters and one of the five allowed extensions (three image types, two video types).</summary>
    public const string NamePatternText = @"^[0-9a-f]{32}\.(jpg|png|webp|mp4|mov)\z";

    /// <summary>The same, for pictures only.</summary>
    public const string ImageNamePatternText = @"^[0-9a-f]{32}\.(jpg|png|webp)\z";

    /// <summary>The same, for videos only.</summary>
    public const string VideoNamePatternText = @"^[0-9a-f]{32}\.(mp4|mov)\z";

    /// <summary>Finds media names inside a block of text, such as a story's saved slides.</summary>
    public const string NameInTextPattern = @"[0-9a-f]{32}\.(?:jpg|png|webp|mp4|mov)";
    private static readonly Regex NamePattern = new(NamePatternText, RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex ImageNamePattern = new(ImageNamePatternText, RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex VideoNamePattern = new(VideoNamePatternText, RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly string _root;
    private readonly ILogger<MediaStore> _logger;
    private long _writableUntil = long.MinValue;

    public MediaStore(IOptions<MediaOptions> options, IWebHostEnvironment env, ILogger<MediaStore> logger)
    {
        var configured = string.IsNullOrWhiteSpace(options.Value.RootPath) ? "App_Data/uploads" : options.Value.RootPath.Trim();
        _root = Path.GetFullPath(Path.IsPathRooted(configured) ? configured : Path.Combine(env.ContentRootPath, configured));
        _logger = logger;
    }

    public static bool IsValidName(string? name) => name is not null && NamePattern.IsMatch(name);
    public static bool IsImageName(string? name) => name is not null && ImageNamePattern.IsMatch(name);
    public static bool IsVideoName(string? name) => name is not null && VideoNamePattern.IsMatch(name);

    /// <summary>The address the signed-in browser uses to fetch the file.</summary>
    public static string UrlFor(string name) => "/api/media/" + name;

    /// <summary>The stored name if it is a valid one, otherwise null.</summary>
    public static string? ValidOrNull(string? name) => IsValidName(name) ? name : null;
    public static string? ValidImageOrNull(string? name) => IsImageName(name) ? name : null;
    public static string? ValidVideoOrNull(string? name) => IsVideoName(name) ? name : null;

    /// <summary>Every media name mentioned in a block of text (a story's slides), for working out which files are still in use.</summary>
    public static IEnumerable<string> NamesIn(string? text) =>
        string.IsNullOrEmpty(text) ? [] : Regex.Matches(text, NameInTextPattern, RegexOptions.CultureInvariant).Select(m => m.Value).Distinct();

    public static string ContentTypeFor(string name) => Path.GetExtension(name) switch
    {
        ".jpg" => "image/jpeg",
        ".png" => "image/png",
        ".mp4" => "video/mp4",
        ".mov" => "video/quicktime",
        _ => "image/webp",
    };

    private string UserDir(Guid userId) => Path.Combine(_root, userId.ToString("N"));

    /// <summary>Whether files can be stored. On IIS the application pool has to be given permission to write there first.</summary>
    public bool CanWrite()
    {
        if (Environment.TickCount64 < Interlocked.Read(ref _writableUntil)) return true; // no need to try it for every visitor
        try
        {
            Directory.CreateDirectory(_root);
            using (new FileStream(Path.Combine(_root, $"{Guid.NewGuid():N}.tmp"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            Interlocked.Exchange(ref _writableUntil, Environment.TickCount64 + 600_000);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Uploads can't be stored: the server may not write to {Folder}. {Reason}", _root, ex.Message);
            return false;
        }
    }

    /// <summary>Full path of a user's file. Only accepts names the store itself could have created.</summary>
    public string PathFor(Guid userId, string name)
    {
        if (!IsValidName(name)) throw new ArgumentException("Not a valid media name.", nameof(name));
        return Path.Combine(UserDir(userId), name);
    }

    public bool Exists(Guid userId, string name) => IsValidName(name) && File.Exists(PathFor(userId, name));

    /// <summary>How many pictures the user has stored. Videos and leftover temporary files are not counted.</summary>
    public int CountImages(Guid userId) => CountWhere(userId, IsImageName);

    /// <summary>How many videos the user has stored.</summary>
    public int CountVideos(Guid userId) => CountWhere(userId, IsVideoName);

    private int CountWhere(Guid userId, Func<string?, bool> match)
    {
        var dir = UserDir(userId);
        return Directory.Exists(dir) ? Directory.EnumerateFiles(dir).Count(path => match(Path.GetFileName(path))) : 0;
    }

    /// <summary>Writes the bytes under a fresh name. The file is written to a temporary name first, then moved into place.</summary>
    public async Task<string> SaveAsync(Guid userId, byte[] data, ImageInfo info, CancellationToken ct)
    {
        var dir = UserDir(userId);
        Directory.CreateDirectory(dir);

        var name = Guid.NewGuid().ToString("N") + info.Extension;
        var final = Path.Combine(dir, name);
        var temp = Path.Combine(dir, name + ".tmp");
        try
        {
            await File.WriteAllBytesAsync(temp, data, ct);
            File.Move(temp, final);
        }
        catch
        {
            TryDeleteFile(temp);
            throw;
        }
        return name;
    }

    /// <summary>
    /// A path in the user's folder to write an upload to while it is still being checked. A video is too big to
    /// hold in memory, so it goes to disk first and is renamed (<see cref="CommitTemp"/>) only if it passes.
    /// </summary>
    public string NewTempPath(Guid userId)
    {
        var dir = UserDir(userId);
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, Guid.NewGuid().ToString("N") + ".upload.tmp");
    }

    /// <summary>Gives a checked temporary file its permanent, server-chosen name.</summary>
    public string CommitTemp(Guid userId, string tempPath, string extension)
    {
        var name = Guid.NewGuid().ToString("N") + extension;
        File.Move(tempPath, Path.Combine(UserDir(userId), name));
        return name;
    }

    public void DiscardTemp(string tempPath) => TryDeleteFile(tempPath);

    public bool TryDelete(Guid userId, string name)
    {
        if (!IsValidName(name)) return false;
        return TryDeleteFile(PathFor(userId, name));
    }

    /// <summary>
    /// Deletes this user's files that no post or story uses and that are older than <paramref name="olderThan"/>
    /// (also leftovers of interrupted uploads). Returns how many were removed.
    /// </summary>
    public int Sweep(Guid userId, IReadOnlySet<string> inUse, TimeSpan olderThan, DateTime utcNow)
    {
        var dir = UserDir(userId);
        if (!Directory.Exists(dir)) return 0;

        var removed = 0;
        foreach (var path in Directory.EnumerateFiles(dir))
        {
            var file = Path.GetFileName(path);
            if (IsValidName(file) && inUse.Contains(file)) continue;
            try
            {
                if (utcNow - File.GetLastWriteTimeUtc(path) < olderThan) continue;
            }
            catch (IOException) { continue; }
            if (TryDeleteFile(path)) removed++;
        }
        return removed;
    }

    private bool TryDeleteFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Could not delete an uploaded file: {Reason}", ex.Message);
            return false;
        }
    }
}
