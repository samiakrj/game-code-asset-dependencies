using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CodeGraphExtractor;

/// <summary>What one Unity batch-mode launch exports. Combine flags to pay the Editor start-up cost once.</summary>
[Flags]
public enum UnityBatchExports
{
    None = 0,
    /// <summary>The original-format asset scan, written to the supplied asset-graph path.</summary>
    AssetGraph = 1,
    /// <summary>The Editor compilation manifest read by the code-graph extractor.</summary>
    CompilationManifest = 2,
    /// <summary>The internal reference cache for the asset graph; required for code-to-asset edges.</summary>
    CodeAssetReferences = 4,
    All = AssetGraph | CompilationManifest | CodeAssetReferences
}

/// <summary>Runs the Unity Editor in batch mode with the package's <c>UnityBatchExporter.Export</c> entry point.</summary>
public static partial class UnityEditorBatchRunner
{
    private const string ExportMethodName = "GameCodeAssetDependencies.Editor.UnityBatchExporter.Export";

    /// <summary>
    /// Exports the requested data in one Editor launch. <paramref name="assetGraphPath"/> is written for
    /// <see cref="UnityBatchExports.AssetGraph"/> and read for <see cref="UnityBatchExports.CodeAssetReferences"/>.
    /// Outputs replace existing files only after Unity succeeds. The project must not be open in another Editor.
    /// </summary>
    public static async Task RunBatchExportAsync(string unityProjectRootPath, string unityEditorExecutablePath,
        UnityBatchExports exports, string? assetGraphPath = null, CancellationToken cancellationToken = default)
    {
        if (exports == UnityBatchExports.None) throw new ArgumentException("Choose at least one Unity export.", nameof(exports));
        if (string.IsNullOrWhiteSpace(unityEditorExecutablePath) || !File.Exists(unityEditorExecutablePath))
            throw new FileNotFoundException("The supplied Unity Editor executable does not exist.", unityEditorExecutablePath);
        var exportsAssetGraph = exports.HasFlag(UnityBatchExports.AssetGraph);
        var exportsManifest = exports.HasFlag(UnityBatchExports.CompilationManifest);
        var exportsReferences = exports.HasFlag(UnityBatchExports.CodeAssetReferences);
        if ((exportsAssetGraph || exportsReferences) && string.IsNullOrWhiteSpace(assetGraphPath))
            throw new ArgumentException("Asset-graph and reference exports require an asset-graph path.", nameof(assetGraphPath));
        if (exportsReferences && !exportsAssetGraph && !File.Exists(assetGraphPath))
            throw new FileNotFoundException("Asset graph input does not exist.", assetGraphPath);

        await ValidateEditorVersionAsync(unityProjectRootPath, unityEditorExecutablePath, cancellationToken);

        Directory.CreateDirectory(UnityProjectPaths.GetDataDirectory(unityProjectRootPath));
        // Unity writes temporary files; they are validated and moved so a failed export keeps previous outputs.
        var pendingOutputs = new List<(string TemporaryPath, string FinalPath)>();
        var unityArguments = new List<string>();
        if (exportsAssetGraph)
        {
            var temporaryAssetGraphPath = CreateTemporaryPath(assetGraphPath!);
            pendingOutputs.Add((temporaryAssetGraphPath, Path.GetFullPath(assetGraphPath!)));
            unityArguments.AddRange(["-assetGraphOutput", temporaryAssetGraphPath]);
        }
        if (exportsManifest)
        {
            var temporaryManifestPath = CreateTemporaryPath(UnityProjectPaths.GetCompilationManifestPath(unityProjectRootPath));
            pendingOutputs.Add((temporaryManifestPath, UnityProjectPaths.GetCompilationManifestPath(unityProjectRootPath)));
            unityArguments.AddRange(["-codeGraphManifestOutput", temporaryManifestPath]);
        }
        // The reference cache stores the scan's hash, so reading the temporary scan matches the moved file.
        if (exportsReferences)
            unityArguments.AddRange(["-codeAssetGraphInput", exportsAssetGraph ? pendingOutputs[0].TemporaryPath : Path.GetFullPath(assetGraphPath!)]);
        try
        {
            await RunUnityAsync(unityEditorExecutablePath, unityProjectRootPath, unityArguments, cancellationToken);
            foreach (var (temporaryPath, _) in pendingOutputs) ValidateJsonObject(temporaryPath, unityProjectRootPath);
            foreach (var (temporaryPath, finalPath) in pendingOutputs)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(finalPath)!);
                File.Move(temporaryPath, finalPath, overwrite: true);
            }
        }
        finally
        {
            foreach (var (temporaryPath, _) in pendingOutputs)
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    public static async Task ValidateEditorVersionAsync(string unityProjectRootPath, string unityEditorExecutablePath,
        CancellationToken cancellationToken = default)
    {
        var expectedVersion = UnityProjectPaths.ReadEditorVersion(unityProjectRootPath);
        var suppliedVersion = await ReadEditorVersionAsync(unityEditorExecutablePath, cancellationToken);
        if (!string.Equals(expectedVersion, suppliedVersion, StringComparison.Ordinal))
            throw new InvalidDataException($"Unity Editor version '{suppliedVersion}' does not match project version '{expectedVersion}'.");
    }

    private static string CreateTemporaryPath(string finalPath)
    {
        var fullPath = Path.GetFullPath(finalPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        return Path.Combine(Path.GetDirectoryName(fullPath)!, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
    }

    private static void ValidateJsonObject(string outputPath, string unityProjectRootPath)
    {
        if (!File.Exists(outputPath))
            throw new InvalidOperationException($"Unity did not write {Path.GetFileName(outputPath)}. See {UnityProjectPaths.GetEditorLogPath(unityProjectRootPath)}.");
        using var document = JsonDocument.Parse(File.ReadAllBytes(outputPath));
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Unity wrote invalid JSON to {Path.GetFileName(outputPath)}.");
    }

    private static async Task RunUnityAsync(string unityEditorExecutablePath, string unityProjectRootPath,
        IEnumerable<string> exportArguments, CancellationToken cancellationToken)
    {
        var unityLogFilePath = UnityProjectPaths.GetEditorLogPath(unityProjectRootPath);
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
            "-executeMethod", ExportMethodName, "-logFile", unityLogFilePath
        }.Concat(exportArguments)) startInfo.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = startInfo };
        if (!process.Start()) throw new InvalidOperationException("Could not start Unity Editor.");
        await WaitForExitOrKillAsync(process, cancellationToken);
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Unity batch export failed (exit code {process.ExitCode}). See {unityLogFilePath}."
                + ReadLogFailureSummary(unityLogFilePath));
    }

    // The log is long; the lines naming the failure are enough to explain most problems.
    internal static string ReadLogFailureSummary(string unityLogFilePath)
    {
        try
        {
            using var logStream = new FileStream(unityLogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var logReader = new StreamReader(logStream);
            var failureLines = new List<string>();
            while (logReader.ReadLine() is { } line)
            {
                var failure = line.Trim();
                if (!FailureLinePattern().IsMatch(failure) || failureLines.Contains(failure, StringComparer.Ordinal)) continue;
                failureLines.Add(failure);
                if (failureLines.Count == 8) break;
            }
            return failureLines.Count == 0 ? "" : Environment.NewLine + string.Join(Environment.NewLine, failureLines);
        }
        // A child process can retain the log handle; keep the original Unity failure and its log path.
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return ""; }
    }

    // Unity echoes its arguments one per line, so "-executeMethod" alone is not a failure.
    [GeneratedRegex(@"Exception|error CS\d+|executeMethod (class|method)|another Unity instance|Aborting batchmode", RegexOptions.IgnoreCase)]
    private static partial Regex FailureLinePattern();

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
        await WaitForExitOrKillAsync(process, cancellationToken);
        var version = (await standardOutput).Trim();
        var errorOutput = (await standardError).Trim();
        if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(version))
            throw new InvalidOperationException($"Could not read Unity Editor version from -version. {errorOutput}");
        return version;
    }

    private static async Task WaitForExitOrKillAsync(Process process, CancellationToken cancellationToken)
    {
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
    }
}
