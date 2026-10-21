using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CodeGraphExtractor.Tests.Unit;

[TestClass]
public sealed class CodeAssetEdgeTests
{
    private const string OwnerGuid = "11111111111111111111111111111111";
    private const string BulletGuid = "22222222222222222222222222222222";
    private const string IconGuid = "33333333333333333333333333333333";
    private const string EnemyGuid = "55555555555555555555555555555555";
    private const string BossGuid = "66666666666666666666666666666666";
    private const string GameObjectType = "UnityEngine.CoreModule::UnityEngine.GameObject";
    private const string Texture2DType = "UnityEngine.CoreModule::UnityEngine.Texture2D";
    private static readonly MetadataReference[] RuntimeReferences = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path)).ToArray();
    private static readonly Lazy<MetadataReference> EngineReference = new(() => CompileMetadataReference("UnityEngine.CoreModule", """
        namespace UnityEngine {
            public class Object { }
            public class MonoBehaviour : Object { }
            public class GameObject : Object { }
            public class Texture2D : Object { }
            public class ResourceRequest : Object { }
            public class Component : Object { }
            public sealed class SerializeField : System.Attribute { }
            public static class Resources {
                public static Object Load(string path) => null;
                public static Object Load(string path, System.Type systemTypeInstance) => null;
                public static T Load<T>(string path) where T : Object => null;
                public static ResourceRequest LoadAsync<T>(string path) where T : Object => null;
                public static T[] LoadAll<T>(string path) where T : Object => null;
            }
        }
        """, RuntimeReferences));
    private static readonly Lazy<MetadataReference> EditorReference = new(() => CompileMetadataReference("UnityEditor.CoreModule", """
        namespace UnityEditor { public static class AssetDatabase {
            public static T LoadAssetAtPath<T>(string path) where T : UnityEngine.Object => null;
        } }
        """, RuntimeReferences.Append(EngineReference.Value)));

    private static MetadataReference CompileMetadataReference(string assemblyName, string sourceText, IEnumerable<MetadataReference> references)
    {
        var compilation = CSharpCompilation.Create(assemblyName, [CSharpSyntaxTree.ParseText(sourceText)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var assemblyStream = new MemoryStream();
        var compilationResult = compilation.Emit(assemblyStream);
        Assert.IsTrue(compilationResult.Success, string.Join(Environment.NewLine, compilationResult.Diagnostics));
        return MetadataReference.CreateFromImage(assemblyStream.ToArray());
    }

    private static (CodeGraph Graph, IReadOnlyList<SerializedCodeField> Fields, IReadOnlyList<CodeAssetLoadReference> Loads) CollectCodeFacts() =>
        CollectCodeFacts(
        [
            ("Assets/BaseWeapon.cs", "class BaseWeapon : UnityEngine.MonoBehaviour { public UnityEngine.Texture2D icon; }"),
            ("Assets/Weapon.cs", """
                using UnityEngine;
                using R = UnityEngine.Resources;
                class Weapon : BaseWeapon {
                    public GameObject projectile;
                    public GameObject[] variants;
                    public System.Collections.Generic.List<GameObject> projectiles;
                    void Load(string path) {
                        R.Load<GameObject>("Bullet"); R.LoadAsync<GameObject>("Bullet"); R.Load("Bullet"); R.Load(path);
                        UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Icon.png");
                        OtherResources.Load("Bullet");
                    }
                    void LoadGeneric<T>() where T : Object { R.Load<T>("Bullet"); }
                }
                static class OtherResources { public static void Load(string path) { } }
                """)
        ]);

    private static (CodeGraph Graph, IReadOnlyList<SerializedCodeField> Fields, IReadOnlyList<CodeAssetLoadReference> Loads) CollectCodeFacts(
        (string Path, string Source)[] sources)
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), "code-asset-edge-test");
        var compilation = CSharpCompilation.Create("Assembly-CSharp", sources.Select(source =>
            CSharpSyntaxTree.ParseText(source.Source, path: Path.Combine(projectRoot, source.Path))),
            RuntimeReferences.Append(EngineReference.Value).Append(EditorReference.Value),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        UnityEditorCodeGraphExtractor.ThrowIfCompilationHasErrors([compilation], CancellationToken.None);
        var codeGraph = RoslynCodeGraphBuilder.BuildCodeGraph([compilation], projectRoot, CancellationToken.None);
        string? GetCodeNodeId(ISymbol symbol) => symbol is INamedTypeSymbol namedType
            ? RoslynCodeGraphBuilder.CreateTypeId(namedType.OriginalDefinition) : null;
        var collectedReferences = RoslynCodeAssetReferenceCollector.CollectAssetReferences([compilation], projectRoot, GetCodeNodeId, CancellationToken.None);
        return (codeGraph, collectedReferences.Fields, collectedReferences.References);
    }

    private static AssetIdentity[] CreateAssets() =>
        [new(OwnerGuid, "Assets/Player.prefab"), new(BulletGuid, "Assets/Resources/Bullet.prefab"), new(IconGuid, "Assets/Icon.png")];

    private static UnityCodeAssetReferenceData CreateReferenceData() => new(1, "unused", "unused",
        [new(OwnerGuid, ["UnityEngine.CoreModule::UnityEngine.GameObject"]),
         new(BulletGuid, ["UnityEngine.CoreModule::UnityEngine.GameObject"]),
         new(IconGuid, ["UnityEngine.CoreModule::UnityEngine.Texture2D"])],
        [new(OwnerGuid, "UnityAssembly:Assembly-CSharp::T:Weapon", "Assets/Weapon.cs", "Player[0]#0")],
        [new(OwnerGuid, "UnityAssembly:Assembly-CSharp::T:Weapon", "projectile", BulletGuid, "Player[0]#0", "projectile"),
         new(OwnerGuid, "UnityAssembly:Assembly-CSharp::T:Weapon", "projectile", BulletGuid, "Player[1]#0", "projectile"),
         new(OwnerGuid, "UnityAssembly:Assembly-CSharp::T:BaseWeapon", "icon", IconGuid, "Player[0]#0", "icon")], []);

    [TestMethod]
    public void CollectsBoundLoadsAndSupportedSerializedFieldsWithLocations()
    {
        var codeFacts = CollectCodeFacts();
        Assert.HasCount(4, codeFacts.Fields);
        Assert.HasCount(6, codeFacts.Loads);
        Assert.IsTrue(codeFacts.Fields.Any(field => field.FieldName == "icon" && field.Location.FilePath == "Assets/BaseWeapon.cs"));
        Assert.IsTrue(codeFacts.Loads.Any(load => load.LookupKey is null));
        Assert.IsTrue(codeFacts.Loads.Any(load => load.HasDynamicTypeFilter));
        Assert.IsTrue(codeFacts.Loads.All(load => load.Location.Line > 0 && load.Location.Column > 0));
    }

    [TestMethod]
    public void WritesOnlyCrossEdgesUsingOriginalIdsAndPreservesCodeGraphJson()
    {
        var codeFacts = CollectCodeFacts();
        var originalCodeJson = CodeGraphJsonSerializer.SerializeCodeGraph(codeFacts.Graph);
        var edgeDocument = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), codeFacts.Graph, CreateReferenceData(), codeFacts.Fields, codeFacts.Loads);
        Assert.AreEqual(originalCodeJson, CodeGraphJsonSerializer.SerializeCodeGraph(codeFacts.Graph));
        using var codeDocument = JsonDocument.Parse(originalCodeJson);
        Assert.AreEqual(1, codeDocument.RootElement.GetProperty("schemaVersion").GetInt32());
        using var edgeJson = JsonDocument.Parse(CodeGraphJsonSerializer.SerializeCodeAssetEdges(edgeDocument));
        Assert.IsFalse(edgeJson.RootElement.TryGetProperty("nodes", out _));
        var assetGuids = CreateAssets().Select(asset => asset.Guid).ToHashSet();
        var codeNodeIds = codeFacts.Graph.Nodes.Select(node => node.Id).ToHashSet();
        Assert.IsTrue(edgeDocument.Edges.All(edge => (assetGuids.Contains(edge.SourceNodeId) && codeNodeIds.Contains(edge.TargetNodeId))
            || (codeNodeIds.Contains(edge.SourceNodeId) && assetGuids.Contains(edge.TargetNodeId))));
    }

    [TestMethod]
    public void PreservesInheritedDeclarationsAndDistinctInstanceEvidence()
    {
        var codeFacts = CollectCodeFacts();
        var referenceData = CreateReferenceData();
        var edgeDocument = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), codeFacts.Graph,
            referenceData with { SerializedReferences = referenceData.SerializedReferences.Concat(referenceData.SerializedReferences).ToArray() }, codeFacts.Fields, []);
        var inheritedEdge = edgeDocument.Edges.Single(edge => edge.SourceNodeId.EndsWith("::T:BaseWeapon", StringComparison.Ordinal));
        Assert.AreEqual("Assets/BaseWeapon.cs", inheritedEdge.CodeFilePath);
        Assert.AreEqual(IconGuid, inheritedEdge.TargetNodeId);
        var configuredEdge = edgeDocument.Edges.Single(edge => edge.Relationship == CodeAssetRelationships.ReferencesAsset && edge.TargetNodeId == BulletGuid);
        Assert.HasCount(2, configuredEdge.Sites);
        Assert.HasCount(2, configuredEdge.Sites.Select(site => site.ObjectPath).Distinct().ToArray());
    }

    [TestMethod]
    public void DoesNotInventCodeReferencesFromCoLocatedAssets()
    {
        var codeFacts = CollectCodeFacts();
        var edgeDocument = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), codeFacts.Graph,
            CreateReferenceData() with { SerializedReferences = [] }, codeFacts.Fields, []);
        Assert.HasCount(1, edgeDocument.Edges);
        Assert.AreEqual(CodeAssetRelationships.UsesScript, edgeDocument.Edges[0].Relationship);
    }

    [TestMethod]
    public void DiagnosesAmbiguousAndDynamicLoadsWithoutGuessingTargets()
    {
        var codeFacts = CollectCodeFacts();
        const string duplicateGuid = "44444444444444444444444444444444";
        var assets = CreateAssets().Append(new AssetIdentity(duplicateGuid, "Assets/Other/Resources/Bullet.prefab")).ToArray();
        var referenceData = CreateReferenceData();
        referenceData = referenceData with { AssetTypes = referenceData.AssetTypes.Append(new(duplicateGuid, ["UnityEngine.CoreModule::UnityEngine.GameObject"])).ToArray() };
        var edgeDocument = CodeAssetEdgeExtractor.BuildEdgeDocument(assets, codeFacts.Graph, referenceData, codeFacts.Fields, codeFacts.Loads);
        Assert.IsTrue(edgeDocument.Diagnostics.Any(diagnostic => diagnostic.Code == "AmbiguousAssetLoad"));
        Assert.IsTrue(edgeDocument.Diagnostics.Any(diagnostic => diagnostic.Code == "DynamicAssetPath"));
        Assert.IsTrue(edgeDocument.Diagnostics.Any(diagnostic => diagnostic.Code == "DynamicTypeFilter"));
        var loadEdge = edgeDocument.Edges.Single(edge => edge.Relationship == CodeAssetRelationships.LoadsAsset);
        Assert.AreEqual(IconGuid, loadEdge.TargetNodeId);
        Assert.IsTrue(loadEdge.Sites.Single().EditorOnly);
    }

    [TestMethod]
    public void MissingTargetsProduceDiagnosticsWithoutDanglingEdges()
    {
        var codeFacts = CollectCodeFacts();
        var edgeDocument = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets().Where(asset => asset.Guid != BulletGuid).ToArray(),
            codeFacts.Graph, CreateReferenceData(), codeFacts.Fields, codeFacts.Loads);
        Assert.IsTrue(edgeDocument.Diagnostics.Any(diagnostic => diagnostic.Code == "MissingAsset"));
        Assert.IsFalse(edgeDocument.Edges.Any(edge => edge.SourceNodeId == BulletGuid || edge.TargetNodeId == BulletGuid));
        Assert.Throws<InvalidDataException>(() => CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), codeFacts.Graph,
            CreateReferenceData() with { ScriptReferences = [new("missing", codeFacts.Graph.Nodes[0].Id, "Assets/Weapon.cs", "Player")] }, codeFacts.Fields, []));
    }

    [TestMethod]
    [DataRow("{}")]
    [DataRow("{\"items\":[{\"_guid\":\"invalid\",\"_path\":\"Assets/A.prefab\"}]}")]
    [DataRow("{\"items\":[{\"_guid\":\"11111111111111111111111111111111\",\"_path\":\"../A.prefab\"}]}")]
    public void RejectsMalformedAssetScans(string assetJson) =>
        Assert.Throws<InvalidDataException>(() => CodeAssetEdgeExtractor.ReadAssetIdentities(Encoding.UTF8.GetBytes(assetJson)));

    [TestMethod]
    public async Task CancelledEdgeExportPreservesExistingFile()
    {
        var outputDirectory = Path.Combine(Path.GetTempPath(), "code-asset-edges-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outputDirectory);
        var outputPath = Path.Combine(outputDirectory, "edges.json");
        try
        {
            await File.WriteAllTextAsync(outputPath, "original");
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                CodeGraphJsonSerializer.WriteCodeAssetEdgesToFileAsync(new CodeAssetEdgeDocument(1, [], []), outputPath, cancellation.Token));
            Assert.AreEqual("original", await File.ReadAllTextAsync(outputPath));
            Assert.HasCount(1, Directory.GetFiles(outputDirectory));
        }
        finally { File.Delete(outputPath); Directory.Delete(outputDirectory); }
    }

    [TestMethod]
    public void ReportsLoadsInLambdasLocalFunctionsAndStaticImportsAgainstTheDeclaringMember()
    {
        var codeFacts = CollectCodeFacts([("Assets/Spawner.cs", """
            using System;
            using UnityEngine;
            using static UnityEngine.Resources;
            class Spawner : MonoBehaviour {
                Func<GameObject> loader = () => Resources.Load<GameObject>("Bullet");
                void Spawn() {
                    GameObject LoadLocal() => Load<GameObject>("Bullet");
                    Action load = () => Load("Bullet", typeof(GameObject));
                }
            }
            """)]);
        CollectionAssert.AreEquivalent(new[] { "F:Spawner.loader", "M:Spawner.Spawn", "M:Spawner.Spawn" },
            codeFacts.Loads.Select(load => load.Member).ToArray());
        Assert.IsTrue(codeFacts.Loads.All(load => load.RequestedType == GameObjectType && load.LookupKey == "Bullet"));
    }

    [TestMethod]
    public void LinksResourcesLoadAllToEveryMatchingAssetInTheFolderAndItsSubfolders()
    {
        var codeFacts = CollectCodeFacts([("Assets/Wave.cs", """
            using UnityEngine;
            class Wave : MonoBehaviour {
                void Start() { Resources.LoadAll<GameObject>("Enemies/"); Resources.LoadAll<GameObject>("Missing"); }
            }
            """)]);
        AssetIdentity[] assets =
        [
            new(EnemyGuid, "Assets/Resources/Enemies/Grunt.prefab"), new(BossGuid, "Assets/Resources/Enemies/Bosses/Boss.prefab"),
            new(IconGuid, "Assets/Resources/Enemies/Icon.png"), new(BulletGuid, "Assets/Resources/EnemiesExtra/Other.prefab")
        ];
        var referenceData = new UnityCodeAssetReferenceData(1, "unused", "unused",
            [new(EnemyGuid, [GameObjectType]), new(BossGuid, [GameObjectType]), new(IconGuid, [Texture2DType]), new(BulletGuid, [GameObjectType])], [], [], []);
        var edgeDocument = CodeAssetEdgeExtractor.BuildEdgeDocument(assets, codeFacts.Graph, referenceData, codeFacts.Fields, codeFacts.Loads);
        CollectionAssert.AreEquivalent(new[] { EnemyGuid, BossGuid }, edgeDocument.Edges.Select(edge => edge.TargetNodeId).ToArray());
        Assert.IsTrue(edgeDocument.Edges.All(edge => edge.Sites.Single().Kind == "Resources.LoadAll"));
        var diagnostic = edgeDocument.Diagnostics.Single();
        Assert.AreEqual("UnresolvedAssetLoad", diagnostic.Code);
        Assert.AreEqual(3, diagnostic.Line);
    }

    [TestMethod]
    public void ResolvesComponentTypedLoadsThroughTheRootComponentTypesExportedByUnity()
    {
        var codeFacts = CollectCodeFacts([("Assets/Turret.cs", """
            using UnityEngine;
            class Turret : MonoBehaviour { void Start() { Resources.Load<Turret>("Bullet"); } }
            """)]);
        var referenceData = CreateReferenceData() with
        {
            AssetTypes = [new(OwnerGuid, [GameObjectType]), new(BulletGuid, [GameObjectType, "Assembly-CSharp::Turret"]), new(IconGuid, [Texture2DType])],
            ScriptReferences = [], SerializedReferences = []
        };
        var edgeDocument = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), codeFacts.Graph, referenceData, codeFacts.Fields, codeFacts.Loads);
        Assert.AreEqual(BulletGuid, edgeDocument.Edges.Single().TargetNodeId);
        Assert.IsEmpty(edgeDocument.Diagnostics);
    }

    [TestMethod]
    public void CollectsSerializedAutoPropertyBackingFieldsAndFieldsOfSerializableClasses()
    {
        var codeFacts = CollectCodeFacts([("Assets/Loadout.cs", """
            using UnityEngine;
            [System.Serializable] public class WeaponSlot { public GameObject prefab; [SerializeField] private Texture2D icon; public int count; }
            public class Loadout : MonoBehaviour {
                [field: SerializeField] public GameObject Pickup { get; private set; }
                public WeaponSlot primary;
                public GameObject Computed => null;
                public readonly GameObject ignored;
            }
            """)]);
        CollectionAssert.AreEquivalent(new[] { "Loadout.<Pickup>k__BackingField", "WeaponSlot.icon", "WeaponSlot.prefab" },
            codeFacts.Fields.Select(field => field.CodeNodeId[(field.CodeNodeId.LastIndexOf(':') + 1)..] + "." + field.FieldName).ToArray());
        Assert.AreEqual(4, codeFacts.Fields.Single(field => field.FieldName == "<Pickup>k__BackingField").Location.Line);
    }

    [TestMethod]
    public void OmitsAbsentValuesAndNormalizesEmptyStringsWrittenByUnity()
    {
        var codeFacts = CollectCodeFacts();
        var referenceData = CreateReferenceData() with { Diagnostics = [new("MissingScript", "Missing component", OwnerGuid, "", "", "")] };
        var edgeDocument = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), codeFacts.Graph, referenceData, codeFacts.Fields, codeFacts.Loads);
        var unityDiagnostic = edgeDocument.Diagnostics.Single(diagnostic => diagnostic.Code == "MissingScript");
        Assert.AreEqual(new CodeAssetDiagnostic("MissingScript", "Missing component", OwnerGuid), unityDiagnostic);
        var edgeJson = CodeGraphJsonSerializer.SerializeCodeAssetEdges(edgeDocument);
        Assert.IsFalse(edgeJson.Contains(": null", StringComparison.Ordinal), edgeJson);
        Assert.IsFalse(edgeJson.Contains("\"\"", StringComparison.Ordinal), edgeJson);
    }
}
