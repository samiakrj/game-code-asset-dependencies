using System.Security.Cryptography;
using System.Text;

namespace CodeGraphExtractor;

internal static class RuntimeCaptureSnapshot
{
    internal static string ReadCompilationManifestHash(string projectPath) =>
        ReadFileHash(UnityProjectPaths.GetCompilationManifestPath(projectPath));

    internal static bool CompilationInputsMatch(IReadOnlyList<UnityRuntimeCompilationInputHash> inputs) =>
        inputs.All(input => !string.IsNullOrWhiteSpace(input.FilePath) && Path.IsPathRooted(input.FilePath)
            && ReadFileHash(input.FilePath) == input.Sha256);

    private static string ReadFileHash(string filePath) => File.Exists(filePath)
        ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(filePath))).ToLowerInvariant() : "";

    internal static string ReadAssetStamp(string projectPath, IEnumerable<AssetIdentity> assets)
    {
        var paths = assets.SelectMany(asset => new[] { asset.Path, asset.Path + ".meta" }).Order(StringComparer.Ordinal);
        var rows = paths.Select(relativePath =>
        {
            var file = new FileInfo(UnityProjectPaths.ResolveProjectFilePath(projectPath, relativePath));
            return relativePath + "\0" + (file.Exists ? file.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "\0" + file.LastWriteTimeUtc.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture) : "missing");
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", rows)))).ToLowerInvariant();
    }

    internal static bool SourcesMatch(string projectPath, IReadOnlyList<UnityRuntimeSourceHash> expectedSources)
    {
        var actualPaths = ReadSourcePaths(projectPath).ToHashSet(UnityProjectPaths.ProjectPathComparer);
        if (actualPaths.Count != expectedSources.Count) return false;
        foreach (var source in expectedSources)
        {
            if (!actualPaths.Remove(source.CodeFilePath)) return false;
            var actualHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(UnityProjectPaths.ResolveProjectFilePath(projectPath, source.CodeFilePath)))).ToLowerInvariant();
            if (actualHash != source.Sha256) return false;
        }
        return true;
    }

    private static IEnumerable<string> ReadSourcePaths(string projectPath)
    {
        var paths = Directory.EnumerateFiles(Path.Combine(projectPath, "Assets"), "*.cs", SearchOption.AllDirectories)
            .Select(path => UnityProjectPaths.ToProjectRelativePath(projectPath, path));
        var manifestPath = UnityProjectPaths.GetCompilationManifestPath(projectPath);
        if (!File.Exists(manifestPath)) return paths;
        using var manifest = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(manifestPath));
        var packageSources = manifest.RootElement.GetProperty("assemblies").EnumerateArray()
            .SelectMany(assembly => assembly.GetProperty("sourceFiles").EnumerateArray().Select(file => file.GetString()!))
            .Select(file => UnityProjectPaths.ToProjectRelativePath(projectPath, UnityProjectPaths.ResolveProjectFilePath(projectPath, file)))
            .Where(file => file.StartsWith("Packages/", StringComparison.Ordinal)).ToArray();
        return paths.Concat(packageSources);
    }
}
