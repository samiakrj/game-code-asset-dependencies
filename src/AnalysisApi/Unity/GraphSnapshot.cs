using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using AnalysisApi.Shared;
using CodeGraphExtractor;

namespace AnalysisApi.Unity;

internal static class GraphSnapshots
{
    private const string FileName = "snapshot.json";
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>Changes when the API or extractor build changes, so graphs from an older build are created again.</summary>
    public static readonly string ToolVersion = string.Join("+", new[] { typeof(GraphSnapshots).Assembly, typeof(ProjectFingerprint).Assembly }
        .Select(assembly => assembly.ManifestModule.ModuleVersionId.ToString("N")[..12]));

    public static GraphSnapshot? Read(string graphDirectory)
    {
        var path = Path.Combine(graphDirectory, FileName);
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<GraphSnapshot>(File.ReadAllBytes(path), Options); }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    public static void Write(string graphDirectory, GraphSnapshot snapshot) =>
        File.WriteAllBytes(Path.Combine(graphDirectory, FileName), JsonSerializer.SerializeToUtf8Bytes(snapshot, Options));

    /// <summary>Returns the snapshot only if this build created it for the project's current Editor version.</summary>
    public static GraphSnapshot? Reusable(GraphSnapshot? snapshot, string unityVersion) =>
        snapshot is not null && snapshot.ToolVersion == ToolVersion && snapshot.UnityVersion == unityVersion ? snapshot : null;

    public static string? HashFile(string path) =>
        File.Exists(path) ? Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) : null;

    /// <summary>Reads the git commit with the git command line. Returns null when git or a work tree is absent.</summary>
    public static GitState? ReadGitState(string projectRootPath)
    {
        var commit = RunGit(projectRootPath, "rev-parse", "HEAD");
        if (string.IsNullOrWhiteSpace(commit)) return null;
        var status = RunGit(projectRootPath, "status", "--porcelain", "--", "Assets", "Packages", "ProjectSettings");
        return new GitState(commit.Trim(), !string.IsNullOrWhiteSpace(status));
    }

    /// <summary>Runs git in <paramref name="workingDirectory"/>. Returns null when git fails, times out, or is absent.</summary>
    internal static string? RunGit(string workingDirectory, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = System.Text.Encoding.UTF8
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(startInfo);
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            // ponytail: fixed 10 s limit. A very large repository without fsmonitor can exceed it.
            // The snapshot then gets no git label, and the git change routes return 422. Raise it when a project needs more.
            if (!process.WaitForExit(TimeSpan.FromSeconds(10)))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }
            return process.ExitCode == 0 ? output.Result : null;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }
    }
}
