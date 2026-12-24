namespace SocialSphere.Api.Infrastructure;

/// <summary>
/// Loads KEY=VALUE pairs from a ".env" file into environment variables: in Development the repository's file, which the API
/// shares with docker-compose, and for a published server the file next to it. Variables that are already set win. Values are
/// never logged.
/// </summary>
public static class DotEnv
{
    public static string? Load(string startDirectory, int maxLevelsUp = 4)
    {
        var dir = new DirectoryInfo(startDirectory);
        for (var i = 0; dir is not null && i <= maxLevelsUp; i++, dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, ".env");
            if (!File.Exists(path)) continue;

            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                if (line.StartsWith("export ", StringComparison.Ordinal)) line = line[7..].TrimStart();

                var eq = line.IndexOf('=');
                if (eq <= 0) continue;

                var key = line[..eq].Trim();
                var value = line[(eq + 1)..].Trim();
                if (value.Length >= 2 && (value[0] == '"' && value[^1] == '"' || value[0] == '\'' && value[^1] == '\''))
                    value = value[1..^1];

                if (Environment.GetEnvironmentVariable(key) is null)
                    Environment.SetEnvironmentVariable(key, value);
            }
            return path;
        }
        return null;
    }
}
