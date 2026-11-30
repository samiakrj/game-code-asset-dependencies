using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.VisualTree;
using DependencyExplorer.Core;
using DependencyExplorer.Core.ViewModels;
using DependencyExplorer.Desktop.Services;
using FluentAvalonia.UI.Controls;

namespace DependencyExplorer.Desktop;

/// <summary>The main window. <see cref="MainViewModel"/> holds the state and the workflow. This class only connects the
/// view model to the controls that cannot bind: the graph renderer, the commit box keys, and the node context menu.</summary>
public sealed partial class MainWindow : Window
{
    private const string RepositoryUrl = "https://github.com/samiakrj/game-code-asset-dependencies/";

    /// <summary>Converts a notice severity to the matching info bar severity. Both enums use the same names.</summary>
    public static readonly IValueConverter SeverityConverter =
        new FuncValueConverter<NoticeSeverity, FAInfoBarSeverity>(severity => Enum.Parse<FAInfoBarSeverity>(severity.ToString()));

    /// <summary>Shows the folder name of a project path.</summary>
    public static readonly IValueConverter FolderNameConverter =
        new FuncValueConverter<string, string>(path => Path.GetFileName(path?.TrimEnd('\\', '/')) ?? "");

    // A side pane narrower than this collapses to its tab.
    private const double MinPaneWidth = 200;

    private readonly WindowDialogs _dialogs;
    private readonly SettingsStore _store;
    private readonly AppSettings _settings;
    // The width that each side pane opens at, by workspace column.
    private readonly double[] _paneWidths = new double[3];
    private string _theme = "Default";

    /// <summary>For the XAML previewer only.</summary>
    public MainWindow() : this(new HttpClient(), new SettingsStore(null)) { }

    /// <param name="http">A client for the Analysis API. The caller owns it.</param>
    /// <param name="store">Restores the theme, window, panes, and recent projects, and saves them on close.</param>
    public MainWindow(HttpClient http, SettingsStore store)
    {
        InitializeComponent();
        _dialogs = new WindowDialogs(this);
        ViewModel = new MainViewModel(http, _dialogs);
        DataContext = ViewModel;
        _store = store;
        _settings = store.Load();
        RestoreSettings();

        ViewModel.PropertyChanged += async (_, args) =>
        {
            // A closed bar keeps its border and shadow, so close the popup too.
            if (args.PropertyName == nameof(MainViewModel.Notice)) NoticePopup.IsOpen = NoticeBar.IsOpen = ViewModel.Notice is not null;
            else if (args.PropertyName == nameof(MainViewModel.GraphView)) await Renderer.LoadGraphAsync(ViewModel.GraphView);
        };
        Renderer.NodeSelected += id => _ = ViewModel.SelectNodeAsync(id);
        Renderer.EdgeSelected += ViewModel.ShowEdge;
        Renderer.Failed += message => ViewModel.ViewStatus = message;
        Renderer.KeyPressed += OnRendererKey;
        _ = Renderer.SetThemeAsync(RendererTheme);
        ActualThemeVariantChanged += (_, _) => _ = Renderer.SetThemeAsync(RendererTheme);
        ScalingChanged += (_, _) => Renderer.SetScale(RenderScaling);

        // Browsing the open list sends no request. The selected commit applies when the list closes.
        CommitBox.SelectionChanged += async (_, _) =>
        {
            if (!CommitBox.IsDropDownOpen) await ViewModel.GitChanges.ApplySelectedCommitAsync(CommitBox.SelectedItem as string);
        };
        // A typed revision differs from the selected item. Enter applies it.
        CommitBox.DropDownClosed += async (_, _) =>
        {
            if (CommitBox.SelectedItem is string item && item == CommitBox.Text) await ViewModel.GitChanges.ApplySelectedCommitAsync(item);
        };
        CommitBox.AddHandler(KeyDownEvent, OnCommitKeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnRightPress, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnHistoryButton, RoutingStrategies.Tunnel);
        Closing += (_, _) => SaveSettings();
        Closed += (_, _) => ViewModel.Close();
    }

    public MainViewModel ViewModel { get; }

    private string RendererTheme => ActualThemeVariant == ThemeVariant.Dark ? "dark" : "light";

    protected override void OnKeyDown(KeyEventArgs args)
    {
        base.OnKeyDown(args);
        if (args is { Handled: false, Key: Key.B, KeyModifiers: KeyModifiers.Control | KeyModifiers.Alt })
        {
            ToggleInspector();
            args.Handled = true;
        }
        if (args.Handled || args.KeyModifiers != KeyModifiers.Control) return;
        args.Handled = true;
        switch (args.Key)
        {
            case Key.D1 or Key.D2 or Key.D3 when ViewModel.IsIdle: ViewModel.ModeIndex = args.Key - Key.D1; break;
            case Key.D0: _ = Renderer.FitAsync(); break;
            case Key.F: FocusSearch(); break;
            case Key.B: ToggleExplorer(); break;
            default: args.Handled = false; break;
        }
    }

    private void RestoreSettings()
    {
        ApplyTheme(_settings.Theme);
        foreach (var path in _settings.RecentProjects) ViewModel.RecentProjects.Add(path);
        if (_settings.WindowWidth > 0 && _settings.WindowHeight > 0) (Width, Height) = (_settings.WindowWidth, _settings.WindowHeight);
        else FitToScreen();
        if (_settings.WindowMaximized) WindowState = WindowState.Maximized;
        _paneWidths[0] = Math.Max(MinPaneWidth, _settings.ExplorerWidth);
        _paneWidths[2] = Math.Max(MinPaneWidth, _settings.InspectorWidth);
        ShowPane(0, ExplorerPane, ExplorerTab, _settings.ExplorerOpen);
        ShowPane(2, InspectorPane, InspectorTab, _settings.InspectorOpen);
    }

    // A failed save must not stop the window from closing.
    private void SaveSettings()
    {
        var normal = WindowState == WindowState.Normal;
        try
        {
            _store.Save(_settings with
            {
                Theme = _theme,
                RecentProjects = [.. ViewModel.RecentProjects],
                WindowWidth = normal ? ClientSize.Width : _settings.WindowWidth,
                WindowHeight = normal ? ClientSize.Height : _settings.WindowHeight,
                WindowMaximized = WindowState == WindowState.Maximized,
                ExplorerWidth = PaneWidth(0, ExplorerPane),
                InspectorWidth = PaneWidth(2, InspectorPane),
                ExplorerOpen = ExplorerPane.IsVisible,
                InspectorOpen = InspectorPane.IsVisible
            });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine("Cannot save the settings: " + error.Message);
        }
    }

    // The graph web view keeps the keyboard focus, so the window does not see its keys. Run the same shortcuts here.
    private void OnRendererKey(Key key, KeyModifiers modifiers)
    {
        // Windows keeps the keyboard focus in the web view. Give it back to the window, so a shortcut can focus a control.
        if (OperatingSystem.IsWindows() && TryGetPlatformHandle() is { } handle) SetFocus(handle.Handle);
        var args = new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = key, KeyModifiers = modifiers };
        foreach (var binding in KeyBindings)
        {
            if (binding.Gesture?.Matches(args) != true) continue;
            if (binding.Command?.CanExecute(binding.CommandParameter) == true) binding.Command.Execute(binding.CommandParameter);
            return;
        }
        OnKeyDown(args);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr window);

    // A size that fits small laptop screens and does not fill large ones.
    private void FitToScreen()
    {
        if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is not { } screen) return;
        var area = screen.WorkingArea.Size.ToSize(screen.Scaling);
        Width = Math.Min(1440, area.Width * 0.9);
        Height = Math.Min(900, area.Height * 0.9);
    }

    private void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    // The text box keeps the focus, so the arrow keys move the selection in the list here.
    private async void OnCommitKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key is Key.Down or Key.Up && CommitBox.ItemCount > 0)
        {
            args.Handled = true;
            CommitBox.IsDropDownOpen = true;
            CommitBox.SelectedIndex = Math.Clamp(CommitBox.SelectedIndex + (args.Key == Key.Down ? 1 : -1), 0, CommitBox.ItemCount - 1);
            return;
        }
        if (args.Key != Key.Enter) return;
        args.Handled = true;  // Otherwise the combo box opens the list again.
        await ViewModel.GitChanges.ApplyRevisionAsync(CommitBox.Text);
    }

    // The mouse back and forward buttons step through the selected nodes, as in a browser. The graph sends its own as keys.
    private void OnHistoryButton(object? sender, PointerPressedEventArgs args)
    {
        var command = args.GetCurrentPoint(this).Properties.PointerUpdateKind switch
        {
            PointerUpdateKind.XButton1Pressed => ViewModel.GoBackCommand,
            PointerUpdateKind.XButton2Pressed => ViewModel.GoForwardCommand,
            _ => null
        };
        if (command is null) return;
        args.Handled = true;
        if (command.CanExecute(null)) command.Execute(null);
    }

    // Opens the node menu on a right click in any node list. An item of the Changes list has no node, so it opens no menu.
    // FluentAvalonia 3.1 has no ContextMenu theme, so a ContextMenu shows empty. Its menu flyout replaces it.
    private void OnRightPress(object? sender, PointerPressedEventArgs args)
    {
        if (!args.GetCurrentPoint(this).Properties.IsRightButtonPressed
            || (args.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { DataContext: NodeInfo node } item)
            return;
        args.Handled = true;
        FAMenuFlyoutItem Item(string text, Action action)
        {
            var menuItem = new FAMenuFlyoutItem { Text = text };
            menuItem.Click += (_, _) => action();
            return menuItem;
        }
        new FAMenuFlyout
        {
            Items =
            {
                Item("Open file", () => RunFileAction(node.Path, FileService.Open)),
                Item("Show in folder", () => RunFileAction(node.Path, FileService.ShowInFolder)),
                new FAMenuFlyoutSeparator(),
                Item("Copy name", () => CopyAsync(node.Name)),
                Item("Copy path", () => CopyAsync(FileService.GetFilePath(node.Path))),
                Item("Copy ID", () => CopyAsync(node.Id))
            }
        }.ShowAt(item, showAtPointer: true);
    }

    private async void CopyAsync(string text)
    {
        if (Clipboard is not { } clipboard) return;
        try { await clipboard.SetTextAsync(text); }
        catch (Exception error) { ShowError("Copy failed", error.Message); }
    }

    private void OnOpenDiagnosticFile(object? sender, RoutedEventArgs args) =>
        RunFileAction(((sender as Control)?.DataContext as DiagnosticItem)?.CodeFilePath, FileService.Open);

    private void RunFileAction(string? filePath, Action<string, string> action)
    {
        if (filePath is null) return;
        try { action(ViewModel.ProjectPath, filePath); }
        catch (Exception error) { ShowError("Cannot open the file", error.Message); }
    }

    private void ShowError(string title, string message) => ViewModel.Notice = new Notice(NoticeSeverity.Error, title, message);

    private void OnPackagesOpening(object? sender, EventArgs args) => PackageList.ItemsSource = ViewModel.Explorer.CreatePackageToggles();
    private void OnNoticeClosed(FAInfoBar sender, FAInfoBarClosedEventArgs args) => ViewModel.Notice = null;
    // A request can replace the graphs, so the mode stays fixed until it ends.
    private void OnShowMode(object? sender, RoutedEventArgs args)
    {
        if (ViewModel.IsIdle) ViewModel.ModeIndex = int.Parse((string)((MenuItem)sender!).Tag!);
    }
    private void OnFind(object? sender, RoutedEventArgs args) => FocusSearch();
    private void OnToggleExplorer(object? sender, RoutedEventArgs args) => ToggleExplorer();
    private void OnToggleInspector(object? sender, RoutedEventArgs args) => ToggleInspector();
    private void ToggleExplorer() => ShowPane(0, ExplorerPane, ExplorerTab, !ExplorerPane.IsVisible);
    private void ToggleInspector() => ShowPane(2, InspectorPane, InspectorTab, !InspectorPane.IsVisible);

    // Collapses a pane dragged below its minimum, and opens a collapsed pane dragged wide enough.
    private void OnSplitterDragCompleted(object? sender, VectorEventArgs args)
    {
        foreach (var (column, pane, tab) in new[] { (0, ExplorerPane, ExplorerTab), (2, InspectorPane, InspectorTab) })
        {
            // Also applied when the state does not change: a collapsed pane dragged a little must snap back to its tab.
            var width = Workspace.ColumnDefinitions[column].ActualWidth;
            var open = width >= MinPaneWidth;
            if (open && !pane.IsVisible) _paneWidths[column] = width;
            ShowPane(column, pane, tab, open);
        }
    }

    // An open pane gets its last width. A collapsed pane is as wide as its tab.
    private void ShowPane(int column, Control pane, Control tab, bool open)
    {
        _paneWidths[column] = PaneWidth(column, pane);
        pane.IsVisible = open;
        tab.IsVisible = !open;
        Workspace.ColumnDefinitions[column].Width = open ? new GridLength(_paneWidths[column]) : GridLength.Auto;
    }

    // The width of an open pane, or the width that a collapsed pane opens at.
    private double PaneWidth(int column, Control pane)
    {
        var width = Workspace.ColumnDefinitions[column].ActualWidth;
        return pane.IsVisible && width >= MinPaneWidth ? width : _paneWidths[column];
    }
    private void OnFit(object? sender, RoutedEventArgs args) => _ = Renderer.FitAsync();
    private void OnExit(object? sender, RoutedEventArgs args) => Close();

    private void OnTheme(object? sender, RoutedEventArgs args) => ApplyTheme((sender as MenuItem)?.Tag as string);

    private void ApplyTheme(string? theme)
    {
        _theme = theme is "Light" or "Dark" ? theme : "Default";
        Application.Current!.RequestedThemeVariant = _theme switch { "Light" => ThemeVariant.Light, "Dark" => ThemeVariant.Dark, _ => ThemeVariant.Default };
        foreach (var item in ThemeMenu.Items.OfType<MenuItem>()) item.IsChecked = (string?)item.Tag == _theme;
    }

    private void OnAbout(object? sender, RoutedEventArgs args) => _ = _dialogs.ShowAboutAsync(RepositoryUrl);
    private void OnCheckForUpdates(object? sender, RoutedEventArgs args) =>
        _ = Updater.CheckAsync(RepositoryUrl, _dialogs, notice => ViewModel.Notice = notice, SaveSettings);

    private void OnOpenLink(object? sender, RoutedEventArgs args) =>
        Process.Start(new ProcessStartInfo(RepositoryUrl + (sender as MenuItem)?.Tag) { UseShellExecute = true })?.Dispose();
}
