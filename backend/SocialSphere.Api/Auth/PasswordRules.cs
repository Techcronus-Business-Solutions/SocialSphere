namespace SocialSphere.Api.Auth;

/// <summary>What makes a password acceptable for a new account. Kept simple and explained in plain words.</summary>
public static class PasswordRules
{
    public const int MinLength = 8;
    public const int MaxLength = 128;

    // A short list of the passwords everyone tries first (each of these would pass the length and digit rules).
    private static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        "password1", "password12", "password123", "password1234", "passw0rd", "p@ssw0rd", "p@ssword1", "qwerty123", "qwerty1234",
        "qwertyuiop1", "abc12345", "abcd1234", "abcd12345", "letmein123", "welcome1", "welcome123", "admin123", "admin1234",
        "iloveyou1", "iloveyou123", "monkey123", "dragon123", "football1", "baseball1", "changeme1", "changeme123",
        "test1234", "testing123", "socialsphere1", "socialsphere123", "demo@12345", "demo12345", "12345678a", "1234567a",
    };

    /// <summary>Returns a sentence describing the first problem, or null if the password is fine.</summary>
    public static string? Check(string? password, string? email, string? displayName)
    {
        if (string.IsNullOrEmpty(password)) return "Choose a password.";
        if (password.Length < MinLength) return $"Use at least {MinLength} characters.";
        if (password.Length > MaxLength) return $"Use at most {MaxLength} characters.";
        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit)) return "Include at least one letter and one number.";
        if (password.All(c => c == password[0])) return "That password is too repetitive. Mix it up.";
        if (Common.Contains(password)) return "That password is too common. Pick something harder to guess.";

        var local = email?.Split('@')[0].Trim();
        if (local is { Length: >= 4 } && password.Contains(local, StringComparison.OrdinalIgnoreCase))
            return "Your password shouldn't contain your email name.";
        var first = displayName?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (first is { Length: >= 4 } && password.Equals(first, StringComparison.OrdinalIgnoreCase))
            return "Your password shouldn't be your name.";
        return null;
    }
}
