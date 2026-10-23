using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CodeGraphExtractor.Tests.Unit;

[TestClass]
public sealed class RuntimeCodeAssetEdgeTests
{
    [TestMethod]
    [DataRow("not-json")]
    [DataRow("{}")]
    [DataRow("{\"schemaVersion\":1}")]
    public void InvalidOptionalObservationsDoNotBlockTheStaticGraph(string invalidCapture)
    {
        var projectPath = Path.Combine(Path.GetTempPath(), "invalid-runtime-edges-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(UnityProjectPaths.GetDataDirectory(projectPath));
        try
        {
            File.WriteAllText(UnityProjectPaths.GetRuntimeAssetReferencesPath(projectPath), invalidCapture);
            var staticEdge = new CodeAssetEdge("code", "asset", CodeAssetRelationships.LoadsAsset, "Assets/Consumer.cs", []);
            var staticDocument = new CodeAssetEdgeDocument(1, [staticEdge], []);
            var codeGraph = RoslynCodeGraphBuilder.BuildCodeGraph([], projectPath, CancellationToken.None);
            var result = RuntimeCodeAssetEdgeImporter.MergeObservedEdges(staticDocument, [], projectPath, "scan", [], codeGraph, CancellationToken.None);
            Assert.AreEqual(staticEdge, result.Edges.Single());
            Assert.AreEqual("InvalidRuntimeCapture", result.Diagnostics.Single().Code);
        }
        finally { Directory.Delete(projectPath, recursive: true); }
    }

    [TestMethod]
    [DataRow("none")]
    [DataRow("source")]
    [DataRow("scan")]
    [DataRow("provider")]
    [DataRow("defines")]
    [DataRow("buildTarget")]
    [DataRow("compilerInput")]
    [DataRow("legacyFormat")]
    public void ImportsObservedTargetsOnlyWhenTheScanSourceAndCompilationStillMatch(string change)
    {
        var projectPath = Path.Combine(Path.GetTempPath(), "runtime-edges-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(projectPath, "Assets"));
        try
        {
            var sourcePath = Path.Combine(projectPath, "Assets", "Consumer.cs");
            const string source = "#if ALTERNATE\nclass OtherConsumer\n#else\nclass Consumer\n#endif\n{\n void Load() {\n  var key = System.Environment.GetEnvironmentVariable(\"ASSET\");\n }\n}";
            File.WriteAllText(sourcePath, source);
            var providerPath = Path.Combine(projectPath, "Assets", "KeyProvider.cs");
            File.WriteAllText(providerPath, "class KeyProvider { }");
            var runtimeReferences = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path));
            var compilation = CSharpCompilation.Create("Assembly-CSharp", [CSharpSyntaxTree.ParseText(source, path: sourcePath)], runtimeReferences,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var codeGraph = RoslynCodeGraphBuilder.BuildCodeGraph([compilation], projectPath, CancellationToken.None);
            Directory.CreateDirectory(UnityProjectPaths.GetDataDirectory(projectPath));
            var manifestPath = UnityProjectPaths.GetCompilationManifestPath(projectPath);
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(new
            {
                activeBuildTarget = "StandaloneWindows64",
                assemblies = new[] { new { sourceFiles = new[] { sourcePath, providerPath }, defines = Array.Empty<string>() } }
            }));
            var compilerInputPath = Path.Combine(projectPath, "compiler.rsp");
            File.WriteAllText(compilerInputPath, "/define:CAPTURE");
            const string targetGuid = "11111111111111111111111111111111";
            AssetIdentity[] assets = [new AssetIdentity(targetGuid, "Assets/Target.prefab")];
            var capture = new UnityRuntimeAssetData(3, projectPath, "scan-hash", RuntimeCaptureSnapshot.ReadAssetStamp(projectPath, assets),
                new[] { sourcePath, providerPath }.Select(path => new UnityRuntimeSourceHash(UnityProjectPaths.ToProjectRelativePath(projectPath, path),
                    Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant())).ToArray(),
                [new("Resources.Load", "computed/key", targetGuid, "Assets/Consumer.cs",
                    Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(sourcePath))).ToLowerInvariant(), 8, 3)], [],
                RuntimeCaptureSnapshot.ReadCompilationManifestHash(projectPath),
                [new(compilerInputPath, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(compilerInputPath))).ToLowerInvariant())]);
            var captureJson = JsonSerializer.SerializeToNode(capture, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })!;
            if (change == "legacyFormat")
            {
                captureJson["schemaVersion"] = 2;
                captureJson.AsObject().Remove("compilationManifestSha256");
                captureJson.AsObject().Remove("compilationInputHashes");
            }
            File.WriteAllText(UnityProjectPaths.GetRuntimeAssetReferencesPath(projectPath),
                captureJson.ToJsonString());
            if (change == "source") File.AppendAllText(sourcePath, "// modified");
            if (change == "provider") File.AppendAllText(providerPath, "// key provider changed");
            if (change is "defines" or "buildTarget")
            {
                var manifest = JsonNode.Parse(File.ReadAllText(manifestPath))!;
                if (change == "buildTarget") manifest["activeBuildTarget"] = "Android";
                else
                {
                    manifest["assemblies"]![0]!["defines"] = new JsonArray("ALTERNATE");
                    compilation = compilation.RemoveAllSyntaxTrees().AddSyntaxTrees(CSharpSyntaxTree.ParseText(source,
                        new CSharpParseOptions(preprocessorSymbols: ["ALTERNATE"]), sourcePath));
                    codeGraph = RoslynCodeGraphBuilder.BuildCodeGraph([compilation], projectPath, CancellationToken.None);
                    Assert.AreEqual("OtherConsumer", codeGraph.Nodes.Single().Name);
                }
                File.WriteAllText(manifestPath, manifest.ToJsonString());
            }
            if (change == "compilerInput") File.WriteAllText(compilerInputPath, "/define:CHANGED");

            var document = RuntimeCodeAssetEdgeImporter.MergeObservedEdges(new CodeAssetEdgeDocument(1, [], []), [compilation], projectPath,
                change == "scan" ? "different-scan" : "scan-hash", assets, codeGraph, CancellationToken.None);

            if (change != "none")
            {
                Assert.IsEmpty(document.Edges);
                var expectedDiagnostic = change switch
                {
                    "scan" or "legacyFormat" => "StaleRuntimeCapture",
                    "source" or "provider" => "StaleRuntimeSource",
                    _ => "StaleRuntimeCompilation"
                };
                Assert.AreEqual(expectedDiagnostic, document.Diagnostics.Single().Code);
                return;
            }
            var edge = document.Edges.Single();
            Assert.AreEqual(codeGraph.Nodes.Single().Id, edge.SourceNodeId);
            Assert.AreEqual(targetGuid, edge.TargetNodeId);
            Assert.AreEqual("Runtime.Resources.Load", edge.Sites.Single().Kind);
            Assert.AreEqual("M:Consumer.Load", edge.Sites.Single().Member);
        }
        finally { Directory.Delete(projectPath, recursive: true); }
    }
}
