using CommunityToolkit.Mvvm.ComponentModel;
using GraphEngine.CodeAsset;

namespace DependencyExplorer.Core.ViewModels;

/// <summary>The details of the selected node or edge, the relation lists, and the Code-Asset diagnostics.</summary>
/// <param name="select">Selects a node from a relation list. The flag is true for the Changes list.</param>
public sealed partial class InspectorViewModel(Func<string, bool, Task> select) : ObservableObject
{
    private IReadOnlyList<CodeAssetDiagnostic> _allDiagnostics = [];

    /// <summary>The <see cref="Section"/> values.</summary>
    public const int NodeSection = 0, EdgeSection = 1, DiagnosticsSection = 2;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NodeDetails), nameof(HasNode))]
    public partial NodeInfo? Node { get; private set; }

    partial void OnNodeChanged(NodeInfo? value) => FilterDiagnostics();

    [ObservableProperty] public partial IReadOnlyList<RelationTab> Tabs { get; private set; } = [];
    [ObservableProperty] public partial int TabIndex { get; set; }
    [ObservableProperty] public partial int Section { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEdge))]
    public partial IReadOnlyList<DetailRow> EdgeRows { get; private set; } = [];

    [ObservableProperty] public partial IReadOnlyList<DetailGroup> EdgeSites { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNodeDiagnostics), nameof(DiagnosticsHeader))]
    public partial IReadOnlyList<DiagnosticItem> Diagnostics { get; private set; } = [];

    public bool HasNode => Node is not null;
    public bool HasEdge => EdgeRows.Count > 0;
    /// <summary>True when the graph has diagnostics. The tab stays visible when the selected node has none.</summary>
    [ObservableProperty] public partial bool HasDiagnostics { get; private set; }
    public bool HasNodeDiagnostics => Diagnostics.Count > 0;
    public string DiagnosticsHeader => $"Diagnostics ({Diagnostics.Count})";

    /// <summary>The type, path, ID, and qualified name of the selected node.</summary>
    public IReadOnlyList<DetailRow> NodeDetails => Node is not { } node ? [] : Rows(
        ("Type", node.Kind), ("Path", node.Path), ("ID", node.Id), ("Qualified name", node.QualifiedName));

    /// <summary>Clears the node and edge. Without a selected node, only the Changes list shows.</summary>
    public void Clear(ChangesView? changes)
    {
        Node = null;
        Tabs = changes is null ? [] : [RelationTab.ForChanges(changes, null, select)];
        TabIndex = 0;
        ClearEdge();
        if (Section == EdgeSection) Section = NodeSection;
    }

    /// <summary>Shows the selected node and its relation lists.</summary>
    /// <param name="keepTab">Keep the open relation list, for example after a git-changes refresh.</param>
    /// <param name="fromChanges">The user selected the node in the Changes list. Stay on that list.</param>
    public void ShowNode(NodeSelection selection, ChangesView? changes, bool keepTab, bool fromChanges)
    {
        if (!keepTab) Section = NodeSection;
        var previousTab = keepTab ? Math.Max(0, TabIndex) : 0;
        Node = selection.Node;
        RelationTab[] tabs = [
            RelationTab.ForNodes("Dependencies", selection.Dependencies, select),
            RelationTab.ForNodes("Dependents", selection.Dependents, select),
            RelationTab.ForNodes("Transitive", selection.TransitiveDependencies, select),
            RelationTab.ForNodes("Impact", selection.ImpactSet, select)];
        if (changes is not null) tabs = [.. tabs, RelationTab.ForChanges(changes, selection.Node.Id, select)];
        Tabs = tabs;
        // Stay on the Changes list after a click in it, so the user can step through the changed nodes.
        TabIndex = keepTab && previousTab < tabs.Length ? previousTab : fromChanges && tabs.Length == 5 ? 4 : 0;
    }

    /// <summary>Shows an edge and its reference sites. Names its end nodes when <paramref name="graph"/> has them.</summary>
    public void ShowEdge(ViewEdge edge, IGraphQueryService? graph)
    {
        string Name(string id) => graph?.Nodes.FirstOrDefault(node => node.Id == id)?.Name ?? id;
        EdgeRows = Rows(("Source", Name(edge.Source)), ("Target", Name(edge.Target)), ("Relationship", edge.Relationship),
            ("Potential", edge.IsPotential), ("Code file", edge.CodeFilePath), ("Sites", edge.Sites?.Count ?? 0));
        EdgeSites = (edge.Sites ?? []).Select((site, index) => new DetailGroup($"Site {index + 1}", Rows(
            ("Kind", site.Kind), ("Owner asset GUID", site.OwnerAssetGuid), ("Object path", site.ObjectPath),
            ("Property path", site.PropertyPath), ("Member", site.Member), ("Line", site.Line), ("Column", site.Column),
            ("Lookup key", site.LookupKey), ("Editor only", site.EditorOnly), ("Potential", site.IsPotential)))).ToArray();
        Section = EdgeSection;
    }

    /// <summary>Shows the diagnostics of a Code-Asset graph. Other graphs have none.</summary>
    public void ShowDiagnostics(IGraphQueryService? graph)
    {
        _allDiagnostics = graph is CodeAssetGraphAdapter codeAsset ? codeAsset.Diagnostics : [];
        FilterDiagnostics();
    }

    // A selected node shows only the diagnostics of its asset GUID or code node. No selection shows all of them.
    private void FilterDiagnostics()
    {
        var id = Node?.Id;
        Diagnostics = _allDiagnostics.Where(diagnostic => id is null || diagnostic.CodeNodeId == id
                || string.Equals(diagnostic.AssetGuid, id, StringComparison.OrdinalIgnoreCase))
            .Select(DiagnosticItem.From).ToArray();
        HasDiagnostics = _allDiagnostics.Count > 0;
        if (!HasDiagnostics && Section == DiagnosticsSection) Section = NodeSection;
    }

    private void ClearEdge()
    {
        EdgeRows = [];
        EdgeSites = [];
    }

    /// <summary>Keeps the rows that have a value.</summary>
    internal static DetailRow[] Rows(params (string Label, object? Value)[] rows) => rows
        .Where(row => !string.IsNullOrWhiteSpace(row.Value?.ToString()))
        .Select(row => new DetailRow(row.Label, row.Value!.ToString()!)).ToArray();
}

/// <summary>One relation list of the selected node, or the Changes list.</summary>
public sealed partial class RelationTab : ObservableObject
{
    private readonly Func<string, bool, Task> _select;
    private readonly bool _ready;

    private RelationTab(string header, string? summary, IReadOnlyList<object> items, object? selected, Func<string, bool, Task> select)
    {
        Header = header;
        Summary = summary;
        Items = items;
        _select = select;
        SelectedItem = selected;
        _ready = true;
    }

    public string Header { get; }

    /// <summary>The comparison summary of the Changes list. Null for the node lists.</summary>
    public string? Summary { get; }

    /// <summary><see cref="NodeInfo"/> items, or <see cref="ChangeItem"/> items for the Changes list.</summary>
    public IReadOnlyList<object> Items { get; }

    [ObservableProperty] public partial object? SelectedItem { get; set; }

    internal static RelationTab ForNodes(string title, IReadOnlyList<NodeInfo> nodes, Func<string, bool, Task> select) =>
        new($"{title} ({nodes.Count})", null, nodes, null, select);

    internal static RelationTab ForChanges(ChangesView view, string? selectedId, Func<string, bool, Task> select) =>
        new(view.Header, view.Summary, view.Items,
            view.Items.FirstOrDefault(item => item.NodeId is not null && item.NodeId == selectedId), select);

    partial void OnSelectedItemChanged(object? value)
    {
        if (!_ready) return;
        if (value is NodeInfo node) _ = _select(node.Id, false);
        else if (value is ChangeItem { NodeId: { } id }) _ = _select(id, true);
    }
}

/// <summary>A Code-Asset diagnostic. <see cref="CodeFilePath"/> is null when no source file applies.</summary>
public sealed record DiagnosticItem(string Code, IReadOnlyList<DetailRow> Rows, string? CodeFilePath)
{
    internal static DiagnosticItem From(CodeAssetDiagnostic diagnostic) => new(diagnostic.Code, InspectorViewModel.Rows(
            ("Message", diagnostic.Message), ("Asset GUID", diagnostic.AssetGuid), ("Code node", diagnostic.CodeNodeId),
            ("Code file", diagnostic.CodeFilePath), ("Property path", diagnostic.PropertyPath), ("Line", diagnostic.Line)),
        string.IsNullOrWhiteSpace(diagnostic.CodeFilePath) ? null : diagnostic.CodeFilePath);
}
