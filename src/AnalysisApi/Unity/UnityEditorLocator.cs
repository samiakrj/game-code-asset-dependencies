using System.Text.Json;
using Microsoft.Extensions.Options;

namespace AnalysisApi.Unity;

public sealed class UnityAnalysisOptions
{
    /// <summary>Search the default and secondary Unity Hub installation folders.</summary>
    public bool UseUnityHubLocations { get; set; } = true;

    /// <summary>Additional search folders. Each folder contains one subfolder for each Editor version.</summary>
    public string[] EditorSearchDirectories { get; set; } = [];
}

/// <summary>Finds installed Unity Editor versions and executable paths.</summary>
public sealed class UnityEditorLocator(IOptions<UnityAnalysisOptions> options)
{
    public IReadOnlyList<UnityEditorInstallation> FindInstalledEditors() => GetSearchDirectories()
        .Where(Directory.Exists)
        .SelectMany(Directory.EnumerateDirectories)
        .Select(versionDirectory => (Version: Path.GetFileName(versionDirectory), ExecutablePath: FindEditorExecutable(versionDirectory)))
        .Where(editor => editor.ExecutablePath is not null)
        .Select(editor => new UnityEditorInstallation(editor.Version, editor.ExecutablePath!))
        .DistinctBy(editor => editor.ExecutablePath, OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
        .OrderBy(editor => editor.Version, StringComparer.Ordinal)
        .ToArray();

    public UnityEditorInstallation? FindEditor(string unityVersion) =>
        FindInstalledEditors().FirstOrDefault(editor => editor.Version == unityVersion);

    private IEnumerable<string> GetSearchDirectories() => options.Value.UseUnityHubLocations
        ? options.Value.EditorSearchDirectories.Concat(GetUnityHubEditorDirectories())
        : options.Value.EditorSearchDirectories;

    // Unity Hub installs each version in <root>/<version>; Hub preferences can add a secondary root.
    private static IEnumerable<string> GetUnityHubEditorDirectories()
    {
        var homeDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string hubSettingsDirectory;
        if (OperatingSystem.IsWindows())
        {
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Unity", "Hub", "Editor");
            hubSettingsDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UnityHub");
        }
        else if (OperatingSystem.IsMacOS())
        {
            yield return "/Applications/Unity/Hub/Editor";
            hubSettingsDirectory = Path.Combine(homeDirectory, "Library", "Application Support", "UnityHub");
        }
        else
        {
            yield return Path.Combine(homeDirectory, "Unity", "Hub", "Editor");
            hubSettingsDirectory = Path.Combine(homeDirectory, ".config", "UnityHub");
        }
        if (ReadSecondaryInstallDirectory(Path.Combine(hubSettingsDirectory, "secondaryInstallPath.json")) is { } secondaryDirectory)
            yield return secondaryDirectory;
    }

    private static string? ReadSecondaryInstallDirectory(string settingsFilePath)
    {
        try
        {
            return File.Exists(settingsFilePath) && JsonSerializer.Deserialize<string>(File.ReadAllText(settingsFilePath)) is { Length: > 0 } directory
                ? directory : null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? FindEditorExecutable(string versionDirectory) => new[]
    {
        Path.Combine(versionDirectory, "Editor", "Unity.exe"),
        Path.Combine(versionDirectory, "Unity.app", "Contents", "MacOS", "Unity"),
        Path.Combine(versionDirectory, "Editor", "Unity")
    }.FirstOrDefault(File.Exists);
}
