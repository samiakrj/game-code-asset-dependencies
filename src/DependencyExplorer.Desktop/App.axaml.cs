using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace DependencyExplorer.Desktop;

public sealed partial class App : Application
{
    private readonly HttpClient? _http;
    private readonly string? _projectPath;

    /// <summary>For the XAML loader and previewer only.</summary>
    public App() { }

    /// <param name="http">A client for the Analysis API. The caller owns it.</param>
    /// <param name="projectPath">A project to open at start. Null opens none.</param>
    public App(HttpClient http, string? projectPath = null)
    {
        _http = http;
        _projectPath = projectPath;
    }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && _http is not null)
        {
            var window = new MainWindow(_http);
            if (_projectPath is not null) window.ViewModel.ProjectPath = _projectPath;
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
