using System.Security.Cryptography;

namespace SocialSphere.Api.Auth;

/// <summary>
/// The secret that signs the login tokens when none is set (Jwt__SigningKey). A published server makes its own the first time it
/// starts and keeps it in App_Data/keys, so people stay signed in when the server restarts.
/// </summary>
public static class SigningKey
{
    public const int MinimumLength = 32;

    /// <summary>The example value from .env.example. Everybody can read it there, so it is no secret.</summary>
    private const string Example = "replace-with-a-long-random-string-at-least-32-chars";

    public static bool IsSecret(string? key) => !string.IsNullOrWhiteSpace(key) && key.Length >= MinimumLength && key != Example;

    public static string New() => Convert.ToHexString(RandomNumberGenerator.GetBytes(48));

    /// <summary>The key kept in <paramref name="folder"/>, made now if there is none. Null when the folder can't be written to.</summary>
    public static string? KeptIn(string folder)
    {
        var file = Path.Combine(folder, "signing.key");
        try
        {
            if (!File.Exists(file))
            {
                Directory.CreateDirectory(folder);
                try
                {
                    using var made = new StreamWriter(new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None));
                    made.Write(New());
                }
                catch (IOException) when (File.Exists(file)) { /* another copy of the server was a moment quicker: use its key */ }
            }
            for (var attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    if (File.ReadAllText(file).Trim() is { Length: >= MinimumLength } kept) return kept;
                }
                catch (IOException) { /* still being written */ }
                Thread.Sleep(50);
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}
