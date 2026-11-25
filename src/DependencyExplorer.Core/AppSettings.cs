using System.Text.Json;

namespace DependencyExplorer.Core;

/// <summary>The settings that the app keeps between sessions.</summary>
public sealed record AppSettings
{
    public const int MaxRecentProjects = 10;

    /// <summary><c>Default</c> follows the system. The other values are <c>Light</c> and <c>Dark</c>.</summary>
    public string Theme { get; init; } = "Default";

    /// <summary>The project folders that the user opened, most recent first.</summary>
    public IReadOnlyList<string> RecentProjects { get; init; } = [];

    /// <summary>The window size in normal state. Zero uses a size that fits the screen.</summary>
    public double WindowWidth { get; init; }
    public double WindowHeight { get; init; }
    public bool WindowMaximized { get; init; }

    public double ExplorerWidth { get; init; } = 300;
    public double InspectorWidth { get; init; } = 420;
    public bool ExplorerOpen { get; init; } = true;
    public bool InspectorOpen { get; init; } = true;
}

/// <summary>Reads and writes <see cref="AppSettings"/> as JSON. A null path keeps the settings in memory only.</summary>
public sealed class SettingsStore(string? path)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>The settings file in the user's application data folder.</summary>
    public static string DefaultPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Refscope", "settings.json");

    /// <summary>Returns the saved settings. A missing or unreadable file gives the defaults. A damaged file is kept as <c>.bak</c>.</summary>
    /// <remarks>The window reads the settings at startup, so this method does not throw for a bad file.</remarks>
    public AppSettings Load()
    {
        if (path is null || !File.Exists(path)) return new();
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options) ?? new();
            // A JSON null gives a null list or item. Remove them.
            return settings with { RecentProjects = settings.RecentProjects?.OfType<string>().ToArray() ?? [] };
        }
        catch (JsonException)
        {
            try { File.Move(path, path + ".bak", overwrite: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            return new();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return new(); }
    }

    /// <summary>Writes a temporary file first, so a failed write does not damage the saved settings.</summary>
    public void Save(AppSettings settings)
    {
        if (path is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(settings, Options));
        File.Move(temporary, path, overwrite: true);
    }
}
