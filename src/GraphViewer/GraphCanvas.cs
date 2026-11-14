namespace GraphViewer;

using WinDraw = System.Drawing;
using Microsoft.Msagl.Drawing;
using Microsoft.Msagl.GraphViewerGdi;
using Microsoft.Msagl.Layout.Layered;

using GraphEngine;
using AssetGE = GraphEngine.Asset;
using CodeGE = GraphEngine.Code;
using CodeAssetGE = GraphEngine.CodeAsset;

public sealed class GraphCanvas : System.Windows.Forms.Panel
{
    private readonly GViewer _viewer;
    private readonly System.Windows.Forms.Label _hint;
    private CodeAssetGE.CodeAssetGraph? _codeAssetGraph;
    private Func<string, IGraphNode>? _getNode;
    private Func<string, IEnumerable<IGraphNode>>? _getDependencies;
    private Func<string, IEnumerable<IGraphNode>>? _getDependents;
    private Func<string, IEnumerable<IGraphNode>>? _getTransitiveDependencies;
    private Func<string, IEnumerable<IGraphNode>>? _getImpactSet;

    public GraphCanvas()
    {
        _hint = new System.Windows.Forms.Label
        {
            Text = "Select an asset to view its dependency graph",
            Dock = System.Windows.Forms.DockStyle.Fill,
            TextAlign = System.Drawing.ContentAlignment.MiddleCenter,
            ForeColor = WinDraw.Color.FromArgb(120, 120, 130),
            Font = new WinDraw.Font("Segoe UI", 11f),
            BackColor = WinDraw.Color.FromArgb(28, 28, 32),
        };

        _viewer = new GViewer
        {
            Dock = System.Windows.Forms.DockStyle.Fill,
            NavigationVisible = false,
            ToolBarIsVisible = false,
            Visible = false,
        };

        Controls.Add(_viewer);
        Controls.Add(_hint);
    }

    public void SetGraph(AssetGE.AssetGraph graph)
    {
        SetGraphFunctions(graph);
    }

    public void SetGraph(CodeGE.CodeGraph graph)
    {
        SetGraphFunctions(graph);
    }

    public void SetGraph(CodeAssetGE.CodeAssetGraph graph, AssetGE.AssetGraph assetGraph, CodeGE.CodeGraph codeGraph)
    {   
        _codeAssetGraph = graph;

        var nodes = assetGraph.GetNodes()
            .Cast<IGraphNode>()
            .Concat(codeGraph.GetNodes())
            .ToDictionary(node => node.Id);

        IGraphNode GetNode(string id) => nodes[id];

        IEnumerable<IGraphNode> GetDependencies(string id) =>
            graph.GetOutgoingEdges(id)
                .Where(edge => nodes.ContainsKey(edge.TargetNodeId))
                .Select(edge => nodes[edge.TargetNodeId]);

        IEnumerable<IGraphNode> GetDependents(string id) =>
            graph.GetIncomingEdges(id)
                .Where(edge => nodes.ContainsKey(edge.SourceNodeId))
                .Select(edge => nodes[edge.SourceNodeId]);

        _getNode = GetNode;
        _getDependencies = GetDependencies;
        _getDependents = GetDependents;

        _getTransitiveDependencies = id =>
            GraphTraversal.Traverse(id, GetDependencies(id), GetDependencies);

        _getImpactSet = id =>
            GraphTraversal.Traverse(id, GetDependents(id), GetDependents);

        ShowHint();
    }

    private void SetGraphFunctions<TNode>(IGraph<TNode> graph) where TNode : IGraphNode
    {   
        _codeAssetGraph = null;
        _getNode = id => graph.GetNode(id);

        _getDependencies = id =>
            graph.GetDependencies(id).Cast<IGraphNode>();

        _getDependents = id =>
            graph.GetDependents(id).Cast<IGraphNode>();

        _getTransitiveDependencies = id =>
            graph.GetTransitiveDependencies(id).Cast<IGraphNode>();

        _getImpactSet = id =>
            graph.GetImpactSet(id).Cast<IGraphNode>();

        ShowHint();
    }

    public void SetSelected(string? id)
    {
        if (_getNode == null || id == null) { ShowHint(); return; }
        BuildSubgraph(id);
    }

    public void ClearGraph()
    {   
        _codeAssetGraph = null;
        _getNode = null;
        _getDependencies = null;
        _getDependents = null;
        _getTransitiveDependencies = null;
        _getImpactSet = null;

        ShowHint();
    }

    private void ShowHint()
    {
        _viewer.Graph = null;
        _viewer.Visible = false;
        _hint.Visible = true;
    }

    private void BuildSubgraph(string rootId)
    {
        // Subgraph = root + all transitive deps + full impact set
        var include = new HashSet<string> { rootId };
        foreach (var n in _getTransitiveDependencies!(rootId)) include.Add(n.Id);
        foreach (var n in _getImpactSet!(rootId)) include.Add(n.Id);

        var depIds = _getDependencies!(rootId).Select(n => n.Id).ToHashSet();
        var dependentIds = _getDependents!(rootId).Select(n => n.Id).ToHashSet();
        
        //Suigyama Tuning
        var settings = new SugiyamaLayoutSettings
        {
            NodeSeparation = 30,
            LayerSeparation = 45,
            GridSizeByX = 10,
            GridSizeByY = 10,
            AspectRatio = (double)Height / Math.Max(Width, 1),
        };

        var msagl = new Graph();
        msagl.LayoutAlgorithmSettings = settings;
        msagl.Attr.LayerDirection = LayerDirection.TB;

        foreach (var id in include)
        {
            var src = _getNode!(id);
            var node = msagl.AddNode(id);
            node.LabelText = src.Name;
            node.Attr.Shape = Shape.Box;
            node.Label.FontSize = 9;

            if (id == rootId)
            {
                node.Attr.FillColor = new Color(45, 100, 195);
                node.Attr.Color = new Color(110, 175, 255);
                node.Attr.LineWidth = 2.5;
                node.Label.FontColor = new Color(255, 255, 255);
            }
            else if (depIds.Contains(id))
            {
                node.Attr.FillColor = new Color(30, 100, 60);
                node.Attr.Color = new Color(70, 200, 110);
                node.Label.FontColor = new Color(255, 255, 255);
            }
            else if (dependentIds.Contains(id))
            {
                node.Attr.FillColor = new Color(110, 45, 35);
                node.Attr.Color = new Color(210, 90, 70);
                node.Label.FontColor = new Color(255, 255, 255);
            }
            else
            {
                node.Attr.FillColor = new Color(50, 50, 60);
                node.Attr.Color = new Color(90, 90, 105);
                node.Label.FontColor = new Color(200, 200, 200);
            }
        }
        var drawnEdges = new HashSet<(string, string)>();

        foreach (var id in include)
        {
            var src = _getNode!(id);
            foreach (var depId in _getDependencies!(id).Select(node => node.Id))
            {
                if (!include.Contains(depId)) continue;

                var edgeKey = (id, depId);
                if (drawnEdges.Contains(edgeKey)) continue; // SKIP DUPLICATES
                drawnEdges.Add(edgeKey);

                string fromNode = id;
                string toNode = depId;
                
                if (dependentIds.Contains(id) && depId == rootId)
                {
                    fromNode = id;
                    toNode = rootId;
                }

                var edge = msagl.AddEdge(fromNode, toNode);

                //Checks isPotential
                if (_codeAssetGraph != null)
                {
                    var sites = _codeAssetGraph.GetOutgoingEdges(id)
                        .Where(e => e.TargetNodeId == depId)
                        .SelectMany(e => e.Sites)
                        .ToList();
                    bool isPotential = sites.Count > 0 && sites.All(site => site.IsPotential);

                    if (isPotential)
                    {
                        edge.Attr.AddStyle(Style.Dashed);
                    }
                }

                bool lit = id == rootId || depId == rootId;

                if (lit)
                {
                    edge.Attr.Color = new Color(100, 180, 255);
                    edge.Attr.LineWidth = 2;
                }
                else
                {
                    edge.Attr.Color = new Color(38, 38, 44); // Barely visible faint line
                    edge.Attr.LineWidth = 1;
                }
            }
        }

        _hint.Visible = false;
        _viewer.Visible = true;
        _viewer.Graph = msagl;
        _viewer.ZoomF = 1.0;
    }
}
