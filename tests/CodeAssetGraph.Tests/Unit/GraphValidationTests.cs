namespace GraphEngine.Tests.Unit;

using GraphEngine.CodeAsset;
using GraphEngine.Tests.TestSupport;

[TestClass]
public class GraphValidationTests
{
    [TestMethod]
    public void AddEdge_MissingSource_ReturnsFalse()
    {
        var graph = new CodeAssetGraph();

        var edge = new CodeAssetEdge
        {
            SourceNodeId = "",
            TargetNodeId = "asset-a",
            Relationship = "ReferencesAsset"
        };

        Assert.IsFalse(graph.AddEdge(edge));
        Assert.IsEmpty(graph.GetEdges());
    }

    [TestMethod]
    public void AddEdge_MissingTarget_ReturnsFalse()
    {
        var graph = new CodeAssetGraph();

        var edge = new CodeAssetEdge
        {
            SourceNodeId = "code-a",
            TargetNodeId = "",
            Relationship = "ReferencesAsset"
        };

        Assert.IsFalse(graph.AddEdge(edge));
        Assert.IsEmpty(graph.GetEdges());
    }

    [TestMethod]
    public void Build_UnsupportedRelationship_ReturnsFalse()
    {
        var engine = new CodeAssetGraphEngine(
            TestGraphs.BuildAssetGraph(),
            TestGraphs.BuildCodeGraph()
        );

        string json = """
        {
            "schemaVersion": 1,
            "edges": [
                {
                    "sourceNodeId": "code-a",
                    "targetNodeId": "asset-a",
                    "relationship": "UnknownRelationship"
                }
            ],
            "diagnostics": []
        }
        """;

        Assert.IsFalse(engine.Build(json));
        Assert.IsEmpty(engine.GetGraph().GetEdges());
    }

    [TestMethod]
    public void Build_InvalidSchemaVersion_ReturnsFalse()
    {
        var engine = new CodeAssetGraphEngine(
            TestGraphs.BuildAssetGraph(),
            TestGraphs.BuildCodeGraph()
        );

        string json = """
        {
            "schemaVersion": 2,
            "edges": [],
            "diagnostics": []
        }
        """;

        Assert.IsFalse(engine.Build(json));
    }

    [TestMethod]
    public void Build_EmptyGraph_ReturnsTrue()
    {
        var engine = new CodeAssetGraphEngine(
            TestGraphs.BuildAssetGraph(),
            TestGraphs.BuildCodeGraph()
        );

        string json = """
        {
            "schemaVersion": 1,
            "edges": [],
            "diagnostics": []
        }
        """;

        Assert.IsTrue(engine.Build(json));
        Assert.IsEmpty(engine.GetGraph().GetEdges());
    }

    [TestMethod]
    public void Build_FailedBuild_PreservesPreviousGraph()
    {
        var engine = new CodeAssetGraphEngine(
            TestGraphs.BuildAssetGraph(),
            TestGraphs.BuildCodeGraph()
        );

        string validJson = """
        {
            "schemaVersion": 1,
            "edges": [
                {
                    "sourceNodeId": "code-a",
                    "targetNodeId": "asset-a",
                    "relationship": "ReferencesAsset"
                }
            ],
            "diagnostics": []
        }
        """;

        string invalidJson = """
        {
            "schemaVersion": 1,
            "edges": [
                {
                    "sourceNodeId": "code-a",
                    "targetNodeId": "asset-missing",
                    "relationship": "ReferencesAsset"
                }
            ],
            "diagnostics": []
        }
        """;

        Assert.IsTrue(engine.Build(validJson));
        Assert.HasCount(1, engine.GetGraph().GetEdges());

        Assert.IsFalse(engine.Build(invalidJson));

        // Failed builds should not replace the previous graph.
        Assert.HasCount(1, engine.GetGraph().GetEdges());
    }
}
