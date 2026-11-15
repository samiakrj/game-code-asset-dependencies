namespace DependencyExplorer.Core;

public static class UnityProjectValidator
{
    public static string Validate(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Select a Unity project folder first.");
        path = path.Trim();
        if (path.Replace('\\', '/').StartsWith("//", StringComparison.Ordinal))
            throw new ArgumentException("Select a local project, not a network or device path.");
        var fullPath = Path.GetFullPath(path);
        var missing = new[] { "Assets", "Packages", "ProjectSettings" }
            .Where(name => !Directory.Exists(Path.Combine(fullPath, name))).ToArray();
        if (missing.Length > 0)
            throw new ArgumentException($"This is not a Unity project root. Missing folders: {string.Join(", ", missing)}.");
        return fullPath;
    }
}
