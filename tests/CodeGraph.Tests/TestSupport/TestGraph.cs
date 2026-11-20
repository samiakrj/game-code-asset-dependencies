namespace GraphEngine.Tests.TestSupport;

using GraphEngine.Code;

/// <summary>Provides shared graph fixtures and their ASCII diagrams. Use these fixtures across test classes.</summary>
internal static class TestGraphs
{
    internal static CodeGraph BuildQueryGraph()
    {
        var graph = new CodeGraph();

        graph.AddNode(new CodeNode { Id = "a"});
        graph.AddNode(new CodeNode { Id = "b"});
        graph.AddNode(new CodeNode { Id = "c"});
        graph.AddNode(new CodeNode { Id = "d" });

        graph.AddEdge(new CodeEdge
        {
            SourceNodeId = "a",
            TargetNodeId = "b",
            Relationship = "ReferencesType"
        });

        graph.AddEdge(new CodeEdge
        {
            SourceNodeId = "b",
            TargetNodeId = "c",
            Relationship = "ReferencesType"
        });

        graph.AddEdge(new CodeEdge
        {
            SourceNodeId = "a",
            TargetNodeId = "c",
            Relationship = "ReferencesType"
        });

        return graph;
    }

    internal static CodeGraph BuildSingleEdgeGraph()
    {
        var graph = new CodeGraph();
        graph.AddNode(new CodeNode { Id = "a" });
        graph.AddNode(new CodeNode { Id = "b" });

        graph.AddEdge(new CodeEdge
        {
            SourceNodeId = "b",
            TargetNodeId = "a",
            Relationship = "ReferencesType"
        });

        return graph;
    }

    internal static CodeGraph BuildTwoNodeCycleGraph()
    {
        var graph = new CodeGraph();
        graph.AddNode(new CodeNode { Id = "a" });
        graph.AddNode(new CodeNode { Id = "b" });

        graph.AddEdge(new CodeEdge
        {
            SourceNodeId = "a",
            TargetNodeId = "b",
            Relationship = "ReferencesType"
        });

        graph.AddEdge(new CodeEdge
        {
            SourceNodeId = "b",
            TargetNodeId = "a",
            Relationship = "ReferencesType"
        });

        return graph;
    }

}