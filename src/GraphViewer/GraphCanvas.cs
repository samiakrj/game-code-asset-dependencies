namespace GraphViewer;

using WinDraw = System.Drawing;
using Microsoft.Msagl.Drawing;
using Microsoft.Msagl.GraphViewerGdi;
using Microsoft.Msagl.Layout.Layered;

using GraphEngine;
using AssetGE = GraphEngine.Asset;
using CodeGE = GraphEngine.Code;

public sealed class GraphCanvas : System.Windows.Forms.Panel
{
    private readonly GViewer _viewer;
    private readonly System.Windows.Forms.Label _hint;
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

    private void SetGraphFunctions<TNode>(IGraph<TNode> graph) where TNode : IGraphNode
    {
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

        var settings = new SugiyamaLayoutSettings
        {
            NodeSeparation = 20,
            LayerSeparation = 45,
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

        foreach (var id in include)
        {
            var src = _getNode!(id);
            foreach (var depId in src.Dependencies)
            {
                if (!include.Contains(depId)) continue;
                bool lit = id == rootId || depId == rootId;
                var edge = msagl.AddEdge(id, depId);
                edge.Attr.Color = lit ? new Color(100, 180, 255) : new Color(100, 100, 115);
                edge.Attr.LineWidth = lit ? 2 : 1;
            }
        }

        _hint.Visible = false;
        _viewer.Visible = true;
        _viewer.Graph = msagl;
        _viewer.ZoomF = 1.0;
    }
}
