namespace GraphEngine.Tests.Unit;

using GraphEngine.CodeAsset;
using GraphEngine.Tests.TestSupport;

[TestClass]
public class GraphValidationTests
{


    [TestMethod]
    public void Build_UnsupportedRelationship_Throws()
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

        Assert.ThrowsExactly<InvalidDataException>(() => engine.Build(json));
        Assert.IsEmpty(engine.GetGraph().GetEdges());
    }

    [TestMethod]
    public void Build_InvalidSchemaVersion_Throws()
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

        Assert.ThrowsExactly<InvalidDataException>(() => engine.Build(json));
    }

    [TestMethod]
    public void Build_EmptyGraph_Succeeds()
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

        engine.Build(json);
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

        engine.Build(validJson);
        Assert.HasCount(1, engine.GetGraph().GetEdges());

        Assert.ThrowsExactly<InvalidDataException>(() => engine.Build(invalidJson));

        // Failed builds should not replace the previous graph.
        Assert.HasCount(1, engine.GetGraph().GetEdges());
    }
}
