using Avalonia;
using DependencyExplorer.Desktop.Services;

namespace DependencyExplorer.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        using var api = ApiHost.Start();
        return BuildAvaloniaApp(api.Http, args.FirstOrDefault()).StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Configures the application. The smoke check uses the same configuration.</summary>
    /// <param name="projectPath">A project to open at start, from the command line. Null opens none.</param>
    public static AppBuilder BuildAvaloniaApp(HttpClient http, string? projectPath = null) =>
        AppBuilder.Configure(() => new App(http, projectPath)).UsePlatformDetect().LogToTrace();
}
