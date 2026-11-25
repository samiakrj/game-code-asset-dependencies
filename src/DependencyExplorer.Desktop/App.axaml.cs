using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using DependencyExplorer.Core;

namespace DependencyExplorer.Desktop;

public sealed partial class App : Application
{
    private readonly HttpClient? _http;
    private readonly string? _projectPath;
    private readonly SettingsStore _settings = new(null);

    /// <summary>For the XAML loader and previewer only.</summary>
    public App() { }

    /// <param name="http">A client for the Analysis API. The caller owns it.</param>
    /// <param name="projectPath">A project to open at start. Null opens none.</param>
    public App(HttpClient http, string? projectPath, SettingsStore settings)
    {
        _http = http;
        _projectPath = projectPath;
        _settings = settings;
    }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && _http is not null)
        {
            var window = new MainWindow(_http, _settings);
            if (_projectPath is not null) window.ViewModel.ProjectPath = _projectPath;
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
