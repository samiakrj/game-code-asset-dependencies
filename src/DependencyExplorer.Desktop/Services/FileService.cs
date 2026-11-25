using System.Diagnostics;

namespace DependencyExplorer.Desktop.Services;

public sealed class FileService
{
    public void Open(string projectPath, string filePath)
    {
        Launch(ResolvePath(projectPath, filePath));
    }

    public void ShowInFolder(string projectPath, string filePath)
    {
        var fullPath = ResolvePath(projectPath, filePath);
        Launch(Path.GetDirectoryName(fullPath)!);
    }

    private static void Launch(string path)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = path,
            UseShellExecute = true
        });
    }

    public static string GetFilePath(string path)
    {
        int index = path.LastIndexOf(':');

        if (index >= 0 &&
            int.TryParse(path[(index + 1)..], out _))
        {
            return path[..index];
        }

        return path;
    }

    public string ResolvePath(string projectPath, string filePath)
    {
        filePath = GetFilePath(filePath);

        var fullPath = Path.GetFullPath(
            Path.Combine(projectPath, filePath));

        if (File.Exists(fullPath))
            return fullPath;

        var packagePath = ResolvePackagePath(projectPath, filePath);

        if (packagePath is not null)
            return packagePath;

        throw new FileNotFoundException(
            "File could not be found.", fullPath);
    }

    private static string? ResolvePackagePath(
        string projectPath, string filePath)
    {
        var normalizedPath = filePath.Replace('\\', '/');

        if (!normalizedPath.StartsWith("Packages/"))
            return null;

        var parts = normalizedPath.Split('/', 3);

        if (parts.Length != 3)
            return null;

        var packageName = parts[1];
        var relativePath = parts[2];

        var cachePath = Path.Combine(
            projectPath, "Library", "PackageCache");

        if (!Directory.Exists(cachePath))
            return null;

        foreach (var directory in Directory.EnumerateDirectories(
            cachePath, packageName + "@*"))
        {
            var candidate = Path.Combine(directory, relativePath);

            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }
}