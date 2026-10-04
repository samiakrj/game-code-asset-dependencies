namespace CodeGraphExtractor;

internal static class UnityProjectPaths
{
    internal static StringComparer ProjectPathComparer => OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal static bool IsSourceFileUnderAssets(string sourceFilePath, string unityProjectRootPath)
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath)) return false;
        var assetsDirectory = Path.Combine(unityProjectRootPath, "Assets");
        var relativePath = Path.GetRelativePath(assetsDirectory, Path.GetFullPath(sourceFilePath));
        return !Path.IsPathRooted(relativePath) && relativePath != ".."
            && !relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && !relativePath.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
    }

    internal static string ToProjectRelativePath(string unityProjectRootPath, string sourceFilePath) =>
        Path.GetRelativePath(unityProjectRootPath, sourceFilePath).Replace('\\', '/');
}
