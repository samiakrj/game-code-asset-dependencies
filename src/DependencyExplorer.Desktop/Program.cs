using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using FluentAvalonia.Styling;
using DependencyExplorer.Desktop.Services;

namespace DependencyExplorer.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        using var api = ApiHost.Start();
        return AppBuilder.Configure(() => new App(api.Http))
            .UsePlatformDetect().LogToTrace().StartWithClassicDesktopLifetime(args);
    }
}

public sealed class App(HttpClient http) : Application
{
    public override void Initialize() => Styles.Add(new FluentAvaloniaTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow(http);
        base.OnFrameworkInitializationCompleted();
    }
}
