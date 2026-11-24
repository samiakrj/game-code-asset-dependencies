using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DependencyExplorer.Core;
using DependencyExplorer.Desktop.Renderer;
using Microsoft.VisualBasic;

namespace DependencyExplorer.Desktop;

public sealed class MainWindow : Window
{
    private readonly TextBox _path = new() { PlaceholderText = "Select the Unity project root" };
    private readonly Button _browse = new() { Content = "Browse…" };
    private readonly Button _analyze = new() { Content = "Analyze" };
    private readonly Button _cancel = new() { Content = "Cancel", IsEnabled = false };
    private readonly TextBlock _status = new() { Text = "Ready. Select a Unity project.", TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _mode = new() { ItemsSource = new[] { "Asset Graph", "Code Graph", "Code-Asset Graph" }, SelectedIndex = 0, MinWidth = 160 };
    private readonly TextBox _search = new() { PlaceholderText = "Search name, path, type or ID" };
    private readonly TextBlock _matches = new();
    private readonly ListBox _nodes = new();
    private readonly CheckBox _showConnected = new() { Content = "Show connected nodes only" };
    private readonly Button _packages = new() { Content = "Packages"};
    private readonly Popup _packagesPopup = new() { Placement = PlacementMode.Pointer, PlacementTarget = null, IsLightDismissEnabled = true};
    private readonly WrapPanel _packagesList = new() { Orientation = Orientation.Vertical};
    private readonly HashSet<string> _hiddenPackages = new(StringComparer.OrdinalIgnoreCase) {"com.gamedev.asset-dependency-visualizer"};
    private readonly ScrollViewer _packagesScrollViewer = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Background = Brushes.LightGray,
    };
    private readonly TextBlock _metadata = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _viewStatus = new() { Text = "Select a node to begin.", TextWrapping = TextWrapping.Wrap };
    private readonly CheckBox _transitive = new() { Content = "Include transitive" };
    private readonly CheckBox _impact = new() { Content = "Include impact" };
    private readonly GraphRenderer _renderer = new();
    private readonly TabControl _queries = new() { TabStripPlacement = Dock.Left };
    private readonly HttpClient _http = new() { BaseAddress = new("http://127.0.0.1:5288/"), Timeout = TimeSpan.FromMinutes(30) };
    private readonly Dictionary<GraphMode, IGraphQueryService> _graphs = [];
    private CancellationTokenSource? _analysis;
    private string? _selected;
    private int _selectionVersion;
    private bool _closed;
    private IGraphQueryService? ActiveGraph => _graphs.GetValueOrDefault((GraphMode)_mode.SelectedIndex);

    public MainWindow()
    {
        Title = "Unity Dependency Explorer";
        Width = 1280; Height = 760; MinWidth = 1100; MinHeight = 650;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var projectRow = new Grid { ColumnDefinitions = new("*,Auto,Auto,Auto"), ColumnSpacing = 8 };
        Add(projectRow, _path, 0, 0); Add(projectRow, _browse, 0, 1);
        Add(projectRow, _analyze, 0, 2); Add(projectRow, _cancel, 0, 3);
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

        _packagesPopup.Child = new Border
    {
        Padding = new Thickness(12),
        Background = Brushes.White,
        BorderBrush = Brushes.Gray,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6),
        Child = _packagesScrollViewer
    };

    _packagesScrollViewer.Content = _packagesList;

        _browse.Click += async (_, _) => await BrowseAsync();
        _analyze.Click += async (_, _) => await AnalyzeAsync();
        _cancel.Click += (_, _) => _analysis?.Cancel();
        _path.TextChanged += async (_, _) =>
        {
            if (_analysis is null)
            {
                _graphs.Clear();
                _status.Text = "Project changed. Analyze to load its graphs.";
                await ResetSelectionAsync(); RefreshNodes();
            }
        };
        _mode.SelectionChanged += async (_, _) => { await ResetSelectionAsync(); RefreshNodes(); };
        _search.TextChanged += (_, _) => RefreshNodes();
        _showConnected.IsCheckedChanged += (_, _) => RefreshNodes();
        _packages.Click += (_, _) => 
        {
            RefreshPackages();
            _packagesPopup.PlacementTarget = _packages; 
            _packagesPopup.IsOpen = !_packagesPopup.IsOpen;
            
        };
        _nodes.SelectionChanged += async (_, _) => { if (_nodes.SelectedItem is NodeInfo node && node.Id != _selected) await SelectAsync(node.Id); };
        _transitive.IsCheckedChanged += async (_, _) => { if (_selected is { } id) await SelectAsync(id); };
        _impact.IsCheckedChanged += async (_, _) => { if (_selected is { } id) await SelectAsync(id); };
        fit.Click += async (_, _) => await _renderer.FitAsync();
        _renderer.NodeSelected += async id => await SelectAsync(id);
        _renderer.Failed += message => _viewStatus.Text = message;
        Closed += (_, _) => { _closed = true; _selectionVersion++; _analysis?.Cancel(); _http.Dispose(); };
    }

    private async Task BrowseAsync()
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new() { Title = "Choose Unity project root", AllowMultiple = false });
            if (folders.Count == 0) return;
            var projectPath = UnityProjectValidator.Validate(folders[0].TryGetLocalPath());
            _path.Text = projectPath;

            var graphsDirectory = Path.Combine(projectPath,"Library","CodeGraphExtractor","graphs");
            if (!Directory.Exists(graphsDirectory))
            {
               _status.Text = "No existing graphs found. Ready to analyze.";
               return; 
            }

            var graphDirectories = Directory.GetDirectories(graphsDirectory);

            if (graphDirectories.Length == 0)
            {
                _status.Text = "No existing graphs found. Ready to analyze.";
                return;
            }

            //use most recently modified dir
            var latestDirectory = graphDirectories
            .OrderByDescending(Directory.GetLastWriteTime)
            .First();

            var assetPath = Path.Combine(latestDirectory, "asset-graph.json");
            var codePath = Path.Combine(latestDirectory, "code-graph.json");
            var codeAssetPath = Path.Combine(latestDirectory, "code-asset-edges.json");

            if (!File.Exists(assetPath) || !File.Exists(codePath) || !File.Exists(codeAssetPath))
            {
                _status.Text = "Existing graph files are incomplete. Ready to analyze.";
                return;
            }

            _status.Text = "Loading existing graphs...";

            var graphs = GraphQueryService.BuildAll(
                await File.ReadAllTextAsync(assetPath),
                await File.ReadAllTextAsync(codePath),
                await File.ReadAllTextAsync(codeAssetPath));

            _graphs[GraphMode.Asset] = graphs.Asset;
            _graphs[GraphMode.Code] = graphs.Code;
            _graphs[GraphMode.CodeAsset] = graphs.CodeAsset;

            RefreshNodes();

            _status.Text = "Existing graphs loaded successfully.";
        }
        catch (Exception error) { _status.Text = error.Message; }
    }

    private async Task AnalyzeAsync()
    {
        if (_analysis is not null) return;
        try
        {
            var path = UnityProjectValidator.Validate(_path.Text);
            _analysis = new CancellationTokenSource();
            SetBusy(true);
            _status.Text = "Analyzing… Unity import and extraction may take several minutes.";
            var api = new AnalysisApiClient(_http);
            await api.AnalyzeAsync(path, _analysis.Token);
            _status.Text = "Extraction completed. Loading graph engines…";
            var assets = await api.GetAssetGraphAsync(path, _analysis.Token);
            var code = await api.GetCodeGraphAsync(path, _analysis.Token);
            var codeAsset = await api.GetCodeAssetEdgesAsync(path, _analysis.Token);
            var token = _analysis.Token;
            var loaded = await Task.Run(() => GraphQueryService.BuildAll(assets, code, codeAsset), token);
            token.ThrowIfCancellationRequested();
            if (_closed) return;
            _graphs[GraphMode.Asset] = loaded.Asset;
            _graphs[GraphMode.Code] = loaded.Code;
            _graphs[GraphMode.CodeAsset] = loaded.CodeAsset;
            var reset = ResetSelectionAsync();
            RefreshNodes();
            await reset;
            _status.Text = $"Analysis completed. {loaded.Asset.Nodes.Count:N0} assets, {loaded.Code.Nodes.Count:N0} code nodes, {loaded.CodeAsset.Relationships.Count:N0} Code-Asset relationships.";
        }
        catch (OperationCanceledException) { _status.Text = "Analysis cancelled or timed out. No new graph is displayed."; }
        catch (HttpRequestException error) { _status.Text = $"Analysis failed: {error.Message} Ensure AnalysisApi is running at http://127.0.0.1:5288."; }
        catch (Exception error) { _status.Text = "Analysis failed: " + error.Message; }
        finally { _analysis?.Dispose(); _analysis = null; if (!_closed) SetBusy(false); }
    }

    private void SetBusy(bool busy)
    {
        _analyze.IsEnabled = _browse.IsEnabled = _path.IsEnabled = _mode.IsEnabled = !busy;
        _cancel.IsEnabled = busy;
    }

    private void RefreshNodes()
    {
        var term = _search.Text?.Trim() ?? "";
        var graph = ActiveGraph;

        var matches = (ActiveGraph?.Nodes ?? [])
            .Where(n =>
                $"{n.Name} {n.Path} {n.TypeLabel} {n.Id} {n.QualifiedName}".Contains(term, StringComparison.OrdinalIgnoreCase))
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
        var packages = (ActiveGraph?.Nodes ?? [])
            .Select(node => GetPackageName(node.Path))
            .Where(package => package is not null)
            .Select(package => package!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(package => package, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        _status.Text = $"Found {packages.Length} packages";
        PopulatePackagesPopup(packages);
    }

    private void PopulatePackagesPopup(IEnumerable<string> packages)
    {
        _packagesList.Children.Clear();

        foreach (var package in packages)
        {
            bool isVisible = !_hiddenPackages.Contains(package);

            var indicator = new TextBlock
            {
                Text = isVisible ? "☑" : "☐",
                FontSize = 18,
                VerticalAlignment = VerticalAlignment.Center
            };

            var label = new TextBlock
            {
                Text = package,
                VerticalAlignment = VerticalAlignment.Center
            };

            var content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
            };

            content.Children.Add(indicator);
            content.Children.Add(label);

            var checkBox = new CheckBox
            {
                Content = content,
                IsChecked = isVisible,
                Width = 280,
                Margin = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center
            };

            checkBox.IsCheckedChanged += (_, _) =>
            {
                bool isChecked = checkBox.IsChecked == true;

                indicator.Text = isChecked ? "☑" : "☐";

                if (isChecked)
                    _hiddenPackages.Remove(package);
                else
                    _hiddenPackages.Add(package);

                RefreshNodes();

                _status.Text =
                    $"Set {package} as: {(isChecked ? "Visible" : "Hidden")}";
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
        _metadata.Text = ""; _queries.ItemsSource = null;
        _viewStatus.Text = "Select or search for a node. No full-project graph is rendered.";
        await _renderer.LoadGraphAsync(GraphViewModel.Empty);
    }

    private async Task SelectAsync(string id)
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
            _metadata.Text = $"{node.Name}\nType: {node.TypeLabel}\nPath: {node.Path}\nID: {node.Id}\n{node.QualifiedName}";
            _queries.ItemsSource = new[] {
                QueryTab("Dependencies", selection.Dependencies), QueryTab("Dependents", selection.Dependents),
                QueryTab("Transitive", selection.TransitiveDependencies), QueryTab("Impact", selection.ImpactSet) };
            _queries.SelectedIndex = 0;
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

    private static void Add(Grid grid, Control control, int row, int column)
    { Grid.SetRow(control, row); Grid.SetColumn(control, column); grid.Children.Add(control); }
}
