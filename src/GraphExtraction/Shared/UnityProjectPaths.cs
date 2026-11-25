namespace CodeGraphExtractor;

/// <summary>Defines Unity project paths and generated-data paths under Library/.</summary>
public static class UnityProjectPaths
{
    public static string GetProjectVersionPath(string unityProjectRootPath) =>
        Path.Combine(unityProjectRootPath, "ProjectSettings", "ProjectVersion.txt");

    public static bool IsUnityProject(string unityProjectRootPath) => File.Exists(GetProjectVersionPath(unityProjectRootPath));

    /// <summary>Returns the generated-data directory under Library/.</summary>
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

    /// <summary>Compares file paths without case on Windows and with case elsewhere.</summary>
    public static StringComparer ProjectPathComparer => OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal static bool IsProjectSourceFile(string sourceFilePath, string unityProjectRootPath)
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath)) return false;
        var path = ToProjectRelativePath(unityProjectRootPath, sourceFilePath);
        return path.StartsWith("Assets/", StringComparison.Ordinal) || path.StartsWith("Packages/", StringComparison.Ordinal)
            || path.StartsWith("Generated/", StringComparison.Ordinal);
    }

    internal static string ToProjectRelativePath(string unityProjectRootPath, string sourceFilePath)
    {
        var physicalPath = Path.GetFullPath(sourceFilePath, unityProjectRootPath);
        var relative = Path.GetRelativePath(unityProjectRootPath, physicalPath).Replace('\\', '/');
        if (relative.StartsWith("Assets/", StringComparison.Ordinal) || relative.StartsWith("Packages/", StringComparison.Ordinal)) return relative;
        const string generatedPrefix = "Library/CodeGraphExtractor/GeneratedSources/";
        if (relative.StartsWith(generatedPrefix, StringComparison.Ordinal)) return "Generated/" + relative[generatedPrefix.Length..];
        var packagePath = UnityProjectPackagePaths.MapPhysicalPath(unityProjectRootPath, physicalPath);
        if (packagePath is not null) return packagePath;
        const string cachePrefix = "Library/PackageCache/";
        if (!relative.StartsWith(cachePrefix, StringComparison.Ordinal)) return relative;
        var packageSeparator = relative.IndexOf('/', cachePrefix.Length);
        if (packageSeparator < 0) return relative;
        var packageName = relative[cachePrefix.Length..packageSeparator].Split('@')[0];
        return "Packages/" + packageName + relative[packageSeparator..];
    }

    /// <summary>
    /// Converts a project-relative file path to the path that Unity uses for the asset.
    /// A file in an embedded package folder gets <c>Packages/&lt;package name&gt;/</c>. Other paths do not change.
    /// </summary>
    public static string ToUnityAssetPath(string unityProjectRootPath, string relativePath) =>
        relativePath.StartsWith("Packages/", StringComparison.Ordinal)
            ? UnityProjectPackagePaths.MapPhysicalPath(unityProjectRootPath, Path.GetFullPath(relativePath, unityProjectRootPath)) ?? relativePath
            : relativePath;

    internal static string ResolveProjectFilePath(string unityProjectRootPath, string filePath) =>
        filePath.StartsWith("Packages/", StringComparison.Ordinal) ? UnityProjectPackagePaths.ResolvePackagePath(unityProjectRootPath, filePath)
        : filePath.StartsWith("Generated/", StringComparison.Ordinal) ? Path.GetFullPath("Library/CodeGraphExtractor/GeneratedSources/" + filePath[10..], unityProjectRootPath)
        : Path.GetFullPath(filePath, unityProjectRootPath);
}
