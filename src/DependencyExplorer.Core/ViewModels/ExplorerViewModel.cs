using CommunityToolkit.Mvvm.ComponentModel;

namespace DependencyExplorer.Core.ViewModels;

/// <summary>The searchable node list of the active graph.</summary>
public sealed partial class ExplorerViewModel(Func<string, Task> select) : ObservableObject
{
    /// <summary>The exporter package that analysis installs. Its nodes are hidden by default.</summary>
    public const string ExporterPackageName = "com.gamedev.asset-dependency-visualizer";

    private IGraphQueryService? _graph;
    private IReadOnlySet<string>? _changedNodes;
    private bool _syncing;

    [ObservableProperty] public partial string Search { get; set; } = "";
    [ObservableProperty] public partial bool ConnectedOnly { get; set; }
    [ObservableProperty] public partial IReadOnlyList<NodeInfo> Nodes { get; private set; } = [];
    [ObservableProperty] public partial string Summary { get; private set; } = "";
    [ObservableProperty] public partial NodeInfo? SelectedNode { get; set; }

    /// <summary>Package names whose nodes the list hides.</summary>
    public HashSet<string> HiddenPackages { get; } = new(StringComparer.OrdinalIgnoreCase) { ExporterPackageName };

    /// <summary>Shows the nodes of <paramref name="graph"/> that the selected git changes match. Null changes keep all nodes.</summary>
    public void Show(IGraphQueryService? graph, IReadOnlySet<string>? changedNodes)
    {
        _graph = graph;
        _changedNodes = changedNodes;
        Refresh();
    }

    /// <summary>Selects the list item of <paramref name="id"/>, or clears the selection when the list does not show it.</summary>
    /// <remarks>Does not select the node again. The caller already selected it.</remarks>
    public void Highlight(string? id)
    {
        _syncing = true;
        try { SelectedNode = id is null ? null : Nodes.FirstOrDefault(node => node.Id == id); }
        finally { _syncing = false; }
    }

    /// <summary>Lists the packages of the active graph with a check box state for each.</summary>
    public IReadOnlyList<PackageToggle> CreatePackageToggles() => _graph is null ? [] :
        NodeFilter.GetPackages(_graph).Select(name => new PackageToggle(name, !HiddenPackages.Contains(name), visible =>
        {
            if (visible) HiddenPackages.Remove(name);
            else HiddenPackages.Add(name);
            Refresh();
        })).ToArray();

    partial void OnSearchChanged(string value) => Refresh();
    partial void OnConnectedOnlyChanged(bool value) => Refresh();

    partial void OnSelectedNodeChanged(NodeInfo? value)
    {
        if (!_syncing && value is not null) _ = select(value.Id);
    }

    private void Refresh()
    {
        var selected = SelectedNode?.Id;
        var matches = _graph is null ? [] : new NodeFilter(Search, ConnectedOnly, _changedNodes, HiddenPackages).Apply(_graph);
        Nodes = matches.Take(NodeFilter.DisplayLimit).ToArray();
        Summary = matches.Count == 0 && _graph is null ? "" :
            $"{AnalysisSummary.Count(matches.Count, "node")}" +
            (matches.Count > NodeFilter.DisplayLimit ? $" · showing {NodeFilter.DisplayLimit:N0}" : "");
        Highlight(selected);
    }
}

/// <summary>A package and whether the node list shows its nodes.</summary>
public sealed partial class PackageToggle(string name, bool isVisible, Action<bool> changed) : ObservableObject
{
    public string Name { get; } = name;

    [ObservableProperty] public partial bool IsVisible { get; set; } = isVisible;

    partial void OnIsVisibleChanged(bool value) => changed(value);
}
