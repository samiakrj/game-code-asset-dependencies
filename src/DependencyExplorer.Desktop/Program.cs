using Avalonia;
using DependencyExplorer.Core;
using DependencyExplorer.Desktop.Services;
using Velopack;

namespace DependencyExplorer.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // The installer and the updater start the app with special arguments. Velopack handles them and can exit here.
        VelopackApp.Build().Run();
        using var api = ApiHost.Start();
        return BuildAvaloniaApp(api.Http, args.FirstOrDefault(), new SettingsStore(SettingsStore.DefaultPath))
            .StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Configures the application. The smoke check uses the same configuration.</summary>
    /// <param name="projectPath">A project to open at start, from the command line. Null opens none.</param>
    /// <param name="settings">Where the settings persist. Null keeps them in memory, so a check does not change the user's settings.</param>
    public static AppBuilder BuildAvaloniaApp(HttpClient http, string? projectPath = null, SettingsStore? settings = null) =>
        AppBuilder.Configure(() => new App(http, projectPath, settings ?? new SettingsStore(null))).UsePlatformDetect().LogToTrace();
}
