using System.Diagnostics;
using System.Text.Json;

namespace CodeGraphExtractor;

public static class UnityEditorManifestProcessRunner
{
    public static string GetManifestPath(string unityProjectRootPath) => Path.Combine(
        unityProjectRootPath, "Library", "CodeGraphExtractor", "unity-compilation-manifest.unity-code-graph.json");

    public static async Task RefreshManifestAsync(
        string unityProjectRootPath, string unityEditorExecutablePath, CancellationToken cancellationToken = default, string? assetGraphPath = null)
    {
        if (string.IsNullOrWhiteSpace(unityEditorExecutablePath) || !File.Exists(unityEditorExecutablePath))
            throw new FileNotFoundException("The supplied Unity Editor executable does not exist.", unityEditorExecutablePath);

        var expectedVersion = UnityCompilationManifestLoader.ReadProjectEditorVersion(unityProjectRootPath);
        var suppliedVersion = await ReadEditorVersionAsync(unityEditorExecutablePath, cancellationToken);
        if (!string.Equals(expectedVersion, suppliedVersion, StringComparison.Ordinal))
            throw new InvalidDataException($"Unity Editor version '{suppliedVersion}' does not match project version '{expectedVersion}'.");

        var manifestFilePath = GetManifestPath(unityProjectRootPath);
        Directory.CreateDirectory(Path.GetDirectoryName(manifestFilePath)!);
        var temporaryManifestFilePath = manifestFilePath + $".{Guid.NewGuid():N}.tmp";
        var unityLogFilePath = Path.Combine(Path.GetDirectoryName(manifestFilePath)!, "unity-editor.log");
        try
        {
            using var process = new Process { StartInfo = CreateStartInfo(unityEditorExecutablePath, unityProjectRootPath, temporaryManifestFilePath, unityLogFilePath, assetGraphPath) };
            if (!process.Start()) throw new InvalidOperationException("Could not start Unity Editor.");
            try
            {
                await process.WaitForExitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
                throw;
            }
            if (process.ExitCode != 0 || !File.Exists(temporaryManifestFilePath))
                throw new InvalidOperationException($"Unity compilation export failed. See {unityLogFilePath}.");
            using (var document = JsonDocument.Parse(File.ReadAllText(temporaryManifestFilePath)))
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Unity wrote an invalid compilation manifest.");
            }
            File.Move(temporaryManifestFilePath, manifestFilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryManifestFilePath)) File.Delete(temporaryManifestFilePath);
        }
    }

    private static async Task<string> ReadEditorVersionAsync(string unityEditorExecutablePath, CancellationToken cancellationToken)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(Path.GetFullPath(unityEditorExecutablePath))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                ArgumentList = { "-version" }
            }
        };
        if (!process.Start()) throw new InvalidOperationException("Could not query Unity Editor version.");
        var standardOutput = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var standardError = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }
        var version = (await standardOutput).Trim();
        var errorOutput = (await standardError).Trim();
        if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(version))
            throw new InvalidOperationException($"Could not read Unity Editor version from -version. {errorOutput}");
        return version;
    }

    private static ProcessStartInfo CreateStartInfo(
        string unityEditorExecutablePath, string unityProjectRootPath, string manifestFilePath, string unityLogFilePath, string? assetGraphPath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = Path.GetFullPath(unityEditorExecutablePath),
            WorkingDirectory = unityProjectRootPath,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in new[]
        {
            "-batchmode", "-nographics", "-quit", "-projectPath", unityProjectRootPath,
            "-executeMethod", "GameCodeAssetDependencies.Editor.UnityCompilationManifestExporter.ExportCompilationManifest",
            "-codeGraphManifestOutput", manifestFilePath, "-logFile", unityLogFilePath
        }) startInfo.ArgumentList.Add(argument);
        if (assetGraphPath is not null)
        {
            startInfo.ArgumentList.Add("-codeAssetGraphInput");
            startInfo.ArgumentList.Add(Path.GetFullPath(assetGraphPath));
        }
        return startInfo;
    }
}
