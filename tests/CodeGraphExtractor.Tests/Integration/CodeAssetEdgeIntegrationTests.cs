using AssetGraphBuilder = GraphEngine.Asset.AssetGraphEngine;
using CodeGraphBuilder = GraphEngine.Code.CodeGraphEngine;

namespace CodeGraphExtractor.Tests.Integration;

/// <summary>
/// Compares edges extracted from a Unity project prepared by <c>CodeAssetLinkFixtureSetup.CreateAndVerify</c>
/// with the checked-in expectation. Asset GUIDs differ per project, so they are replaced by asset paths first.
/// </summary>
[TestClass]
public sealed class CodeAssetEdgeIntegrationTests
{
    private const string FixtureProjectVariable = "CODE_ASSET_FIXTURE_PROJECT_PATH";

    [TestMethod]
    public void CodeAssetLinkFixture_MatchesExpectedEdges()
    {
        var projectPath = Environment.GetEnvironmentVariable(FixtureProjectVariable);
        if (string.IsNullOrWhiteSpace(projectPath))
            Assert.Inconclusive($"Set {FixtureProjectVariable} to a Unity project prepared by the code-to-asset fixture.");
        projectPath = Path.GetFullPath(projectPath);
        var assetGraphPath = Path.Combine(UnityProjectPaths.GetDataDirectory(projectPath), "fixture-assets.json");
        var extractor = new UnityEditorCodeGraphExtractor();

        var (codeGraph, codeAssetEdges) = extractor.ExtractCodeGraphWithAssetEdges(projectPath, assetGraphPath);

        var codeGraphJson = CodeGraphJsonSerializer.SerializeCodeGraph(codeGraph);
        Assert.AreEqual(CodeGraphJsonSerializer.SerializeCodeGraph(extractor.ExtractCodeGraph(projectPath)), codeGraphJson,
            "Edge export must not change the code graph.");
        Assert.IsTrue(new CodeGraphBuilder().Build(codeGraphJson), "CodeGraphEngine rejected the code graph.");
        Assert.IsTrue(new AssetGraphBuilder().Build(File.ReadAllText(assetGraphPath)), "AssetGraphEngine rejected the asset graph.");

        var assetPathsByGuid = CodeAssetEdgeExtractor.ReadAssetIdentities(File.ReadAllBytes(assetGraphPath))
            .ToDictionary(asset => asset.Guid, asset => asset.Path, StringComparer.OrdinalIgnoreCase);
        // Keep this golden file independent of package versions; project-wide coverage has semantic checks.
        var fixtureEdges = codeAssetEdges with
        {
            Edges = codeAssetEdges.Edges.Where(edge => edge.CodeFilePath.StartsWith("Assets/CodeAssetLinks/", StringComparison.Ordinal)
                && edge.Sites.Any(site => site.Kind != "ScriptFile")).ToArray(),
            Diagnostics = codeAssetEdges.Diagnostics.Where(diagnostic => diagnostic.CodeFilePath?.StartsWith("Assets/CodeAssetLinks/", StringComparison.Ordinal) == true
                || diagnostic.AssetGuid is { } guid && assetPathsByGuid.GetValueOrDefault(guid)?.StartsWith("Assets/CodeAssetLinks/", StringComparison.Ordinal) == true).ToArray()
        };
        var actualJson = CodeGraphJsonSerializer.SerializeCodeAssetEdges(ReplaceAssetGuidsWithPaths(fixtureEdges, assetPathsByGuid));
        var repositoryRoot = FindRepositoryRoot();
        var resultsDirectory = Path.Combine(repositoryRoot, "TestResults", "CodeAssetEdges");
        Directory.CreateDirectory(resultsDirectory);
        File.WriteAllText(Path.Combine(resultsDirectory, "actual-code-asset-edges.json"), actualJson);
        var expectedJson = File.ReadAllText(Path.Combine(repositoryRoot, "tests", "CodeGraphFixtures", "CodeAssetLinks.expected-edges.json"));
        Assert.AreEqual(expectedJson.ReplaceLineEndings("\n"), actualJson.ReplaceLineEndings("\n"),
            $"See {resultsDirectory} for the actual normalized edges.");
    }

    private static CodeAssetEdgeDocument ReplaceAssetGuidsWithPaths(CodeAssetEdgeDocument edgeDocument, IReadOnlyDictionary<string, string> assetPathsByGuid)
    {
        string? ToPath(string? nodeId) => nodeId is not null && assetPathsByGuid.TryGetValue(nodeId, out var assetPath) ? assetPath : nodeId;
        var edges = edgeDocument.Edges.Select(edge => edge with
            {
                SourceNodeId = ToPath(edge.SourceNodeId)!, TargetNodeId = ToPath(edge.TargetNodeId)!,
                Sites = edge.Sites.Select(site => site with { OwnerAssetGuid = ToPath(site.OwnerAssetGuid) })
                    .OrderBy(site => site.OwnerAssetGuid, StringComparer.Ordinal).ThenBy(site => site.ObjectPath, StringComparer.Ordinal)
                    .ThenBy(site => site.PropertyPath, StringComparer.Ordinal).ThenBy(site => site.Member, StringComparer.Ordinal)
                    .ThenBy(site => site.Line).ThenBy(site => site.Column).ToArray()
            })
            .OrderBy(edge => edge.SourceNodeId, StringComparer.Ordinal).ThenBy(edge => edge.TargetNodeId, StringComparer.Ordinal)
            .ThenBy(edge => edge.Relationship, StringComparer.Ordinal).ToArray();
        var diagnostics = edgeDocument.Diagnostics.Select(diagnostic => diagnostic with { AssetGuid = ToPath(diagnostic.AssetGuid) })
            .OrderBy(diagnostic => diagnostic.Code, StringComparer.Ordinal).ThenBy(diagnostic => diagnostic.AssetGuid, StringComparer.Ordinal)
            .ThenBy(diagnostic => diagnostic.CodeNodeId, StringComparer.Ordinal).ThenBy(diagnostic => diagnostic.Line)
            .ThenBy(diagnostic => diagnostic.PropertyPath, StringComparer.Ordinal).ToArray();
        return edgeDocument with { Edges = edges, Diagnostics = diagnostics };
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "GraphEngine.slnx"))) return directory.FullName;
        throw new DirectoryNotFoundException("Could not find the repository root.");
    }
}
