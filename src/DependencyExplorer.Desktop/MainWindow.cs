using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Platform.Storage;
using AnalysisApi.Unity;
using DependencyExplorer.Core;
using DependencyExplorer.Desktop.Renderer;
using DependencyExplorer.Desktop.Services;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;

namespace DependencyExplorer.Desktop;

public sealed class MainWindow : Window
{
    private readonly TextBox _path = new() { PlaceholderText = "Select the Unity project root" };
    private readonly Button _browse = new() { Content = "Browse…" };
    private readonly Button _analyze = new() { Content = "Analyze" };
    private readonly Button _rebuild = new() { Content = "Rebuild" };
    private readonly Button _cancel = new() { Content = "Cancel", IsEnabled = false };
    private readonly TextBlock _status = new() { Text = "Ready. Select a Unity project.", TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _mode = new() { ItemsSource = new[] { "Asset Graph", "Code Graph", "Code-Asset Graph" }, SelectedIndex = 0, MinWidth = 160 };
    private readonly ComboBox _changes = new() { ItemsSource = new[] { "All", "Uncommitted", "Commit…", "Since commit…" }, SelectedIndex = 0, MinWidth = 140 };
    // Lists the project's commit history. The user can also type a SHA or another revision and press Enter.
    private readonly ComboBox _commit = new() { IsEditable = true, PlaceholderText = "Select a commit or type a SHA", Width = 460, MaxDropDownHeight = 420, IsVisible = false,
        // A fixed item width keeps the drop-down as wide as the box. Long commit subjects end with an ellipsis.
        ItemTemplate = new FuncDataTemplate<string>((text, _) => new TextBlock
            { Text = text, Width = 420, TextTrimming = TextTrimming.CharacterEllipsis, [ToolTip.TipProperty] = text }) };
    private readonly Button _refreshChanges = new() { Content = "Refresh", IsVisible = false };
    private readonly TextBlock _changesInfo = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _search = new() { PlaceholderText = "Search name, path, type or ID" };
    private readonly TextBlock _matches = new();
    private readonly ListBox _nodes = new();
    private readonly CheckBox _showConnected = new() { Content = "Show connected nodes only" };
    private readonly Button _packages = new() { Content = "Packages" };
    private readonly StackPanel _packagesList = new();
    private readonly StackPanel _edgeDetails = new() { Spacing = 4 };
    private readonly StackPanel _diagnosticDetails = new() { Spacing = 4 };
    private readonly TabItem _diagnosticTab = new() { Header = "Diagnostics", IsVisible = false};
    private readonly HashSet<string> _hiddenPackages = new(StringComparer.OrdinalIgnoreCase) { "com.gamedev.asset-dependency-visualizer" };
    private readonly TextBlock _metadata = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _viewStatus = new() { Text = "Select a node to begin.", TextWrapping = TextWrapping.Wrap };
    private readonly CheckBox _transitive = new() { Content = "Include transitive" };
    private readonly CheckBox _impact = new() { Content = "Include impact" };
    private readonly GraphRenderer _renderer = new();
    private readonly TabControl _queries = new() { TabStripPlacement = Dock.Top, FontSize = 12 };
    private readonly TabControl _details = new();
    private readonly HttpClient _http = new() { BaseAddress = new("http://127.0.0.1:5288/"), Timeout = TimeSpan.FromMinutes(30) };
    private readonly Dictionary<GraphMode, IGraphQueryService> _graphs = [];
    private CancellationTokenSource? _analysis;
    private string? _selected;
    private string? _loadedSnapshotId;
    // Asset and code node IDs that the selected git changes match. Null shows all nodes.
    private HashSet<string>? _changedNodes;
    private int _changesVersion;
    private int _commitsVersion;
    private Dictionary<string, string> _commitShas = [];  // Commit list text to full SHA.
    private string? _commitsPath;  // The project whose history fills _commit.
    private string? _commitSha;  // The commit for Commit… and Since commit….
    private int _selectionVersion;
    private bool _closed;
    private IGraphQueryService? ActiveGraph => _graphs.GetValueOrDefault((GraphMode)_mode.SelectedIndex);
    private readonly FileService _fileService = new();

    public MainWindow()
    {
        Title = "Unity Dependency Explorer";
        Width = 1280; Height = 760; MinWidth = 1100; MinHeight = 650;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var projectRow = new Grid { ColumnDefinitions = new("*,Auto,Auto,Auto,Auto"), ColumnSpacing = 8 };
        Add(projectRow, _path, 0, 0); Add(projectRow, _browse, 0, 1);
        Add(projectRow, _analyze, 0, 2); Add(projectRow, _rebuild, 0, 3); Add(projectRow, _cancel, 0, 4);
        ToolTip.SetTip(_analyze, "Update the graphs. Reuses saved graphs when the project did not change.");
        ToolTip.SetTip(_rebuild, "Run Unity and Roslyn again for every graph.");
        var modeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        modeRow.Children.Add(_mode);
        modeRow.Children.Add(_showConnected);
        modeRow.Children.Add(_packages);
        var changesRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        changesRow.Children.Add(new TextBlock { Text = "Git changes", VerticalAlignment = VerticalAlignment.Center });
        changesRow.Children.Add(_changes);
        changesRow.Children.Add(_commit);
        changesRow.Children.Add(_refreshChanges);
        changesRow.Children.Add(_changesInfo);
        ToolTip.SetTip(_changes, "Show only the nodes whose files git reports as changed. Uses the current graphs.");
        ToolTip.SetTip(_refreshChanges, "Read the commit history and the git changes again.");
        var header = new StackPanel { Spacing = 8 };
        header.Children.Add(new TextBlock { Text = Title, FontSize = 24, FontWeight = FontWeight.SemiBold });
        header.Children.Add(new TextBlock { Text = "Unity Project" });
        header.Children.Add(projectRow); header.Children.Add(_status); header.Children.Add(modeRow);
        header.Children.Add(changesRow);
        var left = new Grid { RowDefinitions = new("Auto,Auto,*"), RowSpacing = 8 };
        Add(left, _search, 0, 0); Add(left, _matches, 1, 0); Add(left, _nodes, 2, 0);
        var fit = new Button { Content = "Fit graph" };
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        controls.Children.Add(fit); controls.Children.Add(_transitive); controls.Children.Add(_impact);
        var center = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 8 };
        Add(center, controls, 0, 0); Add(center, _renderer, 1, 0); Add(center, _viewStatus, 2, 0);

        var nodePanel = new Grid { RowDefinitions = new("Auto,*") };
        Add(nodePanel, _metadata, 0, 0);
        Add(nodePanel, _queries, 1, 0);
        _diagnosticTab.Content = new ScrollViewer { Content = _diagnosticDetails };
        _details.ItemsSource = new[] { 
            new TabItem { Header = "Node", Content = nodePanel }, 
            new TabItem { Header = "Edge", Content = new ScrollViewer {Content = _edgeDetails }},
            _diagnosticTab};
        _details.SelectedIndex = 0;

        _queries.Styles.Add(new Style(x => x.OfType<TabItem>()) { Setters = { 
            new Setter(TabItem.FontSizeProperty, 13.0),
            new Setter(TabItem.PaddingProperty, new Thickness(4, 4)),
            new Setter(TabItem.MarginProperty, new Thickness(0)) }});
        ResetPanel(_edgeDetails, "Select an edge to view its details.");

        var body = new Grid { ColumnDefinitions = new("260,*,380"), ColumnSpacing = 12 };
        Add(body, left, 0, 0); Add(body, center, 0, 1); Add(body, _details, 0, 2);
        var root = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 16, Margin = new Thickness(16) };
        Add(root, header, 0, 0); Add(root, body, 1, 0); Content = root;

        ConfigureNodeRightClick(_nodes);

        var packagesFlyout = new Flyout { Content = new ScrollViewer { MaxHeight = 480, Content = _packagesList } };
        packagesFlyout.Opening += (_, _) => RefreshPackages();
        _packages.Flyout = packagesFlyout;

        _browse.Click += async (_, _) => await BrowseAsync();
        _analyze.Click += async (_, _) => await AnalyzeAsync(rebuild: false);
        _rebuild.Click += async (_, _) => await AnalyzeAsync(rebuild: true);
        _cancel.Click += (_, _) => _analysis?.Cancel();
        _path.TextChanged += async (_, _) =>
        {
            if (_analysis is null)
            {
                _graphs.Clear(); _loadedSnapshotId = null; _changes.SelectedIndex = 0;
                _commitsPath = _commitSha = null; _commitShas = []; _commit.ItemsSource = null; _commit.Text = ""; _commitsVersion++;
                _status.Text = "Project changed. Analyze to load its graphs.";
                await ResetSelectionAsync(); RefreshNodes(); RefreshDiagnostics();
            }
        };
        _mode.SelectionChanged += async (_, _) => { await ResetSelectionAsync(); RefreshNodes(); RefreshDiagnostics(); };
        _changes.SelectionChanged += async (_, _) => await ShowChangesAsync();
        // Browsing the open list sends no request. The selected commit applies when the list closes.
        _commit.SelectionChanged += async (_, _) => { if (!_commit.IsDropDownOpen) await ApplySelectedCommitAsync(); };
        // A typed revision differs from the selected item. Enter applies it.
        _commit.DropDownClosed += async (_, _) => { if (_commit.SelectedItem as string == _commit.Text) await ApplySelectedCommitAsync(); };
        _commit.AddHandler(KeyDownEvent, async (_, args) =>
        {
            // The text box keeps the focus, so the arrow keys move the selection in the list here.
            if (args.Key is Key.Down or Key.Up && _commit.ItemCount > 0)
            {
                args.Handled = true;
                _commit.IsDropDownOpen = true;
                _commit.SelectedIndex = Math.Clamp(_commit.SelectedIndex + (args.Key == Key.Down ? 1 : -1), 0, _commit.ItemCount - 1);
                return;
            }
            if (args.Key != Key.Enter) return;
            args.Handled = true;  // Otherwise the ComboBox opens the list again.
            var text = _commit.Text?.Trim() ?? "";
            var sha = text.Length == 0 ? null : _commitShas.GetValueOrDefault(text) ?? text;
            _commit.IsDropDownOpen = false;
            if (sha == _commitSha) return;  // The selection already shows these changes.
            _commitSha = sha;
            await RefreshChangesAsync();
        }, RoutingStrategies.Tunnel);
        _refreshChanges.Click += async (_, _) => { _commitsPath = null; await ShowChangesAsync(); };
        _search.TextChanged += (_, _) => RefreshNodes();
        _showConnected.IsCheckedChanged += (_, _) => RefreshNodes();
        _nodes.SelectionChanged += async (_, _) => { if (_nodes.SelectedItem is NodeInfo node && node.Id != _selected) await SelectAsync(node.Id); };
        _transitive.IsCheckedChanged += async (_, _) => { if (_selected is { } id) await SelectAsync(id); };
        _impact.IsCheckedChanged += async (_, _) => { if (_selected is { } id) await SelectAsync(id); };
        fit.Click += async (_, _) => await _renderer.FitAsync();
        _renderer.NodeSelected += async id => await SelectAsync(id);
        _renderer.EdgeSelected += ShowEdgeDetails;
        _renderer.Failed += message => _viewStatus.Text = message;
        Closed += (_, _) => { _closed = true; _selectionVersion++; _analysis?.Cancel(); _http.Dispose(); };
    }

    private async Task BrowseAsync()
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new() { Title = "Choose Unity project root", AllowMultiple = false });
            if (folders.Count == 0) return;
            _path.Text = UnityProjectValidator.Validate(folders[0].TryGetLocalPath());
            await LoadSavedGraphsAsync(_path.Text);
        }
        catch (Exception error) { _status.Text = error.Message; }
    }

    // Shows the published graphs at once, so the user does not wait for an analysis to explore them.
    private async Task LoadSavedGraphsAsync(string path)
    {
        if (_analysis is not null) return;
        try
        {
            _analysis = new CancellationTokenSource();
            SetBusy(true);
            _status.Text = "Reading saved graphs…";
            var api = new AnalysisApiClient(_http);
            var info = await api.GetProjectInfoAsync(path, _analysis.Token);
            if (info.Snapshot is not { } snapshot || info.AssetGraph is null || info.CodeGraph is null || info.CodeAssetEdges is null)
            {
                _status.Text = "No saved graphs. Analyze to create them. Save Unity changes before continuing.";
                return;
            }
            var counts = await LoadGraphsAsync(api, path, snapshot.Id, _analysis.Token);
            if (_closed) return;
            _status.Text = $"Loaded saved graphs{DescribeSnapshot(snapshot)}: {counts}. " + info.Changes switch
            {
                ProjectChanges.None => "They are current.",
                ProjectChanges.Code => "C# files changed. Analyze updates the code graph without Unity.",
                _ => "The project changed. Analyze to update the graphs."
            };
        }
        catch (OperationCanceledException) { _status.Text = "Loading cancelled."; }
        catch (HttpRequestException error) { _status.Text = $"Could not read saved graphs: {error.Message} Ensure AnalysisApi is running at http://127.0.0.1:5288."; }
        catch (Exception error) { _status.Text = "Could not read saved graphs: " + error.Message; }
        finally { _analysis?.Dispose(); _analysis = null; if (!_closed) SetBusy(false); }
    }

    private static string DescribeSnapshot(GraphSnapshot snapshot)
    {
        var git = snapshot.Git is { } state
            ? $", commit {state.Commit[..8]}{(state.IsDirty ? " with uncommitted changes" : "")}" : "";
        return $" ({snapshot.CreatedUtc.ToLocalTime():g}{git})";
    }

    private async Task<string> LoadGraphsAsync(AnalysisApiClient api, string path, string snapshotId, CancellationToken token)
    {
        // Download the set that snapshotId names. A publication by another client must not mix sets or change the IDs.
        var assets = await api.GetAssetGraphAsync(path, token, snapshotId);
        var code = await api.GetCodeGraphAsync(path, token, snapshotId);
        var codeAsset = await api.GetCodeAssetEdgesAsync(path, token, snapshotId);
        var loaded = await Task.Run(() => GraphQueryService.BuildAll(assets, code, codeAsset), token);
        token.ThrowIfCancellationRequested();
        if (_closed) return "";
        await ResetSelectionAsync();
        _graphs[GraphMode.Asset] = loaded.Asset;
        _graphs[GraphMode.Code] = loaded.Code;
        _graphs[GraphMode.CodeAsset] = loaded.CodeAsset;
        _loadedSnapshotId = snapshotId;
        // The matched IDs belong to the replaced graphs.
        _changes.SelectedIndex = 0;
        RefreshNodes();
        RefreshDiagnostics();
        return $"{loaded.Asset.Nodes.Count:N0} assets, {loaded.Code.Nodes.Count:N0} code nodes, " +
            $"{loaded.CodeAsset.Relationships.Count:N0} Code-Asset relationships";
    }

    private async Task AnalyzeAsync(bool rebuild)
    {
        if (_analysis is not null) return;
        try
        {
            var path = UnityProjectValidator.Validate(_path.Text);
            _analysis = new CancellationTokenSource();
            SetBusy(true);
            _status.Text = "Checking for the Unity exporter package…";
            var api = new AnalysisApiClient(_http);
            var token = _analysis.Token;
            var info = await api.GetProjectInfoAsync(path, token);
            token.ThrowIfCancellationRequested();
            if (!info.IsExporterPackageInstalled && !await ConfirmExporterInstallationAsync())
            {
                _status.Text = "Analysis cancelled. The required Unity exporter package was not installed.";
                return;
            }
            token.ThrowIfCancellationRequested();
            _status.Text = rebuild
                ? "Rebuilding… Unity import and extraction may take several minutes."
                : "Analyzing… Unchanged graphs are reused. Unity runs only when assets, settings, or the C# file list changed.";
            var result = await api.AnalyzeAsync(path, token, rebuild);
            // Keep the loaded graphs and the selection when the API reused the published set.
            if (result.SnapshotId == _loadedSnapshotId)
            {
                _status.Text = $"The graphs are current. Checked in {result.DurationSeconds:N1} s.";
                return;
            }
            _status.Text = "Extraction completed. Loading graph engines…";
            var counts = await LoadGraphsAsync(api, path, result.SnapshotId, _analysis.Token);
            if (_closed) return;
            var reused = result.ReusedGraphs.Count > 0 ? $" Reused: {string.Join(", ", result.ReusedGraphs)}." : "";
            _status.Text = $"Analysis completed in {result.DurationSeconds:N1} s: {counts}.{reused} Select or search for a node to explore.";
        }
        catch (OperationCanceledException) { _status.Text = "Analysis cancelled or timed out. No new graph is displayed."; }
        catch (HttpRequestException error) when (error.StatusCode == System.Net.HttpStatusCode.Conflict &&
            error.Message == "Analysis API (409): Close this project's Editor and retry. The API will install its exporter automatically before launching Unity.")
        {
            _status.Text = "Analysis paused. Close Unity before trying again.";
            if (!_closed) await ShowCloseUnityDialogAsync();
        }
        catch (HttpRequestException error) { _status.Text = $"Analysis failed: {error.Message} Ensure AnalysisApi is running at http://127.0.0.1:5288."; }
        catch (Exception error) { _status.Text = "Analysis failed: " + error.Message; }
        finally { _analysis?.Dispose(); _analysis = null; if (!_closed) SetBusy(false); }
    }

    private Task ShowCloseUnityDialogAsync()
    {
        var ok = new Button { Content = "OK", IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
        var dialog = new Window
        {
            Title = "Unity must be closed",
            Width = 440,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 16,
                Children =
                {
                    new TextBlock
                    {
                        Text = "Please save your work, close the Unity Editor, then click Analyze again.",
                        TextWrapping = TextWrapping.Wrap
                    },
                    ok
                }
            }
        };
        ok.Click += (_, _) => dialog.Close();
        dialog.Opened += (_, _) => ok.Focus();
        return dialog.ShowDialog(this);
    }

    private Task<bool> ConfirmExporterInstallationAsync()
    {
        var install = new Button { Content = "Install package" };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var dialog = new Window
        {
            Title = "Required Unity package is missing",
            Width = 440,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 16,
                Children =
                {
                    new TextBlock
                    {
                        Text = "The Unity Dependency Explorer needs com.gamedev.asset-dependency-visualizer " +
                            "to analyze this project. Would you like to install it?",
                        TextWrapping = TextWrapping.Wrap
                    },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { install, cancel }
                    }
                }
            }
        };
        install.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        dialog.Opened += (_, _) => cancel.Focus();
        return dialog.ShowDialog<bool>(this);
    }

    private void SetBusy(bool busy)
    {
        // A finished analysis loads new graphs and sets Git changes to All.
        _analyze.IsEnabled = _rebuild.IsEnabled = _browse.IsEnabled = _path.IsEnabled = _mode.IsEnabled =
            _changes.IsEnabled = _commit.IsEnabled = _refreshChanges.IsEnabled = !busy;
        _cancel.IsEnabled = busy;
    }

    private void RefreshNodes()
    {
        var term = _search.Text?.Trim() ?? "";
        var graph = ActiveGraph;

        var matches = (ActiveGraph?.Nodes ?? [])
            .Where(n =>
                $"{n.Name} {n.Path} {n.Kind} {n.Id} {n.QualifiedName}".Contains(term, StringComparison.OrdinalIgnoreCase))
            .Where(n =>
                _showConnected.IsChecked != true || graph!.NodesWithConnections.Contains(n.Id))
            .Where(n => _changedNodes is null || _changedNodes.Contains(n.Id))
            .Where(IsPackageVisible).ToArray();
        _nodes.ItemsSource = matches.Take(500).ToArray();
        _matches.Text = $"{matches.Length:N0} matches · showing {Math.Min(matches.Length, 500):N0}";
    }

    private static string? GetPackageName(string path)
    {
        const string prefix = "Packages/";

        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return null;

        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);

        return parts.Length >= 2 ? parts[1] : null;
    }

    private void RefreshPackages()
    {
        _packagesList.Children.Clear();
        var packages = (ActiveGraph?.Nodes ?? []).Select(node => GetPackageName(node.Path)).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase);
        foreach (var package in packages)
        {
            var checkBox = new CheckBox { Content = package, IsChecked = !_hiddenPackages.Contains(package) };
            checkBox.IsCheckedChanged += (_, _) =>
            {
                if (checkBox.IsChecked == true) _hiddenPackages.Remove(package);
                else _hiddenPackages.Add(package);
                RefreshNodes();
            };
            _packagesList.Children.Add(checkBox);
        }
    }

    private bool IsPackageVisible(NodeInfo node)
    {
        var package = GetPackageName(node.Path);
        return package is null || !_hiddenPackages.Contains(package);
    }

    private async Task ShowChangesAsync()
    {
        _commitsVersion++;  // A history request from an earlier selection must not change this view.
        var needsCommit = _changes.SelectedIndex >= 2;
        _commit.IsVisible = needsCommit;
        _refreshChanges.IsVisible = _changes.SelectedIndex != 0;
        await RefreshChangesAsync();
        if (!needsCommit) return;
        await LoadCommitsAsync();
        // Show the history at once when no commit is selected yet.
        if (_commitSha is null && _commitShas.Count > 0 && _changes.SelectedIndex >= 2) _commit.IsDropDownOpen = true;
    }

    private async Task ApplySelectedCommitAsync()
    {
        // A new commit list selects the shown commit again. Do not read the same changes again.
        if (_commit.SelectedItem is not string item || _commitShas[item] == _commitSha) return;
        _commitSha = _commitShas[item];
        await RefreshChangesAsync();
    }

    private async Task LoadCommitsAsync()
    {
        var path = _path.Text ?? "";
        if (_commitsPath == path) return;
        var version = _commitsVersion;
        bool IsCurrent() => !_closed && version == _commitsVersion && _changes.SelectedIndex >= 2;
        try
        {
            var commits = await new AnalysisApiClient(_http).GetCommitsAsync(path, CancellationToken.None);
            if (!IsCurrent()) return;
            var shas = new Dictionary<string, string>();
            foreach (var commit in commits)
                shas.TryAdd($"{commit.Sha[..8]}  {commit.Subject}  ·  {commit.Author}, {commit.Date.LocalDateTime:yyyy-MM-dd HH:mm}", commit.Sha);
            _commitShas = shas;
            _commit.ItemsSource = shas.Keys.ToArray();
            _commitsPath = path;
            // A new list clears the selection. Show the selected commit again.
            if (shas.FirstOrDefault(pair => pair.Value == _commitSha).Key is { } selected) _commit.SelectedItem = selected;
            if (commits.Count == 0) _changesInfo.Text = "The project folder has no commits. Type a revision and press Enter.";
        }
        // Catch a stale error too. An exception from this async-void path stops the app.
        catch (Exception error) { if (IsCurrent()) _changesInfo.Text = "Could not read the commit history: " + error.Message; }
    }

    private async Task RefreshChangesAsync()
    {
        var version = ++_changesVersion;
        var source = _changes.SelectedIndex switch
        {
            1 => "uncommitted",
            2 when _commitSha is not null => "commit:" + _commitSha,
            3 when _commitSha is not null => "since:" + _commitSha,
            _ => null
        };
        _changedNodes = null;
        ToolTip.SetTip(_changesInfo, null);
        _changesInfo.Text = _changes.SelectedIndex >= 2 && source is null ? "Select a commit, or type a SHA and press Enter." : "";
        if (source is not null)
        {
            try
            {
                _changesInfo.Text = "Reading git changes…";
                // Match the graph set on screen, not a set that another client published later.
                var changes = await new AnalysisApiClient(_http).GetChangesAsync(_path.Text ?? "", source, CancellationToken.None,
                    _loadedSnapshotId);
                if (_closed || version != _changesVersion) return;
                _changedNodes = changes.AssetNodes.Concat(changes.CodeNodes).ToHashSet(StringComparer.Ordinal);
                var scope = _changes.SelectedIndex switch { 2 => $"In {changes.Commit?[..8]}: ", 3 => $"Since {changes.Commit?[..8]}: ", _ => "" };
                // Each mode lists only its own nodes, so give the asset and code counts apart.
                static string Count(int count, string noun) => $"{count:N0} {noun}{(count == 1 ? "" : "s")}";
                _changesInfo.Text = $"{scope}{Count(changes.Paths.Count, "changed file")}: {Count(changes.AssetNodes.Count, "asset")}, " +
                    $"{Count(changes.CodeNodes.Count, "code type")}. {changes.UnmatchedPaths.Count:N0} " +
                    $"{(changes.UnmatchedPaths.Count == 1 ? "file matches" : "files match")} no node.";
                if (changes.UnmatchedPaths.Count > 0)
                    ToolTip.SetTip(_changesInfo, "Files that match no node:\n" + string.Join("\n", changes.UnmatchedPaths.Take(40)));
            }
            catch (Exception error)
            {
                if (_closed || version != _changesVersion) return;
                _changedNodes = [];
                _changesInfo.Text = "Could not read git changes: " + error.Message;
            }
        }
        RefreshNodes();
        // Only the canvas marks change, so keep the open query tab.
        if (_selected is { } id) await SelectAsync(id, keepQueryTab: true);
    }

    private async Task ResetSelectionAsync()
    {
        _selectionVersion++; _selected = null; _nodes.SelectedItem = null;
        _metadata.Text = ""; _queries.ItemsSource = null;
        ResetPanel(_edgeDetails, "Select an edge to view its details."); _details.SelectedIndex = 0;
        _viewStatus.Text = "Select or search for a node. No full-project graph is rendered.";
        await _renderer.LoadGraphAsync(GraphViewModel.Empty);
    }

    private async Task SelectAsync(string id, bool keepQueryTab = false)
    {
        var graph = ActiveGraph;
        if (graph is null) return;
        if (!keepQueryTab) _details.SelectedIndex = 0;  // A git-changes refresh keeps the open details tab.
        _selected = id;
        _nodes.SelectedItem = _nodes.Items.Cast<NodeInfo>().FirstOrDefault(node => node.Id == id);
        var version = ++_selectionVersion;
        var transitive = _transitive.IsChecked == true; var impact = _impact.IsChecked == true;
        try
        {
            _viewStatus.Text = "Querying selected node…";
            var selection = await Task.Run(() => graph.Select(id, transitive, impact));
            if (_closed || version != _selectionVersion) return;
            var node = selection.Node;
            _metadata.Text = $"{node.Name}\nType: {node.Kind}\nPath: {node.Path}\nID: {node.Id}\n{node.QualifiedName}";
            var queryTab = keepQueryTab ? Math.Max(0, _queries.SelectedIndex) : 0;
            _queries.ItemsSource = new[] {
                QueryTab("Dependencies", selection.Dependencies), QueryTab("Dependents", selection.Dependents),
                QueryTab("Transitive", selection.TransitiveDependencies), QueryTab("Impact", selection.ImpactSet) };
            _queries.SelectedIndex = queryTab;
            var view = selection.View;
            if (_changedNodes is { } changed)
                view = view with { Nodes = view.Nodes.Select(n => n with { Changed = changed.Contains(n.Id) }).ToArray() };
            _viewStatus.Text = $"{view.Nodes.Count} nodes · {view.Edges.Count} edges. Omitted: {view.OmittedNodes} related nodes, {view.OmittedEdges} edges between visible nodes. Limits: 60 / 180.";
            await _renderer.LoadGraphAsync(view);
        }
        catch (Exception error) { if (version == _selectionVersion) _viewStatus.Text = "Query failed: " + error.Message; }
    }

    private TabItem QueryTab(string title, IReadOnlyList<NodeInfo> nodes)
    {
        var list = new ListBox { ItemsSource = nodes };
        ConfigureNodeRightClick(list);
        list.SelectionChanged += async (_, _) => { if (list.SelectedItem is NodeInfo node) await SelectAsync(node.Id); };
        return new TabItem { Header = $"{title} ({nodes.Count})", Content = list };
    }

    private static void Add(Grid grid, Control control, int row, int column)
    { Grid.SetRow(control, row); Grid.SetColumn(control, column); grid.Children.Add(control); }

    private void AddDetail(StackPanel panel, string label, object? value)
    {
        if (value is null || string.IsNullOrWhiteSpace(value.ToString())) return;
        panel.Children.Add(new TextBlock
        {
            Text = $"{label}: {value}",
            TextWrapping = TextWrapping.Wrap
        });
    }

    private void ShowEdgeDetails(ViewEdge edge)
    {
        _edgeDetails.Children.Clear();

        var source = ActiveGraph?.Nodes
            .FirstOrDefault(n => n.Id == edge.Source);

        var target = ActiveGraph?.Nodes
            .FirstOrDefault(n => n.Id == edge.Target);

        AddDetail(_edgeDetails, "Source", source?.Name ?? edge.Source);
        AddDetail(_edgeDetails, "Target", target?.Name ?? edge.Target);
        AddDetail(_edgeDetails, "Relationship", edge.Relationship);
        AddDetail(_edgeDetails, "Potential", edge.IsPotential);
        AddDetail(_edgeDetails, "Code file", edge.CodeFilePath);
        AddDetail(_edgeDetails, "Sites", edge.Sites?.Count ?? 0);

        if (edge.Sites != null)
        {
            int index = 1;

            foreach (var site in edge.Sites)
            {
                _edgeDetails.Children.Add(new Separator());

                _edgeDetails.Children.Add(new TextBlock
                {
                    Text = $"Site {index++}",
                    FontWeight = FontWeight.SemiBold,
                    FontSize = 16
                });

                AddDetail(_edgeDetails,"Kind", site.Kind);
                AddDetail(_edgeDetails,"Owner asset GUID", site.OwnerAssetGuid);
                AddDetail(_edgeDetails,"Object path", site.ObjectPath);
                AddDetail(_edgeDetails,"Property path", site.PropertyPath);
                AddDetail(_edgeDetails,"Member", site.Member);
                AddDetail(_edgeDetails,"Line", site.Line);
                AddDetail(_edgeDetails,"Column", site.Column);
                AddDetail(_edgeDetails,"Lookup key", site.LookupKey);
                AddDetail(_edgeDetails,"Editor only", site.EditorOnly);
                AddDetail(_edgeDetails,"Potential", site.IsPotential);
            }
        }

        _details.SelectedIndex = 1;
    }

    private static void ResetPanel(StackPanel panel, string message)
    {
        panel.Children.Clear();

        panel.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap
        });
    }

    private void RefreshDiagnostics()
    {
        _diagnosticDetails.Children.Clear();

        if (ActiveGraph is not CodeAssetGraphAdapter graph ||
            graph.Diagnostics.Count == 0)
        {
            if (_details.SelectedItem == _diagnosticTab)
                _details.SelectedIndex = 0;

            _diagnosticTab.IsVisible = false;
            return;
        }

        _diagnosticTab.IsVisible = true;

        _diagnosticTab.Header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = "Diagnostics" },
                new TextBlock
                {
                    Text = $"({graph.Diagnostics.Count})",
                    // Foreground = Brushes.Red,
                    FontWeight = FontWeight.SemiBold
                }
            }
        };

        foreach (var diagnostic in graph.Diagnostics)
        {
            if (!string.IsNullOrWhiteSpace(diagnostic.CodeFilePath))
            {
                var button = new Button
                {
                    Content = diagnostic.Code,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = Brushes.Orange,
                    Background = Brushes.Transparent,
                    Padding = new Thickness(0)
                };

                ToolTip.SetTip(button, "Open source file");

                button.Click += (_, _) =>
                    OpenFile(diagnostic.CodeFilePath);

                _diagnosticDetails.Children.Add(button);
            }
            else
            {
                _diagnosticDetails.Children.Add(new TextBlock
                {
                    Text = diagnostic.Code,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = Brushes.Orange
                });
            }

            AddDetail(_diagnosticDetails, "Message", diagnostic.Message);
            AddDetail(_diagnosticDetails, "Asset GUID", diagnostic.AssetGuid);
            AddDetail(_diagnosticDetails, "Code node", diagnostic.CodeNodeId);
            AddDetail(_diagnosticDetails, "Code file", diagnostic.CodeFilePath);
            AddDetail(_diagnosticDetails, "Property path", diagnostic.PropertyPath);
            AddDetail(_diagnosticDetails, "Line", diagnostic.Line);

            _diagnosticDetails.Children.Add(new Separator());
        }
    }

    private void OpenFile(string filePath)
    {
        RunFileAction(filePath, _fileService.Open);
    }

    private void RunFileAction(
        string filePath,
        Action<string, string> action)
    {
        try
        {
            action(_path.Text!, filePath);
        }
        catch (Exception error)
        {
            _status.Text = "File operation failed: " + error.Message;
        }
    }

    private static MenuItem CreateMenuItem(string header, Action action)
    {
        var item = new MenuItem { Header = header };

        item.Click += (_, _) => action();

        return item;
    }

    private MenuItem CreateCopyMenuItem(string header, string value)
    {
        var item = new MenuItem { Header = header };

        item.Click += async (_, _) =>
        {
            try
            {
                if (Clipboard is { } clipboard)
                    await clipboard.SetTextAsync(value);
            }
            catch (Exception error)
            {
                _status.Text = "Copy failed: " + error.Message;
            }
        };

        return item;
    }

    private ContextMenu CreateNodeContextMenu(NodeInfo node)
    {
        return new ContextMenu
        {
            ItemsSource = new Control[]
            {
                CreateMenuItem("Open file",
                    () => OpenFile(node.Path)),

                CreateMenuItem("Show in folder",
                    () => RunFileAction(node.Path, _fileService.ShowInFolder)),

                new Separator(),

                CreateCopyMenuItem("Copy name", node.Name),

                CreateCopyMenuItem("Copy path",
                    FileService.GetFilePath(node.Path)),

                CreateCopyMenuItem("Copy ID", node.Id)
            }
        };
    }

    private void ConfigureNodeRightClick(ListBox list)
    {
        list.AddHandler(
            InputElement.PointerPressedEvent,
            (_, e) =>
            {
                if (!e.GetCurrentPoint(list).Properties.IsRightButtonPressed)
                    return;

                if (e.Source is not Visual visual)
                    return;

                var item = visual.FindAncestorOfType<ListBoxItem>(
                    includeSelf: true);

                if (item?.DataContext is not NodeInfo node)
                    return;

                e.Handled = true;

                var menu = CreateNodeContextMenu(node);
                menu.Open(item);
            },
            RoutingStrategies.Tunnel
        );
    }
}
