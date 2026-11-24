using System.Collections.Concurrent;
using System.Text.Json;

namespace CodeGraphExtractor;

internal static class UnityProjectPackagePaths
{
    private sealed record PackagePath(string AssetPath, string ResolvedPath);
    private sealed record Snapshot(long WrittenTicks, long Length, PackagePath[] Packages);
    private static readonly ConcurrentDictionary<string, Snapshot> Snapshots = new(UnityProjectPaths.ProjectPathComparer);

    internal static string? MapPhysicalPath(string projectPath, string physicalPath)
    {
        foreach (var package in ReadPackages(projectPath))
        {
            var relative = Path.GetRelativePath(package.ResolvedPath, physicalPath);
            if (IsContainedPath(relative)) return package.AssetPath + "/" + relative.Replace('\\', '/');
        }
        return null;
    }

    internal static string ResolvePackagePath(string projectPath, string assetPath)
    {
        foreach (var package in ReadPackages(projectPath))
            if (assetPath.StartsWith(package.AssetPath + "/", StringComparison.Ordinal))
                return Path.GetFullPath(assetPath[(package.AssetPath.Length + 1)..], package.ResolvedPath);
        return Path.GetFullPath(assetPath, projectPath);
    }

    /// <summary>Describes the package path mapping, which decides the file paths in the results.</summary>
    internal static string Describe(string projectPath) =>
        string.Join("|", ReadPackages(projectPath).Select(package => package.AssetPath + "=" + package.ResolvedPath));

    private static PackagePath[] ReadPackages(string projectPath)
    {
        var manifestFile = new FileInfo(UnityProjectPaths.GetCompilationManifestPath(projectPath));
        if (!manifestFile.Exists) return [];
        if (Snapshots.TryGetValue(projectPath, out var previous) && previous.WrittenTicks == manifestFile.LastWriteTimeUtc.Ticks
            && previous.Length == manifestFile.Length) return previous.Packages;
        using var document = JsonDocument.Parse(File.ReadAllBytes(manifestFile.FullName));
        var packages = document.RootElement.TryGetProperty("packages", out var entries)
            ? entries.EnumerateArray().Select(entry => ReadPackage(entry, projectPath)).OrderByDescending(package => package.ResolvedPath.Length).ToArray()
            : [];
        Snapshots[projectPath] = new Snapshot(manifestFile.LastWriteTimeUtc.Ticks, manifestFile.Length, packages);
        return packages;
    }

    private static PackagePath ReadPackage(JsonElement entry, string projectPath)
    {
        var assetPath = entry.GetProperty("assetPath").GetString();
        var resolvedPath = entry.GetProperty("resolvedPath").GetString();
        if (string.IsNullOrWhiteSpace(assetPath) || !assetPath.StartsWith("Packages/", StringComparison.Ordinal)
            || assetPath.Split('/').Length != 2 || assetPath.Contains('\\') || assetPath.Split('/').Any(part => part is "" or "." or "..")
            || string.IsNullOrWhiteSpace(resolvedPath)) throw new InvalidDataException("Invalid registered package path in the compilation manifest.");
        return new PackagePath(assetPath, Path.GetFullPath(resolvedPath, projectPath));
    }

    internal static bool IsContainedPath(string relativePath) => !Path.IsPathRooted(relativePath) && relativePath != ".."
        && !relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
        && !relativePath.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
}
