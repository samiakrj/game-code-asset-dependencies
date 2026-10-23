namespace CodeGraphExtractor.Tests.Integration;

[TestClass]
public sealed class ExtendedCodeAssetEdgeIntegrationTests
{
    [TestMethod]
    public void ExtendedUnityFixture_IncludesPackagesScriptsScenesAndBundleCandidatesWithoutPlayMode()
    {
        var projectPath = Environment.GetEnvironmentVariable("CODE_ASSET_EXTENDED_FIXTURE_PROJECT_PATH");
        if (string.IsNullOrWhiteSpace(projectPath)) Assert.Inconclusive("Set CODE_ASSET_EXTENDED_FIXTURE_PROJECT_PATH to the prepared project-coverage fixture.");
        var scanPath = Path.Combine(UnityProjectPaths.GetDataDirectory(projectPath), "extended-fixture-assets.json");
        var extraction = new UnityEditorCodeGraphExtractor().ExtractCodeGraphWithAssetEdges(projectPath, scanPath);
        var paths = CodeAssetEdgeExtractor.ReadAssetIdentities(File.ReadAllBytes(scanPath)).ToDictionary(asset => asset.Guid, asset => asset.Path);
        const string packagePath = "Packages/com.gamedev.asset-dependency-visualizer/";
        Assert.IsTrue(paths.Values.Contains(packagePath + "package.json"));
        Assert.IsTrue(paths.Values.Contains(packagePath + "Runtime/RuntimeAssetObservations.cs"));
        Assert.IsTrue(extraction.CodeGraph.Nodes.Any(node => node.Declarations.Any(declaration => declaration.FilePath.StartsWith(packagePath, StringComparison.Ordinal))));
        Assert.IsTrue(extraction.CodeGraph.FileEdges.Any(edge => edge.SourceFilePath.EndsWith("/ExtendedRuntimeLoadFixture.cs", StringComparison.Ordinal)
            && edge.TargetFilePath == packagePath + "Runtime/RuntimeAssetObservations.cs"));
        Assert.IsTrue(extraction.CodeAssetEdges.Edges.Any(edge => paths.GetValueOrDefault(edge.SourceNodeId) == packagePath + "Runtime/RuntimeAssetObservations.cs"
            && edge.Sites.Any(site => site.Kind == "ScriptFile")));
        Assert.IsTrue(extraction.CodeAssetEdges.Edges.Any(edge => paths.GetValueOrDefault(edge.TargetNodeId) == packagePath + "package.json"
            && edge.Sites.Any(site => site.Kind == "SerializedField" && site.PropertyPath == "packageAsset")));

        (CodeAssetEdge Edge, CodeAssetReferenceSite Site)[] ReadSites(string member) => extraction.CodeAssetEdges.Edges
            .SelectMany(edge => edge.Sites.Where(site => site.Member == "M:ExtendedProjectLoadFixture." + member).Select(site => (edge, site))).ToArray();
        void RequireTarget(string member, string filename, bool potential = false)
        {
            var sites = ReadSites(member);
            Assert.IsTrue(sites.Any(reference => paths[reference.Edge.TargetNodeId].EndsWith("/" + filename, StringComparison.Ordinal)
                && (reference.Site.IsPotential == true) == potential), $"Missing {member} -> {filename}, potential={potential}.");
        }
        RequireTarget("LoadSceneByName", "Menu.unity");
        RequireTarget("LoadSceneByIndex", "Game.unity");
        RequireTarget("LoadSavedSceneName", "Game.unity");
        RequireTarget("LoadSavedSceneIndex", "Game.unity");
        RequireTarget("LoadComputedScene(System.String)", "Menu.unity", true);
        RequireTarget("LoadComputedScene(System.String)", "Game.unity", true);
        Assert.IsFalse(ReadSites("LoadComputedScene(System.String)").Any(reference => paths[reference.Edge.TargetNodeId].EndsWith("/Disabled.unity", StringComparison.Ordinal)));
        RequireTarget("LoadBundledPrefab", "Primary.prefab", true);
        RequireTarget("LoadAllBundledPrefabs", "Primary.prefab", true);
        RequireTarget("LoadBundledSpriteAsync", "Icon.png", true);
        RequireTarget("LoadPackageAsset", "package.json");
        Assert.IsTrue(extraction.CodeAssetEdges.Diagnostics.Any(diagnostic => diagnostic.Code == "BuiltinReferenceSkipped" && diagnostic.PropertyPath == "builtinSprite"));
        Assert.IsFalse(extraction.CodeAssetEdges.Diagnostics.Any(diagnostic => diagnostic.Code == "MissingAsset" && diagnostic.PropertyPath == "builtinSprite"));
        Assert.IsFalse(extraction.CodeAssetEdges.Diagnostics.Any(diagnostic => diagnostic.Code == "MissingSerializedField"
            && diagnostic.CodeNodeId?.EndsWith("::T:ExtendedProjectLoadFixture", StringComparison.Ordinal) == true));
    }

    [TestMethod]
    public void ExtendedUnityFixture_ResolvesAddressableLabelsAndKeySetsStatically()
    {
        var projectPath = Environment.GetEnvironmentVariable("CODE_ASSET_EXTENDED_FIXTURE_PROJECT_PATH");
        if (string.IsNullOrWhiteSpace(projectPath)) Assert.Inconclusive("Set CODE_ASSET_EXTENDED_FIXTURE_PROJECT_PATH to the prepared Addressables fixture.");
        var scanPath = Path.Combine(UnityProjectPaths.GetDataDirectory(projectPath), "extended-fixture-assets.json");
        var extraction = new UnityEditorCodeGraphExtractor().ExtractCodeGraphWithAssetEdges(projectPath, scanPath);
        var paths = CodeAssetEdgeExtractor.ReadAssetIdentities(File.ReadAllBytes(scanPath)).ToDictionary(asset => asset.Guid, asset => asset.Path);
        string[] ReadStaticTargets(string member) => extraction.CodeAssetEdges.Edges.Where(edge => edge.Sites.Any(site =>
                site.Member == "M:ExtendedAssetLinkFixture." + member && site.Kind.StartsWith("Addressables.", StringComparison.Ordinal)))
            .Select(edge => Path.GetFileName(paths[edge.TargetNodeId])).Order(StringComparer.Ordinal).ToArray();
        CollectionAssert.AreEqual(new[] { "Primary.prefab", "Secondary.prefab" }, ReadStaticTargets("LoadBySavedLabel"));
        CollectionAssert.AreEqual(new[] { "Primary.prefab" }, ReadStaticTargets("LoadBySavedLabels"));
        CollectionAssert.AreEqual(new[] { "Primary.prefab", "Secondary.prefab" }, ReadStaticTargets("LoadBySeveralAddresses"));
        CollectionAssert.AreEqual(new[] { "Primary.prefab" }, ReadStaticTargets("LoadFromKeyHelper"));
        CollectionAssert.AreEqual(new[] { "Primary.prefab" }, ReadStaticTargets("LoadAddressableAsObject"));
        CollectionAssert.AreEqual(new[] { "TypedData.asset" }, ReadStaticTargets("LoadAddressableAsInterface"));
        Assert.IsEmpty(ReadStaticTargets("LoadByNullableLabels"));
        Assert.IsTrue(extraction.CodeAssetEdges.Edges.Any(edge => paths.TryGetValue(edge.TargetNodeId, out var assetPath) && assetPath.EndsWith("/Resource.prefab", StringComparison.Ordinal)
            && edge.Sites.Any(site => site.Kind == "Resources.Load" && site.IsPotential == true
                && site.Member == "M:ExtendedRuntimeLoadFixture.Awake")), "Computed Resources keys should have static candidate edges without executing Awake.");
    }

    [TestMethod]
    public void ExtendedUnityFixture_ResolvesConfiguredAndObservedReferences()
    {
        var projectPath = Environment.GetEnvironmentVariable("CODE_ASSET_EXTENDED_FIXTURE_PROJECT_PATH");
        if (string.IsNullOrWhiteSpace(projectPath)) Assert.Inconclusive("Set CODE_ASSET_EXTENDED_FIXTURE_PROJECT_PATH to the prepared Addressables/runtime fixture.");
        var scanPath = Path.Combine(UnityProjectPaths.GetDataDirectory(projectPath), "extended-fixture-assets.json");
        var extraction = new UnityEditorCodeGraphExtractor().ExtractCodeGraphWithAssetEdges(projectPath, scanPath);
        var paths = CodeAssetEdgeExtractor.ReadAssetIdentities(File.ReadAllBytes(scanPath)).ToDictionary(asset => asset.Guid, asset => asset.Path);
        var references = extraction.CodeAssetEdges.Edges.SelectMany(edge => edge.Sites.Select(site => (Edge: edge, Site: site))).ToArray();
        void RequireSite(string kind, string? property, string targetName) => Assert.IsTrue(references.Any(reference => reference.Site.Kind == kind
            && (property is null || reference.Site.PropertyPath == property) && paths[reference.Edge.TargetNodeId].EndsWith(targetName, StringComparison.Ordinal)),
                $"Missing {kind} at {property}, targeting {targetName}.");
        RequireSite("AssetReference", "addressablePrefab", "/Primary.prefab");
        RequireSite("AssetReference", "hiddenAddressable", "/Primary.prefab");
        RequireSite("LazyAssetReference", "lazyPrefab", "/Primary.prefab");
        RequireSite("SerializedField", "action.prefab", "/Primary.prefab");
        RequireSite("SerializedField", "alias.prefab", "/Primary.prefab");
        RequireSite("SerializedField", "genericSlot.prefab", "/Primary.prefab");
        RequireSite("Resources.Load", "primary.resourceKey", "/Resource.prefab");
        RequireSite("Resources.Load", "<ResourceKey>k__BackingField", "/Resource.prefab");
        RequireSite("AssetReference.LoadAssetAsync", "addressablePrefab", "/Primary.prefab");
        RequireSite("Addressables.LoadAssetAsync", null, "/Primary.prefab");
        RequireSite("Addressables.LoadAssetAsync", null, "/Icon.png");
        RequireSite("Addressables.LoadAssetsAsync", null, "/Primary.prefab");
        RequireSite("Addressables.LoadAssetsAsync", null, "/Secondary.prefab");
        foreach (var api in new[] { "Load", "LoadAll", "LoadAsync" }) RequireSite("Runtime.Resources." + api, null, "/Resource.prefab");
        RequireSite("Runtime.Addressables.LoadAssetAsync", null, "/Primary.prefab");
        Assert.IsFalse(references.Any(reference => reference.Site.PropertyPath == "secondary.resourceKey"));
        foreach (var member in new[] { "LoadNestedGetterResource", "LoadExpressionPropertyResource", "LoadGenericResource" })
            Assert.IsTrue(references.Any(reference => reference.Site.Member == "M:ExtendedAssetLinkFixture." + member
                && reference.Site.Kind == "Resources.Load"));
        Assert.IsFalse(references.Any(reference => reference.Site.Member == "M:ExtendedAssetLinkFixture.LoadWrongGenericResource"));
        Assert.IsFalse(references.Any(reference => reference.Site.Member == "M:ExtendedAssetLinkFixture.LoadInvalidComponent"));
        Assert.HasCount(1, extraction.CodeAssetEdges.Diagnostics.Where(diagnostic => diagnostic.Code == "AmbiguousAssetLoad").ToArray());
        Assert.IsFalse(extraction.CodeAssetEdges.Diagnostics.Any(diagnostic => diagnostic.Code is "MissingSerializedField" or "UnsupportedSerializedStructure" or "StaleRuntimeCapture"));
        Assert.AreEqual(CodeGraphJsonSerializer.SerializeCodeGraph(new UnityEditorCodeGraphExtractor().ExtractCodeGraph(projectPath)),
            CodeGraphJsonSerializer.SerializeCodeGraph(extraction.CodeGraph));
    }
}
