using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AnalysisApi.Shared;
using AnalysisApi.Unity;
using DependencyExplorer.Core;
using DependencyExplorer.Desktop.Renderer;

namespace DependencyExplorer.Desktop;

public sealed class MainWindow : Window
{
    private const string ExporterPackageName = "com.gamedev.asset-dependency-visualizer";
    private const string ChangesTabTag = "changes";
    private readonly TextBox _path = new() { PlaceholderText = "Select the Unity project root" };
    private readonly Button _browse = new() { Content = "Browse…" };
    private readonly Button _analyze = new() { Content = "Analyze" };
    private readonly Button _rebuild = new() { Content = "Rebuild" };
    private readonly Button _cancel = new() { Content = "Cancel", IsEnabled = false };
    private readonly Button _cleanup = new() { Content = "Clean up…" };
    private readonly TextBlock _status = new() { Text = "Ready. Select a Unity project.", TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _mode = new() { ItemsSource = new[] { "Asset Graph", "Code Graph", "Code-Asset Graph" }, SelectedIndex = 0, MinWidth = 160 };
    private readonly TextBox _search = new() { PlaceholderText = "Search name, path, type or ID" };
    private readonly TextBlock _matches = new();
    private readonly ListBox _nodes = new();
    private readonly CheckBox _showConnected = new() { Content = "Show connected nodes only" };
    private readonly Button _packages = new() { Content = "Packages" };
    private readonly StackPanel _packagesList = new();
    private readonly HashSet<string> _hiddenPackages = new(StringComparer.OrdinalIgnoreCase) { ExporterPackageName };
    private readonly TextBlock _metadata = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _viewStatus = new() { Text = "Select a node to begin.", TextWrapping = TextWrapping.Wrap };
    private readonly CheckBox _transitive = new() { Content = "Include transitive" };
    private readonly CheckBox _impact = new() { Content = "Include impact" };
    private readonly GraphRenderer _renderer = new();
    private readonly TabControl _queries = new() { TabStripPlacement = Dock.Left };
    private readonly HttpClient _http = new() { BaseAddress = new("http://127.0.0.1:5288/"), Timeout = TimeSpan.FromMinutes(30) };
    // Restarts on each path change, so the saved graphs load once the user stops typing.
    private readonly DispatcherTimer _pathDebounce = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Dictionary<GraphMode, IGraphQueryService> _graphs = [];
    private CancellationTokenSource? _analysis;
    private string? _selected;
    private string? _loadedSnapshotId;
    private GraphChanges? _changes;
    private ChangesView? _changesView;
    private int _selectionVersion;
    private bool _closed;
    private IGraphQueryService? ActiveGraph => _graphs.GetValueOrDefault((GraphMode)_mode.SelectedIndex);

    public MainWindow()
    {
        Title = "Unity Dependency Explorer";
        Width = 1280; Height = 760; MinWidth = 1100; MinHeight = 650;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var projectRow = new Grid { ColumnDefinitions = new("*,Auto,Auto,Auto,Auto,Auto"), ColumnSpacing = 8 };
        Add(projectRow, _path, 0, 0); Add(projectRow, _browse, 0, 1);
        Add(projectRow, _analyze, 0, 2); Add(projectRow, _rebuild, 0, 3); Add(projectRow, _cancel, 0, 4);
        Add(projectRow, _cleanup, 0, 5);
        ToolTip.SetTip(_analyze, "Update the graphs. Reuses saved graphs when the project did not change.");
        ToolTip.SetTip(_rebuild, "Run Unity and Roslyn again for every graph.");
        ToolTip.SetTip(_cleanup, "Delete the saved graphs or remove the exporter package from the project.");
        var modeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        modeRow.Children.Add(_mode);
        modeRow.Children.Add(_showConnected);
        modeRow.Children.Add(_packages);
        var header = new StackPanel { Spacing = 8 };
        header.Children.Add(new TextBlock { Text = Title, FontSize = 24, FontWeight = FontWeight.SemiBold });
        header.Children.Add(new TextBlock { Text = "Unity Project" });
        header.Children.Add(projectRow); header.Children.Add(_status); header.Children.Add(modeRow);
        var left = new Grid { RowDefinitions = new("Auto,Auto,*"), RowSpacing = 8 };
        Add(left, _search, 0, 0); Add(left, _matches, 1, 0); Add(left, _nodes, 2, 0);
        var fit = new Button { Content = "Fit graph" };
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        controls.Children.Add(fit); controls.Children.Add(_transitive); controls.Children.Add(_impact);
        var center = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 8 };
        Add(center, controls, 0, 0); Add(center, _renderer, 1, 0); Add(center, _viewStatus, 2, 0);
        var right = new Grid { RowDefinitions = new("Auto,180,*"), RowSpacing = 8 };
        Add(right, new TextBlock { Text = "Selected node", FontWeight = FontWeight.SemiBold }, 0, 0);
        Add(right, new ScrollViewer { Content = _metadata }, 1, 0); Add(right, _queries, 2, 0);
        var body = new Grid { ColumnDefinitions = new("260,*,380"), ColumnSpacing = 12 };
        Add(body, left, 0, 0); Add(body, center, 0, 1); Add(body, right, 0, 2);
        var root = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 16, Margin = new Thickness(16) };
        Add(root, header, 0, 0); Add(root, body, 1, 0); Content = root;

        var packagesFlyout = new Flyout { Content = new ScrollViewer { MaxHeight = 480, Content = _packagesList } };
        packagesFlyout.Opening += (_, _) => RefreshPackages();
        _packages.Flyout = packagesFlyout;

        _browse.Click += async (_, _) => await BrowseAsync();
        _analyze.Click += async (_, _) => await AnalyzeAsync(rebuild: false);
        _rebuild.Click += async (_, _) => await AnalyzeAsync(rebuild: true);
        _cancel.Click += (_, _) => _analysis?.Cancel();
        _cleanup.Click += async (_, _) => await CleanUpAsync();
        _path.TextChanged += async (_, _) => { if (_analysis is null) await ResetProjectAsync(); };
        _pathDebounce.Tick += async (_, _) =>
        {
            _pathDebounce.Stop();
            // A partly typed path is not a project root yet. Keep the current status, so typing shows no errors.
            if (TryValidateProject(_path.Text) is { } path) await LoadSavedGraphsAsync(path);
        };
        _mode.SelectionChanged += async (_, _) => { RefreshChanges(); await ResetSelectionAsync(); RefreshNodes(); };
        _search.TextChanged += (_, _) => RefreshNodes();
        _showConnected.IsCheckedChanged += (_, _) => RefreshNodes();
        _nodes.SelectionChanged += async (_, _) => { if (_nodes.SelectedItem is NodeInfo node && node.Id != _selected) await SelectAsync(node.Id); };
        _transitive.IsCheckedChanged += async (_, _) => { if (_selected is { } id) await SelectAsync(id); };
        _impact.IsCheckedChanged += async (_, _) => { if (_selected is { } id) await SelectAsync(id); };
        fit.Click += async (_, _) => await _renderer.FitAsync();
        _renderer.NodeSelected += async id => await SelectAsync(id);
        _renderer.Failed += message => _viewStatus.Text = message;
        Closed += (_, _) => { _closed = true; _selectionVersion++; _pathDebounce.Stop(); _analysis?.Cancel(); _http.Dispose(); };
    }

    private async Task BrowseAsync()
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new() { Title = "Choose Unity project root", AllowMultiple = false });
            if (folders.Count == 0) return;
            var path = UnityProjectValidator.Validate(folders[0].TryGetLocalPath());
            // A new path starts the saved-graph load through TextChanged. The same path does not raise TextChanged, so load it here.
            if (path == _path.Text) await LoadSavedGraphsAsync(path);
            else _path.Text = path;
        }
        catch (Exception error) { _status.Text = error.Message; }
    }

    // Clears the graphs of the previous path and restarts the debounce that loads the saved graphs of the new path.
    private async Task ResetProjectAsync()
    {
        _status.Text = "Project changed. Analyze to load its graphs.";
        _pathDebounce.Stop(); _pathDebounce.Start();
        await ClearGraphsAsync();
    }

    private async Task ClearGraphsAsync()
    {
        _graphs.Clear(); _loadedSnapshotId = null; _changes = null; _changesView = null;
        ToolTip.SetTip(_status, null);
        await ResetSelectionAsync(); RefreshNodes();
    }

    private static string? TryValidateProject(string? path)
    {
        try { return UnityProjectValidator.Validate(path); }
        catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException or System.Security.SecurityException)
        {
            return null;
        }
    }

    // Compares normalized paths, so spaces around a typed path do not make its result stale.
    private bool IsCurrentProject(string path) => TryValidateProject(_path.Text) == path;

    // Shows the published graphs at once, so the user does not wait for an analysis to explore them.
    private async Task LoadSavedGraphsAsync(string path)
    {
        if (_analysis is not null) return;
        string? status = null;
        try
        {
            _analysis = new CancellationTokenSource();
            // Keep the path box usable, so the load does not take focus from the user. A changed path discards this result below.
            SetBusy(true, lockPath: false);
            _status.Text = "Reading saved graphs…";
            var api = new AnalysisApiClient(_http);
            var info = await api.GetProjectInfoAsync(path, _analysis.Token);
            if (info.Snapshot is not { } snapshot || info.AssetGraph is null || info.CodeGraph is null || info.CodeAssetEdges is null)
                status = "No saved graphs. Analyze to create them. Save Unity changes before continuing.";
            // Keep the changes of this session's analysis only while they describe the loaded set.
            else if (await LoadGraphsAsync(api, path, snapshot.Id, _changes?.SnapshotId == snapshot.Id ? _changes : null, _analysis.Token) is { } counts)
                status = $"Loaded saved graphs{DescribeSnapshot(snapshot)}: {counts}. " + info.Changes switch
                {
                    ProjectChanges.None => "They are current.",
                    ProjectChanges.Code => "C# files changed. Analyze updates the code graph without Unity.",
                    _ => "The project changed. Analyze to update the graphs."
                };
        }
        catch (OperationCanceledException) { status = "Loading cancelled."; }
        catch (HttpRequestException error) { status = $"Could not read saved graphs: {error.Message} Ensure AnalysisApi is running at http://127.0.0.1:5288."; }
        catch (Exception error) { status = "Could not read saved graphs: " + error.Message; }
        finally { _analysis?.Dispose(); _analysis = null; if (!_closed) SetBusy(false); }
        if (_closed) return;
        // The path can change while the requests run. A result for an earlier path is discarded, and the new path loads.
        if (status is not null && IsCurrentProject(path)) _status.Text = status;
        else await ResetProjectAsync();
    }

    private static string DescribeSnapshot(GraphSnapshot snapshot)
    {
        var git = snapshot.Git is { } state
            ? $", commit {state.Commit[..8]}{(state.IsDirty ? " with uncommitted changes" : "")}" : "";
        return $" ({snapshot.CreatedUtc.ToLocalTime():g}{git})";
    }

    // Applies the graphs and their changes together. Returns null and applies nothing when the path changed meanwhile.
    private async Task<string?> LoadGraphsAsync(AnalysisApiClient api, string path, string snapshotId, GraphChanges? changes,
        CancellationToken token)
    {
        var assets = await api.GetAssetGraphAsync(path, token);
        var code = await api.GetCodeGraphAsync(path, token);
        var codeAsset = await api.GetCodeAssetEdgesAsync(path, token);
        var loaded = await Task.Run(() => GraphQueryService.BuildAll(assets, code, codeAsset), token);
        token.ThrowIfCancellationRequested();
        if (_closed || !IsCurrentProject(path)) return null;
        await ResetSelectionAsync();
        _graphs[GraphMode.Asset] = loaded.Asset;
        _graphs[GraphMode.Code] = loaded.Code;
        _graphs[GraphMode.CodeAsset] = loaded.CodeAsset;
        _loadedSnapshotId = snapshotId;
        _changes = changes;
        RefreshChanges();
        ShowUnselectedQueries();
        RefreshNodes();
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
            ToolTip.SetTip(_status, null);
            _status.Text = rebuild
                ? "Rebuilding… Unity import and extraction may take several minutes."
                : "Analyzing… Unchanged graphs are reused. Unity runs only when assets, settings, or the C# file list changed.";
            var api = new AnalysisApiClient(_http);
            var result = await api.AnalyzeAsync(path, _analysis.Token, rebuild);
            // Keep the loaded graphs, their changes, and the selection when the API reused the published set.
            if (result.SnapshotId == _loadedSnapshotId)
            {
                _status.Text = $"The graphs are current. Checked in {result.DurationSeconds:N1} s.";
                ShowStageTimes(result);
                return;
            }
            _status.Text = "Extraction completed. Loading graph engines…";
            // Read the changes before the graphs. A cancellation then leaves the previous graphs and changes in place.
            var changes = PublishedNewGraphSet(result) ? await ReadChangesAsync(api, path, result.SnapshotId, _analysis.Token) : null;
            var counts = await LoadGraphsAsync(api, path, result.SnapshotId, changes, _analysis.Token);
            if (_closed) return;
            if (counts is null) { await ResetProjectAsync(); return; }
            var reused = result.ReusedGraphs.Count > 0 ? $" Reused: {string.Join(", ", result.ReusedGraphs)}." : "";
            _status.Text = $"Analysis completed in {result.DurationSeconds:N1} s{DescribeLargestStages(result)}: {counts}.{reused}"
                + $"{DescribeChanges(changes)} Select or search for a node to explore.";
            ShowStageTimes(result);
        }
        catch (OperationCanceledException) { _status.Text = "Analysis cancelled or timed out. No new graph is displayed."; }
        catch (HttpRequestException error) { _status.Text = $"Analysis failed: {error.Message} Ensure AnalysisApi is running at http://127.0.0.1:5288."; }
        catch (Exception error) { _status.Text = "Analysis failed: " + error.Message; }
        finally { _analysis?.Dispose(); _analysis = null; if (!_closed) SetBusy(false); }
    }

    // A request that reuses every graph publishes no set. The API's comparison then describes an earlier analysis.
    private static bool PublishedNewGraphSet(ExtractionResult result) =>
        !Enum.GetValues<GraphFileKind>().All(result.ReusedGraphs.Contains);

    // The API takes the project lock for each request, so the comparisons run one after another.
    // A failed comparison does not fail the analysis. The Changes tab reports the error instead.
    private static async Task<GraphChanges> ReadChangesAsync(AnalysisApiClient api, string path, string snapshotId, CancellationToken token)
    {
        try
        {
            return new GraphChanges(snapshotId,
                await api.GetGraphDiffAsync(path, GraphFileKind.AssetGraph, token),
                await api.GetGraphDiffAsync(path, GraphFileKind.CodeGraph, token),
                await api.GetGraphDiffAsync(path, GraphFileKind.CodeAssetEdges, token), null);
        }
        catch (Exception error) when (error is HttpRequestException or InvalidDataException or System.Text.Json.JsonException)
        {
            return new GraphChanges(snapshotId, null, null, null, error.Message);
        }
    }

    private static string DescribeChanges(GraphChanges? changes)
    {
        if (changes is null) return "";
        if (changes.Error is { } error) return $" Changes could not be read: {error}";
        if (changes.Asset is null && changes.Code is null) return "";
        var parts = new List<string>();
        if (changes.Asset is { } asset && HasChanges(asset))
            parts.Add($"{Count(asset.AddedNodes, asset.RemovedNodes)} assets, {Count(asset.AddedEdges, asset.RemovedEdges)} asset edges");
        if (changes.Code is { } code && HasChanges(code))
            parts.Add($"{Count(code.AddedNodes, code.RemovedNodes)} code nodes, {Count(code.AddedEdges, code.RemovedEdges)} code edges");
        return " Changes: " + (parts.Count == 0 ? "none" : string.Join(", ", parts)) + ".";
    }

    private static bool HasChanges(GraphDiff diff) =>
        diff.AddedNodes.Count + diff.RemovedNodes.Count + diff.AddedEdges.Count + diff.RemovedEdges.Count > 0;

    private static string Count<T>(IReadOnlyCollection<T> added, IReadOnlyCollection<T> removed) => $"+{added.Count:N0} / −{removed.Count:N0}";

    // Groups the roslyn.* stages as Roslyn, and git and fingerprint as Checks. Shows each group that took at least 10 % of the time and 0.1 s.
    private static string DescribeLargestStages(ExtractionResult result)
    {
        var groups = result.Stages.GroupBy(stage => stage.Stage switch
            {
                "unity" => "Unity",
                "write" => "Write",
                "git" or "fingerprint" => "Checks",
                var name when name.StartsWith("roslyn.", StringComparison.Ordinal) => "Roslyn",
                var name => name
            })
            .Select(group => (Name: group.Key, Seconds: group.Sum(stage => stage.Seconds)))
            .Where(group => group.Seconds >= Math.Max(0.1, result.DurationSeconds * 0.1))
            .OrderByDescending(group => group.Seconds).ToArray();
        return groups.Length == 0 ? "" : $" ({string.Join(", ", groups.Select(group => $"{group.Name} {group.Seconds:N1} s"))})";
    }

    // Lists each stage in the order it finished. Publication is not a stage, so the stages add up to slightly less than the total.
    private void ShowStageTimes(ExtractionResult result) => ToolTip.SetTip(_status, result.Stages.Count == 0 ? null : string.Join(
        Environment.NewLine, result.Stages.Select(stage => $"{stage.Stage}: {stage.Seconds:N2} s")
            .Append($"Total: {result.DurationSeconds:N2} s (stages {result.Stages.Sum(stage => stage.Seconds):N2} s)")));

    private async Task CleanUpAsync()
    {
        if (_analysis is not null) return;
        string path;
        try { path = UnityProjectValidator.Validate(_path.Text); }
        catch (Exception error) { _status.Text = error.Message; return; }
        var choice = await new CleanupDialog(path).ShowDialog<CleanupChoice?>(this);
        if (choice is null || _closed || _analysis is not null) return;
        var removed = new List<string>();
        var notes = "";
        try
        {
            _analysis = new CancellationTokenSource();
            SetBusy(true);
            _status.Text = "Cleaning up…";
            var api = new AnalysisApiClient(_http);
            if (choice.DeleteData)
            {
                await api.DeleteProjectDataAsync(path, _analysis.Token);
                removed.Add("the saved graphs");
            }
            if (choice.RemoveExporter)
            {
                if (await api.RemoveExporterAsync(path, _analysis.Token)) removed.Add("the exporter");
                else notes = " The project had no exporter package.";
            }
        }
        catch (OperationCanceledException) { notes = " Clean up cancelled."; }
        catch (HttpRequestException error) { notes = $" Clean up failed: {error.Message}"; }
        catch (Exception error) { notes = " Clean up failed: " + error.Message; }
        finally { _analysis?.Dispose(); _analysis = null; if (!_closed) SetBusy(false); }
        if (_closed) return;
        // The loaded graphs can name the deleted exporter files, so any deletion clears them.
        if (removed.Count > 0) await ClearGraphsAsync();
        _status.Text = ((removed.Count > 0 ? $"Removed {string.Join(" and ", removed)}." : "") + notes).Trim();
    }

    private void SetBusy(bool busy, bool lockPath = true)
    {
        _analyze.IsEnabled = _rebuild.IsEnabled = _browse.IsEnabled = _cleanup.IsEnabled = _mode.IsEnabled = !busy;
        _path.IsEnabled = !busy || !lockPath;
        _cancel.IsEnabled = busy;
        // A started request replaces a pending saved-graph load.
        if (busy) _pathDebounce.Stop();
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

    private async Task ResetSelectionAsync()
    {
        _selectionVersion++; _selected = null; _nodes.SelectedItem = null;
        _metadata.Text = ""; ShowUnselectedQueries();
        _viewStatus.Text = "Select or search for a node. No full-project graph is rendered.";
        await _renderer.LoadGraphAsync(GraphViewModel.Empty);
    }

    // Without a selected node, the query area shows only the Changes tab, if an analysis reported changes.
    private void ShowUnselectedQueries()
    {
        var changes = ChangesTab();
        _queries.ItemsSource = changes is null ? null : new[] { changes };
        if (changes is not null) _queries.SelectedIndex = 0;
    }

    private async Task SelectAsync(string id, bool fromChanges = false)
    {
        var graph = ActiveGraph;
        if (graph is null) return;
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
            TabItem[] tabs = [
                QueryTab("Dependencies", selection.Dependencies), QueryTab("Dependents", selection.Dependents),
                QueryTab("Transitive", selection.TransitiveDependencies), QueryTab("Impact", selection.ImpactSet) ];
            if (ChangesTab() is { } changes) tabs = [.. tabs, changes];
            _queries.ItemsSource = tabs;
            // Stay on the Changes tab after a click in it, so the user can step through the changed nodes.
            // Other selections show Dependencies, also when Changes was the only tab before the selection.
            _queries.SelectedIndex = fromChanges && tabs.Length == 5 ? 4 : 0;
            var view = selection.View;
            _viewStatus.Text = $"{view.Nodes.Count} nodes · {view.Edges.Count} edges. Omitted: {view.OmittedNodes} related nodes, {view.OmittedEdges} edges between visible nodes. Limits: 60 / 180.";
            await _renderer.LoadGraphAsync(view);
        }
        catch (Exception error) { if (version == _selectionVersion) _viewStatus.Text = "Query failed: " + error.Message; }
    }

    private TabItem QueryTab(string title, IReadOnlyList<NodeInfo> nodes)
    {
        var list = new ListBox { ItemsSource = nodes };
        list.SelectionChanged += async (_, _) => { if (list.SelectedItem is NodeInfo node) await SelectAsync(node.Id); };
        return new TabItem { Header = $"{title} ({nodes.Count})", Content = list };
    }

    // Recomputes the changes of the current mode. Runs when the changes, the graphs, or the mode change.
    private void RefreshChanges() =>
        _changesView = _changes is { } changes && ActiveGraph is { } graph ? ChangesView.Create(changes, (GraphMode)_mode.SelectedIndex, graph) : null;

    private TabItem? ChangesTab()
    {
        if (_changesView is not { } view) return null;
        var list = new ListBox { ItemsSource = view.Items };
        // Only nodes in the loaded graph can be selected. Removed nodes stay visible but disabled, so they show greyed.
        list.ContainerPrepared += (_, e) => e.Container.IsEnabled = view.Items[e.Index].NodeId is not null;
        list.SelectedItem = view.Items.FirstOrDefault(item => item.NodeId is not null && item.NodeId == _selected);
        list.SelectionChanged += async (_, _) =>
        {
            if (list.SelectedItem is ChangeItem { NodeId: { } id } && id != _selected) await SelectAsync(id, fromChanges: true);
        };
        var summary = new TextBlock { Text = view.Summary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(summary, Dock.Top);
        var content = new DockPanel();
        content.Children.Add(summary); content.Children.Add(list);
        return new TabItem { Header = view.Header, Content = content, Tag = ChangesTabTag };
    }

    private static void Add(Grid grid, Control control, int row, int column)
    { Grid.SetRow(control, row); Grid.SetColumn(control, column); grid.Children.Add(control); }

    /// <summary>Holds the comparisons for the graph set that an analysis published. A null comparison has no replaced set.</summary>
    private sealed record GraphChanges(string SnapshotId, GraphDiff? Asset, GraphDiff? Code, GraphDiff? CodeAsset, string? Error);

    private sealed record ChangeItem(string Text, string? NodeId)
    {
        public override string ToString() => Text;
    }

    /// <summary>Lists the changed nodes of one mode. Code-Asset mode lists asset and code nodes and counts its cross-graph edges.</summary>
    private sealed record ChangesView(string Header, string Summary, IReadOnlyList<ChangeItem> Items)
    {
        public static ChangesView Create(GraphChanges changes, GraphMode mode, IGraphQueryService graph)
        {
            if (changes.Error is { } error) return new("Changes", "Could not read the changes: " + error, []);
            GraphDiff?[] nodeDiffs = mode switch { GraphMode.Asset => [changes.Asset], GraphMode.Code => [changes.Code], _ => [changes.Asset, changes.Code] };
            var edgeDiff = mode switch { GraphMode.Asset => changes.Asset, GraphMode.Code => changes.Code, _ => changes.CodeAsset };
            var diffs = nodeDiffs.OfType<GraphDiff>().ToArray();
            if (diffs.Length == 0 && edgeDiff is null)
                return new("Changes", "No earlier graph set to compare with. The next analysis that changes the graphs lists its changes here.", []);
            var added = diffs.SelectMany(diff => diff.AddedNodes).ToHashSet(StringComparer.Ordinal);
            var removed = diffs.SelectMany(diff => diff.RemovedNodes).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            // The graph lists its nodes by name, so the added nodes keep that order.
            var listed = graph.Nodes.Where(node => added.Contains(node.Id)).ToArray();
            var unlisted = added.Except(listed.Select(node => node.Id)).Order(StringComparer.Ordinal);
            var items = listed.Select(node => new ChangeItem("+ " + node, node.Id))
                .Concat(unlisted.Select(id => new ChangeItem($"+ {id} (not in this mode)", null)))
                .Concat(removed.Select(id => new ChangeItem("− " + id, null))).ToArray();
            var nodes = diffs.Length == 0 ? "Nodes: not compared" : $"Nodes: {Count(added, removed)}";
            var edges = edgeDiff is null ? "Edges: not compared" : $"Edges: {Count(edgeDiff.AddedEdges, edgeDiff.RemovedEdges)}";
            // Same header form as the query tabs. A longer header would narrow the list beside the tab strip.
            return new($"Changes ({added.Count + removed.Length})",
                $"{nodes} · {edges}\nCompared with the graph set that the analysis replaced.", items);
        }
    }

    private sealed record CleanupChoice(bool DeleteData, bool RemoveExporter);

    /// <summary>Asks what to delete. Names each folder, and enables Delete only after the user selects an item.</summary>
    private sealed class CleanupDialog : Window
    {
        public CleanupDialog(string projectPath)
        {
            Title = "Clean up project";
            Width = 600; SizeToContent = SizeToContent.Height; CanResize = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var data = new CheckBox { Content = "Delete saved graphs and cache" };
            var exporter = new CheckBox { Content = "Remove the exporter package" };
            var delete = new Button { Content = "Delete", IsEnabled = false };
            var cancel = new Button { Content = "Cancel", IsCancel = true };
            void Update(object? sender, RoutedEventArgs args) => delete.IsEnabled = data.IsChecked == true || exporter.IsChecked == true;
            data.IsCheckedChanged += Update;
            exporter.IsCheckedChanged += Update;
            delete.Click += (_, _) => Close(new CleanupChoice(data.IsChecked == true, exporter.IsChecked == true));
            cancel.Click += (_, _) => Close(null);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(delete); buttons.Children.Add(cancel);
            var panel = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
            panel.Children.Add(new TextBlock { Text = "Select what to delete. Close the project in Unity first.", TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(data);
            panel.Children.Add(Detail(Path.Combine(projectPath, "Library", "CodeGraphExtractor") + Path.DirectorySeparatorChar,
                "The saved graphs, snapshots, and Editor bridge files. The API also forgets its cached Roslyn results."));
            panel.Children.Add(exporter);
            panel.Children.Add(Detail(Path.Combine(projectPath, "Packages", ExporterPackageName) + Path.DirectorySeparatorChar,
                "Only a copy that the API installed. Remove a package that Packages/manifest.json declares in Unity Package Manager."));
            panel.Children.Add(buttons);
            Content = panel;
        }

        private static TextBlock Detail(string folder, string description) => new()
        {
            Text = $"{folder}\n{description}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(28, 0, 0, 8), Opacity = 0.75
        };
    }
}
