namespace GraphViewer;

using GraphEngine;
using AssetGE = GraphEngine.Asset;
using CodeGE = GraphEngine.Code;
using CodeAssetGE = GraphEngine.CodeAsset;

public partial class Form1 : Form
{
    private AssetGE.AssetGraph? _assetGraph;
    private CodeGE.CodeGraph? _codeGraph;
    private CodeAssetGE.CodeAssetGraph? _codeAssetGraph;

    private string? _assetFilePath;
    private string? _codeFilePath;
    private string? _codeAssetFilePath;

    private enum GraphMode
    {
        Asset,
        Code,
        CodeAsset
    }

    private GraphMode _mode = GraphMode.Asset;

    public Form1()
    {
        InitializeComponent();
    }

    private void BtnOpen_Click(object? sender, EventArgs e)
    {
        //select the correct JSON file depending on the current graph mode
        using var dlg = new OpenFileDialog
        {
            Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*",
            Title = _mode switch
            {
                GraphMode.Asset => "Select asset JSON file",
                GraphMode.Code => "Select code JSON file",
                _ => "Select code-asset JSON file"
            }
        };

        //requires both graphs to be loaded first
        if (_mode == GraphMode.CodeAsset &&
            (_assetGraph == null || _codeGraph == null))
        {
            MessageBox.Show(
                "Load both the Asset Graph and Code Graph before loading the Code-Asset Graph.",
                "Missing Graphs",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        if (dlg.ShowDialog() != DialogResult.OK) return;

        try
        {
            var json = File.ReadAllText(dlg.FileName);
            bool valid;

            if (_mode == GraphMode.Asset)
            {
                var engine = new AssetGE.AssetGraphEngine();
                valid = engine.Build(json);

                if (valid)
                {
                    _assetGraph = engine.GetGraph();
                    _assetFilePath = dlg.FileName;
                    //reloaded if the asset graph changes
                    _codeAssetGraph = null;
                    _codeAssetFilePath = null;
                    _canvas.SetGraph(_assetGraph);
                }
            }
            else if (_mode == GraphMode.Code)
            {
                var engine = new CodeGE.CodeGraphEngine();
                valid = engine.Build(json);

                if (valid)
                {
                    _codeGraph = engine.GetGraph();
                    _codeFilePath = dlg.FileName;
                    //reloaded if the code graph changes
                    _codeAssetGraph = null;
                    _codeAssetFilePath = null;
                    _canvas.SetGraph(_codeGraph);
                }
            }
            else
            {
                var engine = new CodeAssetGE.CodeAssetGraphEngine(
                    _assetGraph!,
                    _codeGraph!);

                valid = engine.Build(json);

                if (valid)
                {
                    _codeAssetGraph = engine.GetGraph();
                    _codeAssetFilePath = dlg.FileName;

                    _canvas.SetGraph(_codeAssetGraph, _assetGraph!, _codeGraph!);
                }
            }

            _lblFile.Text =
                $"{dlg.FileName}{(valid ? "" : "  ⚠ validation failed")}";

            if (!valid)
            {
                MessageBox.Show(
                    "Graph validation failed. The previously loaded graph was preserved.",
                    "Validation Failed",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }

            PopulateNodeList();
            ClearDetail();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Failed to load file:\n{ex.Message}",
                "Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private void BtnGraphMode_Click(object? sender, EventArgs e)
    {
        //cycle between Asset, Code, and CodeAsset modes
        _mode = _mode switch
        {
            GraphMode.Asset => GraphMode.Code,
            GraphMode.Code => GraphMode.CodeAsset,
            _ => GraphMode.Asset
        };

        //switch modes
        switch (_mode)
        {
            case GraphMode.Asset:
                _btnGraphMode.Text = "Code Graph";
                _grpInfo.Text = "Asset Info";

                if (_assetGraph != null)
                    _canvas.SetGraph(_assetGraph);
                else
                    _canvas.ClearGraph();
                break;

            case GraphMode.Code:
                _btnGraphMode.Text = "Code-Asset Graph";
                _grpInfo.Text = "Code Info";

                if (_codeGraph != null)
                    _canvas.SetGraph(_codeGraph);
                break;

            case GraphMode.CodeAsset:
                _btnGraphMode.Text = "Asset Graph";
                _grpInfo.Text = "Code-Asset Info";

                if (_codeAssetGraph != null && _assetGraph != null && _codeGraph != null)
                {
                    _canvas.SetGraph( _codeAssetGraph, _assetGraph, _codeGraph);
                }
                else
                    _canvas.ClearGraph();
                break;
        }

        //on mode switch, change the top bar text
        _lblFile.Text = _mode switch
        {
            GraphMode.Asset => _assetFilePath ?? "No asset graph loaded",
            GraphMode.Code => _codeFilePath ?? "No code graph loaded",
            _ => _codeAssetFilePath ?? "No code-asset graph loaded"
        };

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
        else if (_mode == GraphMode.Code)
        {
            if (_codeGraph == null) return;

            foreach (var node in _codeGraph.GetNodes().OrderBy(n => n.Name))
                _listAssets.Items.Add(new NodeItem(node, node.Kind));
        }
        else
        {
            //code-asset graph contains both asset and code nodes
            if (_codeAssetGraph == null ||
                _assetGraph == null ||
                _codeGraph == null)
                return;

            var nodeIds = _codeAssetGraph.GetEdges()
                .SelectMany(edge => new[] { edge.SourceNodeId, edge.TargetNodeId })
                .ToHashSet();

            var nodes = _assetGraph.GetNodes()
                .Cast<IGraphNode>()
                .Concat(_codeGraph.GetNodes())
                .Where(node => nodeIds.Contains(node.Id))
                .OrderBy(node => node.Name);

            foreach (var node in nodes)
            {
                var displayType = node switch
                {
                    AssetGE.AssetNode asset => $"Asset: {asset.Type}",
                    CodeGE.CodeNode code => $"Code: {code.Kind}",
                    _ => ""
                };

                _listAssets.Items.Add(new NodeItem(node, displayType));
            }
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
        else if (_mode == GraphMode.Code)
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
        else
        {
            //show dependencies between code and asset nodes
            if (_codeAssetGraph == null ||
                _assetGraph == null ||
                _codeGraph == null)
                return;

            _lblInfo.Text = node switch
            {
                AssetGE.AssetNode asset =>
                    $"ID:    {asset.Id}\n" +
                    $"Name:  {asset.Name}\n" +
                    $"Path:  {asset.Path}\n" +
                    $"Type:  {asset.Type}",

                CodeGE.CodeNode code =>
                    $"ID:    {code.Id}\n" +
                    $"Name:  {code.Name}\n" +
                    $"Kind:  {code.Kind}\n" +
                    $"Qualified:  {code.QualifiedName}",

                _ => ""
            };

            //combine asset and code nodes for lookup
            var nodes = _assetGraph.GetNodes()
                .Cast<IGraphNode>()
                .Concat(_codeGraph.GetNodes())
                .ToDictionary(n => n.Id);

            IEnumerable<IGraphNode> GetDependencies(string id) =>
                _codeAssetGraph.GetOutgoingEdges(id)
                    .Where(edge => nodes.ContainsKey(edge.TargetNodeId))
                    .Select(edge => nodes[edge.TargetNodeId])
                    .DistinctBy(n => n.Id);

            IEnumerable<IGraphNode> GetDependents(string id) =>
                _codeAssetGraph.GetIncomingEdges(id)
                    .Where(edge => nodes.ContainsKey(edge.SourceNodeId))
                    .Select(edge => nodes[edge.SourceNodeId])
                    .DistinctBy(n => n.Id);

            IEnumerable<IGraphNode> Traverse(
                string rootId,
                Func<string, IEnumerable<IGraphNode>> getNeighbors)
            {
                var visited = new HashSet<string> { rootId };
                var queue = new Queue<IGraphNode>(getNeighbors(rootId));

                while (queue.Count > 0)
                {
                    var current = queue.Dequeue();

                    if (!visited.Add(current.Id))
                        continue;

                    foreach (var next in getNeighbors(current.Id))
                        queue.Enqueue(next);

                    yield return current;
                }
            }

            Populate(_listDeps, GetDependencies(node.Id));
            Populate(_listDependents, GetDependents(node.Id));
            Populate(_listTransitive, Traverse(node.Id, GetDependencies));
            Populate(_listImpact, Traverse(node.Id, GetDependents));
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
