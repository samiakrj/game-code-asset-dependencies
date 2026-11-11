namespace GraphEngine.Tests.Unit;

using GraphEngine.CodeAsset;
using GraphEngine.Tests.TestSupport;

[TestClass]
public class GraphDiagnosticTests
{
    [TestMethod]
    public void Build_WithDiagnostics_StoresDiagnostics()
    {
        var engine = new CodeAssetGraphEngine(
            TestGraphs.BuildAssetGraph(),
            TestGraphs.BuildCodeGraph()
        );

        string json = """
        {
            "schemaVersion": 1,
            "edges": [],
            "diagnostics": [
                {
                    "code": "PotentialAssetLoad",
                    "message": "Asset target depends on execution.",
                    "codeNodeId": "code-a",
                    "codeFilePath": "Assets/Player.cs",
                    "line": 18
                }
            ]
        }
        """;

        Assert.IsTrue(engine.Build(json));

        var diagnostics = engine.GetGraph().GetDiagnostics().ToList();

        Assert.HasCount(1, diagnostics);

        var diagnostic = diagnostics[0];

        Assert.AreEqual("PotentialAssetLoad", diagnostic.Code);
        Assert.AreEqual("Asset target depends on execution.", diagnostic.Message);
        Assert.AreEqual("code-a", diagnostic.CodeNodeId);
        Assert.AreEqual("Assets/Player.cs", diagnostic.CodeFilePath);
        Assert.AreEqual(18, diagnostic.Line);
    }

    [TestMethod]
    public void Build_NoDiagnostics_ReturnsEmpty()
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
        Assert.IsEmpty(engine.GetGraph().GetDiagnostics());
    }

    [TestMethod]
    public void AddDiagnostic_StoresMultipleDiagnostics()
    {
        var graph = new CodeAssetGraph();

        graph.AddDiagnostic(new CodeAssetDiagnostic
        {
            Code = "PotentialAssetLoad",
            Message = "Possible dependency"
        });

        graph.AddDiagnostic(new CodeAssetDiagnostic
        {
            Code = "UnresolvedAsset",
            Message = "Could not resolve asset"
        });

        Assert.HasCount(2, graph.GetDiagnostics());
    }

    [TestMethod]
    public void Build_WithPotentialSite_PreservesUncertainty()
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
                    "targetNodeId": "asset-b",
                    "relationship": "LoadsAsset",
                    "sites": [
                        {
                            "kind": "Addressables.LoadAssetAsync",
                            "lookupKey": "projectiles/bullet",
                            "isPotential": true,
                            "editorOnly": false
                        }
                    ]
                }
            ],
            "diagnostics": []
        }
        """;

        Assert.IsTrue(engine.Build(json));

        var edge = engine.GetGraph().GetEdges().Single();

        Assert.HasCount(1, edge.Sites);
        Assert.IsTrue(edge.Sites[0].IsPotential);
        Assert.IsFalse(edge.Sites[0].EditorOnly);
        Assert.AreEqual("projectiles/bullet", edge.Sites[0].LookupKey);
    }
}
