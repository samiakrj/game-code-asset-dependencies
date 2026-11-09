namespace GraphViewer;

using GraphEngine;
using AssetGE = GraphEngine.Asset;
using CodeGE = GraphEngine.Code;

public partial class Form1 : Form
{
    private AssetGE.AssetGraph? _assetGraph;
    private CodeGE.CodeGraph? _codeGraph;

    private string? _assetFilePath;
    private string? _codeFilePath;

    private enum GraphMode
    {
        Asset,
        Code
    }

    private GraphMode _mode = GraphMode.Asset;

    public Form1()
    {
        InitializeComponent();
    }

    private void BtnOpen_Click(object? sender, EventArgs e)
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*",
            Title = _mode == GraphMode.Asset ? "Select asset JSON file" : "Select code JSON file"
        };

        if (dlg.ShowDialog() != DialogResult.OK) return;

        try
        {
            var json = File.ReadAllText(dlg.FileName);
            if (_mode == GraphMode.Asset)
            {
                var engine = new AssetGE.AssetGraphEngine();
                var valid = engine.Build(json);

                _assetGraph = engine.GetGraph();
                _assetFilePath = dlg.FileName;

                _lblFile.Text =
                    $"{dlg.FileName}{(valid ? "" : "  ⚠ validation failed")}";

                _canvas.SetGraph(_assetGraph);

            }
            else
            {
                var engine = new CodeGE.CodeGraphEngine();
                var valid = engine.Build(json);

                _codeGraph = engine.GetGraph();
                _codeFilePath = dlg.FileName;

                _lblFile.Text =
                    $"{dlg.FileName}{(valid ? "" : "  ⚠ validation failed")}";

                _canvas.SetGraph(_codeGraph);

            }

            PopulateNodeList();
            ClearDetail();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to load file:\n{ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void BtnGraphMode_Click(object? sender, EventArgs e)
    {
        if (_mode == GraphMode.Asset)
        {
            _mode = GraphMode.Code;
            _btnGraphMode.Text = "Asset Graph";
            _grpInfo.Text = "Code Info";
            //on mode change, tell the graphcanvas to switch modes
            if (_codeGraph != null)
                _canvas.SetGraph(_codeGraph);
        }
        else
        {
            _mode = GraphMode.Asset;
            _btnGraphMode.Text = "Code Graph";
            _grpInfo.Text = "Asset Info";
            if (_assetGraph != null)
                _canvas.SetGraph(_assetGraph);
        }

        //on mode switch, change the top bar text to show the current .json filepath being displayed
        _lblFile.Text = _mode == GraphMode.Asset
            ? _assetFilePath ?? "No asset graph loaded"
            : _codeFilePath ?? "No code graph loaded";

        //repopulate node list with the correct ones
        PopulateNodeList();
        ClearDetail();
    }

    private void PopulateNodeList()
    {
        _listAssets.Items.Clear();
        if (_mode == GraphMode.Asset)
        {
            if (_assetGraph == null) return;

            foreach (var node in _assetGraph.GetNodes().OrderBy(n => n.Name))
                _listAssets.Items.Add(new NodeItem(node, node.Type));
        }
        else
        {
            if (_codeGraph == null) return;

            foreach (var node in _codeGraph.GetNodes().OrderBy(n => n.Name))
                _listAssets.Items.Add(new NodeItem(node, node.Kind));
        }
    }

    private void ListAssets_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (_listAssets.SelectedItem is not NodeItem item) return;
        var node = item.Node;

        _canvas.SetSelected(node.Id);

        if (_mode == GraphMode.Asset)
        {
            if (_assetGraph == null || node is not AssetGE.AssetNode assetNode)
                return;

            _lblInfo.Text =
                $"ID:    {assetNode.Id}\n" +
                $"Name:  {assetNode.Name}\n" +
                $"Path:  {assetNode.Path}\n" +
                $"Type:  {assetNode.Type}";

            Populate(_listDeps, _assetGraph.GetDependencies(node.Id));
            Populate(_listDependents, _assetGraph.GetDependents(node.Id));
            Populate(_listTransitive, _assetGraph.GetTransitiveDependencies(node.Id));
            Populate(_listImpact, _assetGraph.GetImpactSet(node.Id));
        }
        else
        {
            if (_codeGraph == null || node is not CodeGE.CodeNode codeNode)
                return;

            _lblInfo.Text =
                $"ID:    {codeNode.Id}\n" +
                $"Name:  {codeNode.Name}\n" +
                $"Kind:  {codeNode.Kind}\n" +
                $"Qualified:  {codeNode.QualifiedName}";

            Populate(_listDeps, _codeGraph.GetDependencies(node.Id));
            Populate(_listDependents, _codeGraph.GetDependents(node.Id));
            Populate(_listTransitive, _codeGraph.GetTransitiveDependencies(node.Id));
            Populate(_listImpact, _codeGraph.GetImpactSet(node.Id));
        }
    }

    private static void Populate<TNode>(ListBox lb, IEnumerable<TNode> nodes) where TNode : IGraphNode
    {
        lb.Items.Clear();
        foreach (var n in nodes.OrderBy(n => n.Name))
        {
            var displayType = n switch
            {
                AssetGE.AssetNode asset => asset.Type,
                CodeGE.CodeNode code => code.Kind,
                _ => ""
            };

            lb.Items.Add(new NodeItem(n, displayType));
        }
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

    private sealed class NodeItem(IGraphNode node, string displayType)
    {
        public IGraphNode  Node { get; } = node;
        public override string ToString() => $"{Node.Name}  [{displayType}]";
    }
}
