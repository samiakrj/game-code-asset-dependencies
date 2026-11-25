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

    // A side pane narrower than this collapses to its tab.
    private const double MinPaneWidth = 200;
    private const double ExplorerWidth = 300, InspectorWidth = 420;

    private NodeInfo? _menuNode;

    /// <summary>For the XAML previewer only.</summary>
    public MainWindow() : this(new HttpClient()) { }

    /// <param name="http">A client for the Analysis API. The caller owns it.</param>
    public MainWindow(HttpClient http)
    {
        InitializeComponent();
        ViewModel = new MainViewModel(http, new WindowDialogs(this));
        DataContext = ViewModel;
        FitToScreen();

        ViewModel.PropertyChanged += async (_, args) =>
        {
            // A closed bar keeps its margin, so hide it too.
            if (args.PropertyName == nameof(MainViewModel.Notice)) NoticeBar.IsVisible = NoticeBar.IsOpen = ViewModel.Notice is not null;
            else if (args.PropertyName == nameof(MainViewModel.GraphView)) await Renderer.LoadGraphAsync(ViewModel.GraphView);
        };
        Renderer.NodeSelected += id => _ = ViewModel.SelectNodeAsync(id);
        Renderer.EdgeSelected += ViewModel.ShowEdge;
        Renderer.Failed += message => ViewModel.ViewStatus = message;
        _ = Renderer.SetThemeAsync(RendererTheme);
        ActualThemeVariantChanged += (_, _) => _ = Renderer.SetThemeAsync(RendererTheme);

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

    // Opens the node menu on a right click in any node list. An item of the Changes list has no node, so it opens no menu.
    private void OnRightPress(object? sender, PointerPressedEventArgs args)
    {
        if (!args.GetCurrentPoint(this).Properties.IsRightButtonPressed
            || (args.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { DataContext: NodeInfo node } item)
            return;
        args.Handled = true;
        _menuNode = node;
        new ContextMenu
        {
            ItemsSource = new Control[]
            {
                MenuItem("Open file", OnOpenFile), MenuItem("Show in folder", OnShowInFolder), new Separator(),
                MenuItem("Copy name", OnCopy, "name"), MenuItem("Copy path", OnCopy, "path"), MenuItem("Copy ID", OnCopy, "id")
            }
        }.Open(item);
    }

    private static MenuItem MenuItem(string header, EventHandler<RoutedEventArgs> click, string? tag = null)
    {
        var item = new MenuItem { Header = header, Tag = tag };
        item.Click += click;
        return item;
    }

    private void OnOpenFile(object? sender, RoutedEventArgs args) => RunFileAction(_menuNode?.Path, FileService.Open);
    private void OnShowInFolder(object? sender, RoutedEventArgs args) => RunFileAction(_menuNode?.Path, FileService.ShowInFolder);

    private void OnOpenDiagnosticFile(object? sender, RoutedEventArgs args) =>
        RunFileAction(((sender as Control)?.DataContext as DiagnosticItem)?.CodeFilePath, FileService.Open);

    private async void OnCopy(object? sender, RoutedEventArgs args)
    {
        if (_menuNode is not { } node || Clipboard is not { } clipboard) return;
        var text = (sender as MenuItem)?.Tag switch { "name" => node.Name, "path" => FileService.GetFilePath(node.Path), _ => node.Id };
        try { await clipboard.SetTextAsync(text); }
        catch (Exception error) { ShowError("Copy failed", error.Message); }
    }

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
    private void ToggleExplorer() => ShowPane(0, ExplorerPane, ExplorerTab, !ExplorerPane.IsVisible, ExplorerWidth);
    private void ToggleInspector() => ShowPane(2, InspectorPane, InspectorTab, !InspectorPane.IsVisible, InspectorWidth);

    // Collapses a pane dragged below its minimum, and opens a collapsed pane dragged wide enough.
    private void OnSplitterDragCompleted(object? sender, VectorEventArgs args)
    {
        foreach (var (column, pane, tab) in new[] { (0, ExplorerPane, ExplorerTab), (2, InspectorPane, InspectorTab) })
        {
            var width = Workspace.ColumnDefinitions[column].ActualWidth;
            if (pane.IsVisible == width < MinPaneWidth) ShowPane(column, pane, tab, !pane.IsVisible, width);
        }
    }

    // An open pane gets a fixed width. A collapsed pane is as wide as its tab.
    private void ShowPane(int column, Control pane, Control tab, bool open, double width)
    {
        pane.IsVisible = open;
        tab.IsVisible = !open;
        Workspace.ColumnDefinitions[column].Width = open ? new GridLength(width) : GridLength.Auto;
    }
    private void OnFit(object? sender, RoutedEventArgs args) => _ = Renderer.FitAsync();
    private void OnExit(object? sender, RoutedEventArgs args) => Close();

    private void OnTheme(object? sender, RoutedEventArgs args) => Application.Current!.RequestedThemeVariant =
        (sender as MenuItem)?.Tag switch { "Light" => ThemeVariant.Light, "Dark" => ThemeVariant.Dark, _ => ThemeVariant.Default };

    private void OnOpenLink(object? sender, RoutedEventArgs args) =>
        Process.Start(new ProcessStartInfo(RepositoryUrl + (sender as MenuItem)?.Tag) { UseShellExecute = true })?.Dispose();
}
