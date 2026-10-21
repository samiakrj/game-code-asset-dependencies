namespace CodeGraphExtractor;

/// <summary>File conventions of a Unity project and of the data this tool keeps in its Library folder.</summary>
public static class UnityProjectPaths
{
    public static string GetProjectVersionPath(string unityProjectRootPath) =>
        Path.Combine(unityProjectRootPath, "ProjectSettings", "ProjectVersion.txt");

    public static bool IsUnityProject(string unityProjectRootPath) => File.Exists(GetProjectVersionPath(unityProjectRootPath));

    /// <summary>Generated data stays in Library/, which Unity projects do not commit.</summary>
    public static string GetDataDirectory(string unityProjectRootPath) =>
        Path.Combine(unityProjectRootPath, "Library", "CodeGraphExtractor");

    public static string GetCompilationManifestPath(string unityProjectRootPath) =>
        Path.Combine(GetDataDirectory(unityProjectRootPath), "unity-compilation-manifest.unity-code-graph.json");

    public static string GetCodeAssetReferencesPath(string unityProjectRootPath) =>
        Path.Combine(GetDataDirectory(unityProjectRootPath), "unity-code-asset-references.json");

    public static string GetEditorLogPath(string unityProjectRootPath) =>
        Path.Combine(GetDataDirectory(unityProjectRootPath), "unity-editor.log");

    public static string ReadEditorVersion(string unityProjectRootPath)
    {
        const string key = "m_EditorVersion:";
        var projectVersion = File.ReadLines(GetProjectVersionPath(unityProjectRootPath))
            .Select(line => line.Trim())
            .FirstOrDefault(line => line.StartsWith(key, StringComparison.Ordinal))?[key.Length..].Trim();
        if (string.IsNullOrWhiteSpace(projectVersion))
            throw new InvalidDataException("ProjectVersion.txt does not specify a Unity Editor version.");
        return projectVersion;
    }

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
