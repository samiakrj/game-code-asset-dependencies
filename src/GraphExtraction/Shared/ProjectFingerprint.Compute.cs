using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CodeGraphExtractor;

public sealed partial record ProjectFingerprint
{
    private static readonly string[] RootFolders = ["Assets", "Packages", "ProjectSettings"];

    /// <summary>Reads <c>Assets/</c>, <c>Packages/</c>, <c>ProjectSettings/</c>, and local <c>file:</c> packages outside the project.</summary>
    public static ProjectFingerprint Compute(string unityProjectRootPath, CancellationToken cancellationToken = default)
    {
        var files = new List<(string Path, long Length, long WrittenTicks)>();
        foreach (var folder in RootFolders)
            AddFiles(Path.Combine(unityProjectRootPath, folder), folder, files, cancellationToken);
        foreach (var (name, path) in ReadLocalPackageDirectories(unityProjectRootPath))
        {
            if (new FileInfo(path) is { Exists: true } tarball) files.Add(("Packages/" + name, tarball.Length, tarball.LastWriteTimeUtc.Ticks));
            else AddFiles(path, "Packages/" + name, files, cancellationToken);
        }
        files.Sort((left, right) => StringComparer.Ordinal.Compare(left.Path, right.Path));

        using var structure = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var code = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in files)
        {
            var isSource = file.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
            structure.AppendData(Encoding.UTF8.GetBytes(isSource ? $"{file.Path}\n" : $"{file.Path}\0{file.Length}\0{file.WrittenTicks}\n"));
            if (isSource) code.AppendData(Encoding.UTF8.GetBytes($"{file.Path}\0{file.Length}\0{file.WrittenTicks}\n"));
        }
        return new ProjectFingerprint(Convert.ToHexStringLower(structure.GetHashAndReset()), Convert.ToHexStringLower(code.GetHashAndReset()));
    }

    // Unity ignores hidden items and items whose names end with '~'.
    private static void AddFiles(string directory, string relativeDirectory,
        List<(string Path, long Length, long WrittenTicks)> files, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(directory)) return;
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos())
        {
            if (entry.Name.StartsWith('.') || entry.Name.EndsWith('~')) continue;
            var relativePath = relativeDirectory + "/" + entry.Name;
            if (entry is FileInfo file) files.Add((relativePath, file.Length, file.LastWriteTimeUtc.Ticks));
            else if (!entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) AddFiles(entry.FullName, relativePath, files, cancellationToken);
        }
    }

    // Packages inside a walked folder are already included.
    private static bool IsInRootFolder(string unityProjectRootPath, string path) => RootFolders.Any(folder =>
        UnityProjectPackagePaths.IsContainedPath(Path.GetRelativePath(Path.Combine(unityProjectRootPath, folder), path)));

    // Unity resolves "file:" package paths relative to the Packages folder.
    private static IEnumerable<(string Name, string Directory)> ReadLocalPackageDirectories(string unityProjectRootPath)
    {
        var packagesDirectory = Path.Combine(unityProjectRootPath, "Packages");
        var manifestPath = Path.Combine(packagesDirectory, "manifest.json");
        if (!File.Exists(manifestPath)) return [];
        try
        {
            using var manifest = JsonDocument.Parse(File.ReadAllBytes(manifestPath));
            if (!manifest.RootElement.TryGetProperty("dependencies", out var dependencies) || dependencies.ValueKind != JsonValueKind.Object) return [];
            return dependencies.EnumerateObject()
                .Where(dependency => dependency.Value.ValueKind == JsonValueKind.String
                    && dependency.Value.GetString()!.StartsWith("file:", StringComparison.Ordinal))
                .Select(dependency => (dependency.Name, Path.GetFullPath(dependency.Value.GetString()!["file:".Length..], packagesDirectory)))
                .Where(package => !IsInRootFolder(unityProjectRootPath, package.Item2))
                .OrderBy(package => package.Name, StringComparer.Ordinal).ToArray();
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or NotSupportedException)
        {
            return []; // An invalid manifest still changes the Structure hash through its own size and write time.
        }
    }
}
