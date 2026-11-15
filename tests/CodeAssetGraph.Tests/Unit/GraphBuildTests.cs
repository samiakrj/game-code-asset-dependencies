namespace GraphEngine.Tests.Unit;

using GraphEngine.CodeAsset;
using GraphEngine.Tests.TestSupport;

[TestClass]
public class GraphBuildTests
{
    [TestMethod]
    public void Build_ValidRelationship_ReturnsTrue()
    {
        var assetGraph = TestGraphs.BuildAssetGraph();
        var codeGraph = TestGraphs.BuildCodeGraph();

        var engine = new CodeAssetGraphEngine(assetGraph, codeGraph);

        string json = """
        {
            "schemaVersion": 1,
            "edges": [
                {
                    "sourceNodeId": "asset-a",
                    "targetNodeId": "code-a",
                    "relationship": "UsesScript",
                    "codeFilePath": "Assets/Player.cs",
                    "sites": []
                }
            ],
            "diagnostics": []
        }
        """;

        bool result = engine.Build(json);

        Assert.IsTrue(result);
        Assert.AreEqual(1, engine.GetGraph().GetEdges().Count());
    }

    [TestMethod]
    public void Build_ValidReferencesAsset_ReturnsTrue()
    {
        var assetGraph = TestGraphs.BuildAssetGraph();
        var codeGraph = TestGraphs.BuildCodeGraph();

        var engine = new CodeAssetGraphEngine(assetGraph, codeGraph);

        string json = """
        {
            "schemaVersion": 1,
            "edges": [
                {
                    "sourceNodeId": "code-a",
                    "targetNodeId": "asset-b",
                    "relationship": "ReferencesAsset",
                    "codeFilePath": "Assets/Player.cs",
                    "sites": []
                }
            ],
            "diagnostics": []
        }
        """;

        bool result = engine.Build(json);

        Assert.IsTrue(result);
        Assert.HasCount(1, engine.GetGraph().GetEdges());
    }

    [TestMethod]
    public void Build_InvalidRelationship_ReturnsFalse()
    {
        var assetGraph = TestGraphs.BuildAssetGraph();
        var codeGraph = TestGraphs.BuildCodeGraph();

        var engine = new CodeAssetGraphEngine(assetGraph, codeGraph);

        string json = """
        {
            "schemaVersion": 1,
            "edges": [
                {
                    "sourceNodeId": "asset-a",
                    "targetNodeId": "code-a",
                    "relationship": "ReferencesAsset",
                    "sites": []
                }
            ],
            "diagnostics": []
        }
        """;

        bool result = engine.Build(json);

        Assert.IsFalse(result);
        Assert.HasCount(0, engine.GetGraph().GetEdges());
    }

    [TestMethod]
    public void Build_MissingNode_ReturnsFalse()
    {
        var assetGraph = TestGraphs.BuildAssetGraph();
        var codeGraph = TestGraphs.BuildCodeGraph();

        var engine = new CodeAssetGraphEngine(assetGraph, codeGraph);

        string json = """
        {
            "schemaVersion": 1,
            "edges": [
                {
                    "sourceNodeId": "code-a",
                    "targetNodeId": "asset-missing",
                    "relationship": "ReferencesAsset",
                    "sites": []
                }
            ],
            "diagnostics": []
        }
        """;

        bool result = engine.Build(json);

        Assert.IsFalse(result);
        Assert.HasCount(0, engine.GetGraph().GetEdges());
    }

    [TestMethod]
    public void Build_ValidLoadsAsset_ReturnsTrue()
    {
        var assetGraph = TestGraphs.BuildAssetGraph();
        var codeGraph = TestGraphs.BuildCodeGraph();

        var engine = new CodeAssetGraphEngine(assetGraph, codeGraph);

        string json = """
        {
            "schemaVersion": 1,
            "edges": [
                {
                    "sourceNodeId": "code-a",
                    "targetNodeId": "asset-b",
                    "relationship": "LoadsAsset",
                    "codeFilePath": "Assets/Player.cs",
                    "sites": [
                        {
                            "kind": "Resources.Load",
                            "member": "Game.Player.Fire",
                            "line": 12,
                            "lookupKey": "Prefabs/Bullet",
                            "editorOnly": false
                        }
                    ]
                }
            ],
            "diagnostics": []
        }
        """;

        bool result = engine.Build(json);

        Assert.IsTrue(result);
        Assert.HasCount(1, engine.GetGraph().GetEdges());

        var edge = engine.GetGraph().GetEdges().Single();

        Assert.AreEqual("LoadsAsset", edge.Relationship);
        Assert.AreEqual("Resources.Load", edge.Sites[0].Kind);
        Assert.AreEqual("Prefabs/Bullet", edge.Sites[0].LookupKey);
    }
}