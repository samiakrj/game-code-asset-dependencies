namespace GraphViewer;

using GE = GraphEngine.Asset;

public partial class Form1 : Form
{
    private GE.AssetGraph? _graph;

    public Form1()
    {
        InitializeComponent();
    }

    private void BtnOpen_Click(object? sender, EventArgs e)
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*",
            Title = "Select asset JSON file"
        };

        if (dlg.ShowDialog() != DialogResult.OK) return;

        try
        {
            var json = File.ReadAllText(dlg.FileName);
            var engine = new GE.AssetGraphEngine();
            var valid = engine.Build(json);

            _graph = engine.GetGraph();
            _lblFile.Text = $"{dlg.FileName}{(valid ? "" : "  ⚠ validation failed")}";

            _canvas.SetGraph(_graph);
            PopulateAssetList();
            ClearDetail();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to load file:\n{ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void PopulateAssetList()
    {
        _listAssets.Items.Clear();
        if (_graph == null) return;

        foreach (var node in _graph.GetNodes().OrderBy(n => n.Name))
            _listAssets.Items.Add(new NodeItem(node));
    }

    private void ListAssets_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_listAssets.SelectedItem is not NodeItem item || _graph is null) return;
        var node = item.Node;

        _lblInfo.Text =
            $"ID:    {node.Id}\n" +
            $"Name:  {node.Name}\n" +
            $"Path:  {node.Path}\n" +
            $"Type:  {node.Type}";

        _canvas.SetSelected(node.Id);
        Populate(_listDeps, _graph.GetDependencies(node.Id));
        Populate(_listDependents, _graph.GetDependents(node.Id));
        Populate(_listTransitive, _graph.GetTransitiveDependencies(node.Id));
        Populate(_listImpact, _graph.GetImpactSet(node.Id));
    }

    private static void Populate(ListBox lb, IEnumerable<GE.AssetNode> nodes)
    {
        lb.Items.Clear();
        foreach (var n in nodes.OrderBy(n => n.Name))
            lb.Items.Add(new NodeItem(n));
        if (lb.Items.Count == 0)
            lb.Items.Add("(none)");
    }

    private void ClearDetail()
    {
        _canvas.SetSelected(null);
        _lblInfo.Text = string.Empty;
        foreach (var lb in new[] { _listDeps, _listDependents, _listTransitive, _listImpact })
            lb.Items.Clear();
    }

    private sealed class NodeItem(GE.AssetNode node)
    {
        public GE.AssetNode Node { get; } = node;
        public override string ToString() => $"{Node.Name}  [{Node.Type}]";
    }
}
