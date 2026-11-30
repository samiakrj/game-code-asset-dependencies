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
            public class ScriptableObject : Object { }
            public class MonoBehaviour : Object { }
            public class GameObject : Object { }
            public class Texture2D : Object { }
            public class ResourceRequest : Object { }
            public class Component : Object { }
            public sealed class SerializeField : System.Attribute { }
            public sealed class SerializeReference : System.Attribute { }
            public static class Resources {
                public static Object Load(string path) => null;
                public static Object Load(string path, System.Type systemTypeInstance) => null;
                public static T Load<T>(string path) where T : Object => null;
                public static ResourceRequest LoadAsync<T>(string path) where T : Object => null;
                public static T[] LoadAll<T>(string path) where T : Object => null;
            }
        }
        namespace UnityEngine.SceneManagement { public static class SceneManager {
            public static void LoadScene(string name) { }
            public static void LoadScene(int index) { }
            public static object LoadSceneAsync(string name) => null;
            public static object LoadSceneAsync(int index) => null;
        } }
        """, RuntimeReferences));
    private static readonly Lazy<MetadataReference> EditorReference = new(() => CompileMetadataReference("UnityEditor.CoreModule", """
        namespace UnityEditor { public static class AssetDatabase {
            public static T LoadAssetAtPath<T>(string path) where T : UnityEngine.Object => null;
        } }
        """, RuntimeReferences.Append(EngineReference.Value)));
    private static readonly Lazy<MetadataReference> AddressablesReference = new(() => CompilePackageSourceReference("""
        namespace UnityEngine.AddressableAssets {
            [System.Serializable] public class AssetReference {
                public AssetReference(string guid) { }
                public object RuntimeKey => null;
                public T LoadAssetAsync<T>() where T : UnityEngine.Object => null;
                public bool SetEditorAsset(UnityEngine.Object value) => true;
            }
            [System.Serializable] public class AssetLabelReference {
                public string labelString { get; set; }
                public object RuntimeKey => labelString;
            }
            public static class Addressables {
                public enum MergeMode { None = 0, UseFirst = 0, Union = 1, Intersection = 2 }
                public static T LoadAssetAsync<T>(object key) => default;
                public static T[] LoadAssetsAsync<T>(object key, System.Action<T> callback) => null;
                public static T[] LoadAssetsAsync<T>(System.Collections.IEnumerable keys, System.Action<T> callback, MergeMode mode) => null;
                public static UnityEngine.GameObject InstantiateAsync(object key) => null;
                public static object LoadSceneAsync(object key) => null;
                public static string GetKey() => "Bullet";
                public static readonly string FixedKey = "Bullet";
                public static readonly string ChangedKey = "Bullet";
                static Addressables() { ChangedKey = "Other"; }
            }
        }
        """, RuntimeReferences.Append(EngineReference.Value)));
    private static readonly Lazy<MetadataReference> BundleReference = new(() => CompileMetadataReference("UnityEngine.AssetBundleModule", """
        namespace UnityEngine {
            public class AssetBundle : Object {
                public static AssetBundle LoadFromFile(string path) => null;
                public static AssetBundleCreateRequest LoadFromFileAsync(string path) => null;
                public T LoadAsset<T>(string name) where T : Object => null;
                public T LoadAssetAsync<T>(string name) where T : Object => null;
                public T[] LoadAllAssets<T>() where T : Object => null;
                public T[] LoadAssetWithSubAssets<T>(string name) where T : Object => null;
            }
            public class AssetBundleCreateRequest { public AssetBundle assetBundle => null; }
        }
        """, RuntimeReferences.Append(EngineReference.Value)));

    private static MetadataReference CompilePackageSourceReference(string source, IEnumerable<MetadataReference> references)
    {
        var path = Path.Combine(Path.GetTempPath(), "code-asset-edge-test", "Library", "PackageCache", "com.unity.addressables@1.21.21", "Runtime", "Addressables.cs");
        var compilation = CSharpCompilation.Create("Unity.Addressables", [CSharpSyntaxTree.ParseText(source, path: path)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        UnityEditorCodeGraphExtractor.ThrowIfCompilationHasErrors([compilation], CancellationToken.None);
        return compilation.ToMetadataReference();
    }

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
            RuntimeReferences.Append(EngineReference.Value).Append(EditorReference.Value).Append(AddressablesReference.Value).Append(BundleReference.Value),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        return CollectCodeFacts([compilation], projectRoot);
    }

    private static (CodeGraph Graph, IReadOnlyList<SerializedCodeField> Fields, IReadOnlyList<CodeAssetLoadReference> Loads) CollectCodeFacts(
        IReadOnlyList<CSharpCompilation> compilations, string projectRoot)
    {
        UnityEditorCodeGraphExtractor.ThrowIfCompilationHasErrors(compilations, CancellationToken.None);
        var codeGraph = RoslynCodeGraphBuilder.BuildCodeGraph(compilations, projectRoot, CancellationToken.None);
        string? GetCodeNodeId(ISymbol symbol) => symbol is INamedTypeSymbol namedType
            ? RoslynCodeGraphBuilder.CreateTypeId(namedType.OriginalDefinition) : null;
        var collectedReferences = RoslynCodeAssetReferenceCollector.CollectAssetReferences(compilations, projectRoot, GetCodeNodeId, CancellationToken.None);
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
    [DataRow("var keys = new[] { \"actors\" }; keys[0] = \"primary\";")]
    [DataRow("var keys = new System.Collections.Generic.List<string> { \"actors\" }; keys.Add(\"primary\");")]
    [DataRow("var keys = new[] { \"actors\" }; Mutate(keys);")]
    public void DoesNotGuessAddressableKeysFromMutatedOrEscapedCollections(string initialization)
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", $$"""
            using UnityEngine;
            using UnityEngine.AddressableAssets;
            class Spawner : MonoBehaviour {
                void Mutate(object keys) { }
                void Load() {
                    {{initialization}}
                    Addressables.LoadAssetsAsync<GameObject>(keys, null, Addressables.MergeMode.Union);
                }
            }
            """)]);
        var data = new UnityCodeAssetReferenceData(2, "unused", "unused", [], [], [], [], [new(BulletGuid, ["actors"], [GameObjectType])], []);
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), facts.Graph, data, facts.Fields, facts.Loads);
        Assert.IsEmpty(document.Edges);
        Assert.AreEqual("DynamicAssetPath", document.Diagnostics.Single().Code);
    }

    [TestMethod]
    public void UsesTheFirstMatchingKeyAndKeepsDifferentSubassetLocationsSeparate()
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", """
            using UnityEngine;
            using UnityEngine.AddressableAssets;
            class Spawner : MonoBehaviour {
                void Load() {
                    Addressables.LoadAssetsAsync<GameObject>(new[] { "missing", "actors" }, null, Addressables.MergeMode.UseFirst);
                    Addressables.LoadAssetsAsync<GameObject>(new[] { "sprites[first]", "sprites[second]" }, null, Addressables.MergeMode.Intersection);
                }
            }
            """)]);
        var data = new UnityCodeAssetReferenceData(2, "unused", "unused", [], [], [], [],
            [new(BulletGuid, ["actors"], [GameObjectType]), new(IconGuid, ["sprites[first]"], [GameObjectType]),
             new(IconGuid, ["sprites[second]"], [GameObjectType])], []);
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), facts.Graph, data, [], facts.Loads);
        Assert.AreEqual(BulletGuid, document.Edges.Single().TargetNodeId);
        Assert.AreEqual("UnresolvedAssetLoad", document.Diagnostics.Single().Code);
    }

    [TestMethod]
    [DataRow("\"actors/\" + selectedName")]
    [DataRow("$\"actors/{selectedName}\"")]
    [DataRow("string.Join(\"/\", new[] { \"actors\", selectedName })")]
    [DataRow("string.Concat(\"actors/\", selectedName)")]
    [DataRow("string.Concat(str1: selectedName, str0: \"actors/\")")]
    [DataRow("string.Join(value: new[] { \"actors\", selectedName }, separator: \"/\")")]
    [DataRow("selectPrimary ? \"actors/primary\" : \"actors/secondary\"")]
    [DataRow("selectedName switch { \"first\" => \"actors/primary\", _ => \"actors/secondary\" }")]
    public void FindsStaticallyConstrainedPossibleTargetsWithoutRunningTheGame(string keyExpression)
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", $$"""
            using UnityEngine;
            using UnityEngine.AddressableAssets;
            class Spawner : MonoBehaviour {
                void Load(string selectedName, bool selectPrimary) {
                    Addressables.LoadAssetAsync<GameObject>({{keyExpression}});
                }
            }
            """)]);
        var data = new UnityCodeAssetReferenceData(2, "unused", "unused", [], [], [], [],
            [new(BulletGuid, ["actors/primary"], [GameObjectType]), new(OwnerGuid, ["actors/secondary"], [GameObjectType]),
             new(IconGuid, ["actors/icon"], [Texture2DType])], []);
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), facts.Graph, data, [], facts.Loads);
        CollectionAssert.AreEquivalent(new[] { BulletGuid, OwnerGuid }, document.Edges.Select(edge => edge.TargetNodeId).ToArray());
        Assert.IsTrue(document.Edges.All(edge => edge.Sites.Single().IsPotential == true));
        Assert.AreEqual("PotentialAssetLoad", document.Diagnostics.Single().Code);
    }

    [TestMethod]
    public void ReplacesTheEdgesOfAKeyThatMatchesTooManyAssetsWithOneDiagnostic()
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", """
            using UnityEngine;
            using UnityEngine.AddressableAssets;
            class Spawner : MonoBehaviour {
                void Load(string selectedName) { Addressables.LoadAssetAsync<GameObject>("actors/" + selectedName); }
            }
            """)]);
        var guids = Enumerable.Range(0, CodeAssetEdgeExtractor.MaxPotentialTargets + 1).Select(index => index.ToString("x32")).ToArray();
        var data = new UnityCodeAssetReferenceData(2, "unused", "unused", [], [], [], [],
            guids.Select(guid => new UnityAddressableAsset(guid, ["actors/" + guid], [GameObjectType])).ToArray(), []);
        var assets = guids.Select(guid => new AssetIdentity(guid, $"Assets/{guid}.prefab")).ToArray();
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument(assets, facts.Graph, data, [], facts.Loads);
        Assert.IsEmpty(document.Edges);
        Assert.AreEqual("BroadAssetKey", document.Diagnostics.Single().Code);
    }

    [TestMethod]
    public void ResolvesSceneNamesBuildIndicesAndStaticSceneCandidates()
    {
        var facts = CollectCodeFacts([("Assets/SceneLoader.cs", """
            using UnityEngine.SceneManagement;
            class SceneLoader {
                int GetSceneIndex() => 1;
                void Load(int selectedIndex) {
                    SceneManager.LoadScene("Game");
                    SceneManager.LoadSceneAsync(1);
                    SceneManager.LoadScene(selectedIndex);
                    SceneManager.LoadScene(GetSceneIndex());
                    SceneManager.LoadScene("NotInBuildSettings");
                }
            }
            """)]);
        AssetIdentity[] assets = [new(OwnerGuid, "Assets/Menu.unity"), new(BulletGuid, "Packages/com.example.scenes/Game.unity")];
        var data = new UnityCodeAssetReferenceData(2, "unused", "unused", [], [], [], [], BuildScenes:
            [new(OwnerGuid, "Assets/Menu.unity", 0), new(BulletGuid, "Packages/com.example.scenes/Game.unity", 1)]);
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument(assets, facts.Graph, data, [], facts.Loads);
        var game = document.Edges.Single(edge => edge.TargetNodeId == BulletGuid);
        Assert.HasCount(4, game.Sites);
        Assert.HasCount(1, game.Sites.Where(site => site.IsPotential == true).ToArray());
        Assert.IsTrue(document.Edges.Single(edge => edge.TargetNodeId == OwnerGuid).Sites.Single().IsPotential);
        Assert.IsTrue(document.Diagnostics.Any(diagnostic => diagnostic.Code == "UnresolvedSceneLoad"));
    }

    [TestMethod]
    public void ResolvesBundleReceiversAssetNamesAndLoadAllWithoutExecutingBundles()
    {
        var facts = CollectCodeFacts([("Assets/BundleLoader.cs", """
            using UnityEngine;
            class BundleLoader {
                void Load() {
                    var actors = AssetBundle.LoadFromFile("cache/actors");
                    actors.LoadAsset<GameObject>("Bullet");
                    actors.LoadAllAssets<GameObject>();
                    var request = AssetBundle.LoadFromFileAsync("cache/icons");
                    request.assetBundle.LoadAssetAsync<Texture2D>("Icon.png");
                }
            }
            """)]);
        var data = CreateReferenceData() with { ScriptReferences = [], SerializedReferences = [], AssetBundles =
            [new("actors", BulletGuid, "Assets/Resources/Bullet.prefab", [GameObjectType]), new("icons", IconGuid, "Assets/Icon.png", [Texture2DType])] };
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), facts.Graph, data, [], facts.Loads);
        Assert.HasCount(2, document.Edges);
        Assert.HasCount(2, document.Edges.Single(edge => edge.TargetNodeId == BulletGuid).Sites);
        Assert.IsTrue(document.Edges.SelectMany(edge => edge.Sites).All(site => site.IsPotential == true));
        Assert.IsTrue(facts.Loads.Any(reference => reference.BundleName == "icons"));
    }

    [TestMethod]
    public void UnknownTypeFiltersKeepTheKnownAssetAsAPotentialDependency()
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", """
            using UnityEngine;
            class Spawner : MonoBehaviour { T Load<T>() where T : Object { return Resources.Load<T>("Bullet"); } }
            """)]);
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), facts.Graph, CreateReferenceData() with
            { ScriptReferences = [], SerializedReferences = [] }, facts.Fields, facts.Loads);
        Assert.AreEqual(BulletGuid, document.Edges.Single().TargetNodeId);
        Assert.IsTrue(document.Edges.Single().Sites.Single().IsPotential);
        Assert.AreEqual("DynamicTypeFilter", document.Diagnostics.Single().Code);
    }

    [TestMethod]
    public void UnconstrainedExternalKeysRemainExplicitWithoutCreatingAllToAllEdges()
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", """
            using UnityEngine;
            using UnityEngine.AddressableAssets;
            class Spawner : MonoBehaviour { void Load(string serverKey) { Addressables.LoadAssetAsync<GameObject>(serverKey); } }
            """)]);
        var data = new UnityCodeAssetReferenceData(2, "unused", "unused", [], [], [], [], [new(BulletGuid, ["actors"], [GameObjectType])], []);
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), facts.Graph, data, [], facts.Loads);
        Assert.IsEmpty(document.Edges);
        Assert.AreEqual("DynamicAssetPath", document.Diagnostics.Single().Code);
    }

    [TestMethod]
    public void ResolvesKnownCallerKeysForSideEffectLoadHelpers()
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", """
            using UnityEngine;
            using UnityEngine.AddressableAssets;
            class Spawner {
                void Start(int selectedHat) {
                    SetHat(string.Format("Hat{0:00}", selectedHat));
                    SetHat("Hat04");
                    SetHat("Hat05");
                }
                void SetHat(string key) { Addressables.InstantiateAsync(key); }
            }
            """)]);
        var data = CreateReferenceData() with { ScriptReferences = [], SerializedReferences = [], AddressableAssets =
            [new(BulletGuid, ["Hat00"], [GameObjectType]), new(OwnerGuid, ["Hat04"], [GameObjectType]), new(IconGuid, ["Hat05"], [GameObjectType])] };
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), facts.Graph, data, [], facts.Loads);
        Assert.HasCount(3, document.Edges);
        Assert.IsTrue(document.Edges.SelectMany(edge => edge.Sites).All(site => site.IsPotential == true));
        Assert.IsFalse(document.Diagnostics.Any(diagnostic => diagnostic.Code == "DynamicAssetPath"));
    }

    [TestMethod]
    public void DoesNotInferCallerKeysWhenTheParameterIsReassigned()
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", """
            using UnityEngine.AddressableAssets;
            class Spawner {
                void Start() { SetHat("Hat04"); }
                void SetHat(string key) { key = System.Console.ReadLine(); Addressables.InstantiateAsync(key); }
            }
            """)]);
        Assert.IsNull(facts.Loads.Single().KeyPattern);
    }

    [TestMethod]
    [DataRow("Hat{0:00}", "Hat04")]
    [DataRow("{{Hat}}/{0, 2:00}", "{Hat}/04")]
    [DataRow("{0}", null)]
    [DataRow("Hat{1}", null)]
    [DataRow("Hat{0", null)]
    public void BuildsFormatCandidatesOnlyForValidConstrainedFormats(string format, string? candidate)
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", $$"""
            using UnityEngine.AddressableAssets;
            class Spawner { void Load(int selectedHat) {
                Addressables.InstantiateAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    {{JsonSerializer.Serialize(format)}}, selectedHat));
            } }
            """)]);
        var pattern = facts.Loads.Single().KeyPattern;
        if (candidate is null) { Assert.IsNull(pattern); return; }
        Assert.IsNotNull(pattern);
        Assert.IsTrue(System.Text.RegularExpressions.Regex.IsMatch(candidate, pattern));
        Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch("UnrelatedAsset", pattern));
    }

    [TestMethod]
    public void DoesNotConfuseObjectFormattingWithAddressableKeyEvaluationOrIgnoreReferenceMutation()
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", $$"""
            using UnityEngine;
            using UnityEngine.AddressableAssets;
            class Spawner : MonoBehaviour {
                public static readonly AssetReference exposedReference = new AssetReference("{{BulletGuid}}");
                void Load() {
                    var prefab = new AssetReference("{{BulletGuid}}");
                    prefab.SetEditorAsset(null);
                    prefab.LoadAssetAsync<GameObject>();
                    exposedReference.LoadAssetAsync<GameObject>();
                    var label = new AssetLabelReference { labelString = "actors" };
                    Addressables.LoadAssetAsync<GameObject>(string.Concat("prefix/", label));
                    Addressables.LoadAssetAsync<GameObject>($"{label}");
                }
            }
            """)]);
        Assert.IsTrue(facts.Loads.All(load => load.LookupKey is null));
    }

    [TestMethod]
    public void ResolvesCollectionCopiesAndRejectsDynamicMergeModes()
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", """
            using UnityEngine;
            using UnityEngine.AddressableAssets;
            class Spawner : MonoBehaviour {
                void Load(Addressables.MergeMode unknownMode) {
                    var initialKeys = new[] { "actors" };
                    var keys = new System.Collections.Generic.List<string>(initialKeys) { "primary" };
                    var mode = Addressables.MergeMode.Intersection;
                    Addressables.LoadAssetsAsync<GameObject>(keys, null, mode);
                    Addressables.LoadAssetsAsync<GameObject>(new[] { "actors" }, null, unknownMode);
                }
            }
            """)]);
        var data = new UnityCodeAssetReferenceData(2, "unused", "unused", [], [], [], [],
            [new(BulletGuid, ["actors", "primary"], [GameObjectType]), new(IconGuid, ["actors"], [GameObjectType])], []);
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), facts.Graph, data, [], facts.Loads);
        Assert.AreEqual(BulletGuid, document.Edges.Single().TargetNodeId);
        Assert.AreEqual("DynamicMergeMode", document.Diagnostics.Single().Code);
    }

    [TestMethod]
    public void ResolvesNestedGenericLoadWrappersWithoutLosingTheirArgumentBindings()
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", """
            using UnityEngine;
            using UnityEngine.AddressableAssets;
            class Spawner : MonoBehaviour {
                static T LoadDirect<T>(string key) => Addressables.LoadAssetAsync<T>(key);
                static T LoadWrapped<T>(string key) => LoadDirect<T>(key);
                void Load() { LoadWrapped<GameObject>("actors/primary"); }
            }
            """)]);
        var load = facts.Loads.Single(reference => reference.Member == "M:Spawner.Load");
        Assert.AreEqual("actors/primary", load.LookupKey);
        Assert.AreEqual(GameObjectType, load.RequestedType);
    }

    [TestMethod]
    public void ResolvesLoadWrappersAcrossTransitiveSourceAssemblyReferences()
    {
        var projectRoot = Path.Combine(Path.GetTempPath(), "code-asset-edge-test");
        CSharpCompilation Compile(string name, string source, params CSharpCompilation[] references) => CSharpCompilation.Create(name,
            [CSharpSyntaxTree.ParseText(source, path: Path.Combine(projectRoot, "Assets", name + ".cs"))],
            RuntimeReferences.Append(EngineReference.Value).Concat(references.Select(reference => reference.ToMetadataReference())),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var direct = Compile("Direct", """
            using UnityEngine;
            public class Data<T> : ScriptableObject { }
            public static class DirectLoader {
                public static Object Fetch<T>(string key) => Resources.Load<Data<T>>(key);
            }
            """);
        var wrapper = Compile("Wrapper", """
            using UnityEngine;
            public static class WrappedLoader {
                public static Object FetchWrapped<T>(string key) => DirectLoader.Fetch<T>(key);
            }
            """, direct);
        var game = Compile("Game", """
            using UnityEngine;
            class Spawner {
                void Load() { WrappedLoader.FetchWrapped<GameObject>("Bullet"); }
            }
            """, wrapper);
        var facts = CollectCodeFacts([direct, wrapper, game], projectRoot);
        var load = facts.Loads.Single(reference => reference.Member == "M:Spawner.Load");
        Assert.AreEqual("Bullet", load.LookupKey);
        Assert.AreEqual("Direct::Data`1<" + GameObjectType + ">", load.RequestedType);
    }

    [TestMethod]
    [DataRow("GameObject", "UnityEngine.CoreModule::UnityEngine.GameObject", true)]
    [DataRow("Texture2D", "UnityEngine.CoreModule::UnityEngine.Texture2D", false)]
    [DataRow("string", "CoreLibrary::System.String", true)]
    [DataRow("int", "CoreLibrary::System.Int32", true)]
    [DataRow("System.DateTime", "CoreLibrary::System.DateTime", true)]
    [DataRow("System.TimeSpan", "CoreLibrary::System.TimeSpan", true)]
    [DataRow("System.Guid", "CoreLibrary::System.Guid", true)]
    public void KeepsConstructedGenericLoadTypesDistinct(string argumentType, string argumentIdentity, bool compatible)
    {
        var facts = CollectCodeFacts([("Assets/Data.cs", $$"""
            using UnityEngine;
            class Data<T> : ScriptableObject { }
            class SavedData : Data<{{(compatible ? argumentType : "GameObject")}}> { }
            class Spawner {
                void Load() { Resources.Load<Data<{{argumentType}}>>("Saved"); }
            }
            """)]);
        var load = facts.Loads.Single();
        Assert.AreEqual("Assembly-CSharp::Data`1<" + argumentIdentity + ">", load.RequestedType);
        Assert.IsTrue(facts.Graph.Nodes.Any(node => node.Id == "UnityAssembly:Assembly-CSharp::T:Data`1"));
        var data = new UnityCodeAssetReferenceData(2, "unused", "unused",
            [new(BulletGuid, ["Assembly-CSharp::SavedData", "Assembly-CSharp::Data`1<" + (compatible ? argumentIdentity : GameObjectType) + ">"])], [], [], []);
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument([new AssetIdentity(BulletGuid, "Assets/Resources/Saved.asset")],
            facts.Graph, data, facts.Fields, facts.Loads);
        Assert.HasCount(compatible ? 1 : 0, document.Edges);
    }

    [TestMethod]
    public void PreservesNestedAndArrayGenericTypeArgumentsAndRejectsOpenFilters()
    {
        var facts = CollectCodeFacts([("Assets/Data.cs", """
            using UnityEngine;
            class Outer<T> { public class Data<U> : ScriptableObject { } }
            class Spawner {
                void Load() { Resources.Load<Outer<GameObject>.Data<Texture2D[]>>("Saved"); }
                void LoadOpen<T>() { Resources.Load<Outer<GameObject>.Data<T[]>>("Saved"); }
                void LoadDynamic() { Resources.Load<Outer<GameObject>.Data<dynamic>>("Saved"); }
            }
            """)]);
        var closedLoad = facts.Loads.Single(load => load.Member == "M:Spawner.Load");
        Assert.AreEqual("Assembly-CSharp::Outer`1+Data`1<" + GameObjectType + "," + Texture2DType + "[]>", closedLoad.RequestedType);
        Assert.IsFalse(closedLoad.HasDynamicTypeFilter);
        var unresolvedLoads = facts.Loads.Where(load => load.Member != "M:Spawner.Load").ToArray();
        Assert.IsTrue(unresolvedLoads.All(load => load.RequestedType is null && load.HasDynamicTypeFilter));
    }

    [TestMethod]
    [DataRow("object", false)]
    [DataRow("IData", false)]
    [DataRow("IAssetProvider<Object>", true)]
    [DataRow("IAssetConsumer<GameObject>", true)]
    public void UsesExactOrPotentialAddressableTypesAccordingToTheirAssignability(string requestedType, bool potential)
    {
        var facts = CollectCodeFacts([("Assets/Data.cs", $$"""
            using UnityEngine;
            using UnityEngine.AddressableAssets;
            interface IData { }
            interface IAssetProvider<out T> { }
            interface IAssetConsumer<in T> { }
            class SavedData : ScriptableObject, IData, IAssetProvider<GameObject>, IAssetConsumer<Object> { }
            class Spawner {
                void Load() { Addressables.LoadAssetAsync<{{requestedType}}>("data"); }
                void AssignVariantInterfaces(SavedData data) {
                    IAssetProvider<Object> provider = data;
                    IAssetConsumer<GameObject> consumer = data;
                }
            }
            """)]);
        var data = new UnityCodeAssetReferenceData(2, "unused", "unused", [], [], [], [],
            [new(BulletGuid, ["data"], ["Assembly-CSharp::SavedData", "Assembly-CSharp::IData", "CoreLibrary::System.Object",
                "Assembly-CSharp::IAssetProvider`1<" + GameObjectType + ">",
                 "Assembly-CSharp::IAssetConsumer`1<UnityEngine.CoreModule::UnityEngine.Object>"])]);
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument([new AssetIdentity(BulletGuid, "Assets/Saved.asset")],
            facts.Graph, data, facts.Fields, facts.Loads);
        Assert.AreEqual(potential, document.Edges.Single().Sites.Single().IsPotential == true);
        if (potential) Assert.AreEqual("DynamicTypeFilter", document.Diagnostics.Single().Code);
        else Assert.IsEmpty(document.Diagnostics);
    }

    [TestMethod]
    public void ResolvesExpressionBodiedPropertiesAndBindsNestedGetterReceivers()
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", """
            using UnityEngine;
            [System.Serializable] class Keys {
                public string key;
                public string Key => key;
                public string BlockKey { get { return key; } }
                public string GetKey() => key;
            }
            [System.Serializable] class Settings { public Keys config; public Keys Config => config; }
            class Spawner : MonoBehaviour {
                public Keys config;
                public Settings settings;
                static string FixedKey => "Bullet";
                void Load() {
                    Resources.Load<GameObject>(FixedKey);
                    Resources.Load<GameObject>(config.Key);
                    Resources.Load<GameObject>(config.BlockKey);
                    Resources.Load<GameObject>(config.GetKey());
                    Resources.Load<GameObject>(settings.Config.key);
                }
            }
            """)]);
        Assert.AreEqual("Bullet", facts.Loads[0].LookupKey);
        Assert.IsTrue(facts.Loads.Skip(1).Take(3).All(load => load.FieldLookup == new CodeAssetFieldLookup("UnityAssembly:Assembly-CSharp::T:Spawner", "config.key")));
        Assert.AreEqual("settings.config.key", facts.Loads.Last().FieldLookup?.PropertyPath);
        var data = CreateReferenceData() with { ScriptReferences = [], SerializedReferences = [], SerializedValues =
            [new(OwnerGuid, "UnityAssembly:Assembly-CSharp::T:Spawner", "config.key", "Bullet", "Spawner[0]#0", "String"),
             new(OwnerGuid, "UnityAssembly:Assembly-CSharp::T:Spawner", "settings.config.key", "Bullet", "Spawner[0]#0", "String")] };
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), facts.Graph, data, facts.Fields, facts.Loads);
        Assert.HasCount(5, document.Edges.Single().Sites);
        Assert.IsEmpty(document.Diagnostics);
    }

    [TestMethod]
    [DataRow("string.Format(\"Prefabs/{0}\", \"Hero\")")]
    [DataRow("string.Format(arg0: \"Hero\", format: \"Prefabs/{0}\")")]
    [DataRow("string.Format(args: new object[] { \"Hero\" }, format: \"Prefabs/{0}\")")]
    [DataRow("string.Format(arg0: \"Hero\", provider: null, format: \"Prefabs/{0}\")")]
    [DataRow("string.Concat(str1: \"Hero\", str0: \"Prefabs/\")")]
    [DataRow("string.Join(value: new[] { \"Prefabs\", \"Hero\" }, separator: \"/\")")]
    public void BindsStringHelperArgumentsByParameter(string expression)
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", $$"""
            class Spawner { void Load() { UnityEngine.Resources.Load<UnityEngine.GameObject>({{expression}}); } }
            """)]);
        var assets = new[] { new AssetIdentity(BulletGuid, "Assets/Resources/Prefabs/Hero.prefab"),
            new AssetIdentity(OwnerGuid, "Assets/Resources/Hero.prefab") };
        var data = CreateReferenceData() with { ScriptReferences = [], SerializedReferences = [] };
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument(assets, facts.Graph, data, [], facts.Loads);
        Assert.AreEqual("Prefabs/Hero", facts.Loads.Single().LookupKey);
        Assert.AreEqual(BulletGuid, document.Edges.Single().TargetNodeId);
        Assert.IsEmpty(document.Diagnostics);
    }

    [TestMethod]
    public void ResolvesAddressableKeyHelpersAndLocalReferenceAliasesWithoutPlaying()
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", $$"""
            using UnityEngine;
            using UnityEngine.AddressableAssets;
            class Spawner : MonoBehaviour {
                public AssetLabelReference label;
                static string CreateKey(string name) => $"actors/{name}";
                void Load() {
                    var prefab = new AssetReference("{{BulletGuid}}");
                    prefab.LoadAssetAsync<GameObject>();
                    Addressables.LoadAssetAsync<GameObject>(CreateKey("primary"));
                    Addressables.LoadAssetAsync<GameObject>(string.Join("/", new[] { "actors", "primary" }));
                    var selectedLabel = label;
                    Addressables.LoadAssetsAsync<GameObject>(selectedLabel.RuntimeKey, null);
                }
            }
            """)]);
        Assert.AreEqual(BulletGuid, facts.Loads.Single(load => load.Api.StartsWith("AssetReference.", StringComparison.Ordinal)).LookupKey);
        Assert.HasCount(2, facts.Loads.Where(load => load.LookupKey == "actors/primary").ToArray());
        Assert.AreEqual("label", facts.Loads.Last().FieldLookup?.PropertyPath);
    }

    [TestMethod]
    [DataRow("Union", 2)]
    [DataRow("Intersection", 1)]
    [DataRow("UseFirst", 2)]
    public void ResolvesAddressableKeyCollectionsWithTheRequestedMergeMode(string mergeMode, int expectedCount)
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", $$"""
            using UnityEngine;
            using UnityEngine.AddressableAssets;
            class Spawner : MonoBehaviour {
                void Load() {
                    var keys = new System.Collections.Generic.List<string> { "actors", "primary" };
                    Addressables.LoadAssetsAsync<GameObject>(keys, null, Addressables.MergeMode.{{mergeMode}});
                }
            }
            """)]);
        var data = new UnityCodeAssetReferenceData(2, "unused", "unused", [], [], [], [],
            [new(BulletGuid, ["actors", "primary"], [GameObjectType]), new(IconGuid, ["actors"], [GameObjectType])], []);
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), facts.Graph, data, [], facts.Loads);
        Assert.HasCount(expectedCount, document.Edges);
        Assert.IsEmpty(document.Diagnostics);
    }

    [TestMethod]
    public void ResolvesSavedLabelCollectionsForEachOwnerWithoutMixingTheirKeys()
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", """
            using UnityEngine;
            using UnityEngine.AddressableAssets;
            class Spawner : MonoBehaviour {
                public AssetLabelReference[] labels;
                void Load() { Addressables.LoadAssetsAsync<GameObject>(labels, null, Addressables.MergeMode.Intersection); }
            }
            """)]);
        const string nodeId = "UnityAssembly:Assembly-CSharp::T:Spawner";
        var data = new UnityCodeAssetReferenceData(2, "unused", "unused", [], [], [], [],
            [new(BulletGuid, ["actors", "primary"], [GameObjectType]), new(IconGuid, ["actors", "secondary"], [GameObjectType])],
            [new(OwnerGuid, nodeId, "labels.Array.data[0]", "actors", "Player[0]", "AssetLabelReference"),
             new(OwnerGuid, nodeId, "labels.Array.data[1]", "primary", "Player[0]", "AssetLabelReference"),
             new(OwnerGuid, nodeId, "labels.Array.data[0]", "secondary", "Player[1]", "AssetLabelReference"),
             new(OwnerGuid, nodeId, "labels.Array.data[1]", "primary", "Player[1]", "AssetLabelReference")]);
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), facts.Graph, data, facts.Fields, facts.Loads);
        Assert.AreEqual(BulletGuid, document.Edges.Single().TargetNodeId);
        Assert.AreEqual("Player[0]", document.Edges.Single().Sites.Single().ObjectPath);
        Assert.AreEqual("UnresolvedAssetLoad", document.Diagnostics.Single().Code);
    }

    [TestMethod]
    public void CollectsAddressableCallsAndGuidBackedFields()
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", """
            using UnityEngine;
            using UnityEngine.AddressableAssets;
            class Spawner : MonoBehaviour {
                public AssetReference prefab;
                public string resourceKey;
                void Load() {
                    Addressables.LoadAssetAsync<GameObject>("projectile");
                    Addressables.LoadAssetsAsync<GameObject>("actors", null);
                    Addressables.InstantiateAsync("projectile");
                    prefab.LoadAssetAsync<GameObject>();
                    Resources.Load<GameObject>(resourceKey);
                }
            }
            """)]);
        Assert.HasCount(5, facts.Loads);
        Assert.HasCount(2, facts.Fields);
        Assert.AreEqual("prefab", facts.Loads.Single(load => load.Api == "AssetReference.LoadAssetAsync").FieldLookup!.PropertyPath);
        var data = new UnityCodeAssetReferenceData(2, "unused", "unused", [new(BulletGuid, [GameObjectType])], [], [], [],
            [new(BulletGuid, ["projectile", "actors", BulletGuid], [GameObjectType])],
            [new(OwnerGuid, "UnityAssembly:Assembly-CSharp::T:Spawner", "prefab", BulletGuid, "Player[0]", "AssetReference"),
             new(OwnerGuid, "UnityAssembly:Assembly-CSharp::T:Spawner", "resourceKey", "Bullet", "Player[0]", "String")]);
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), facts.Graph, data, facts.Fields, facts.Loads);
        Assert.HasCount(1, document.Edges);
        Assert.HasCount(5, document.Edges.Single().Sites);
        Assert.AreEqual(BulletGuid, document.Edges.Single().TargetNodeId);
        Assert.IsEmpty(document.Diagnostics);
    }

    [TestMethod]
    public void ResolvesFixedLocalsReadonlyStringsPureReturnsAndLoadWrappers()
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", """
            using UnityEngine;
            class Spawner : MonoBehaviour {
                static readonly string path = "Bullet";
                static string GetPath() => "Bullet";
                static GameObject LoadPrefab(string key) => Resources.Load<GameObject>(key);
                static T LoadTypedPrefab<T>(string key) where T : Object => Resources.Load<T>(key);
                GameObject Prefab { get { string getterKey = "Bullet"; return Resources.Load<GameObject>(getterKey); } }
                void Start() {
                    string key = "Bullet";
                    Resources.Load<GameObject>(key);
                    Resources.Load<GameObject>(path);
                    Resources.Load<GameObject>(GetPath());
                    LoadPrefab("Bullet");
                    LoadTypedPrefab<GameObject>("Bullet");
                }
            }
            """)]);
        Assert.HasCount(6, facts.Loads.Where(load => load.LookupKey == "Bullet").ToArray());
        Assert.IsTrue(facts.Loads.Where(load => load.LookupKey == "Bullet").All(load => !load.HasDynamicTypeFilter));
        Assert.HasCount(2, facts.Loads.Where(load => load.LookupKey is null).ToArray(), "Wrapper parameters remain dynamic for unknown callers.");
    }

    [TestMethod]
    public void ResolvesPureGettersFromReferencedPackageSource()
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", """
            using UnityEngine;
            using UnityEngine.AddressableAssets;
            class Spawner : MonoBehaviour { void Load() { Resources.Load<GameObject>(Addressables.GetKey()); } }
            """)]);
        Assert.AreEqual("Bullet", facts.Loads.Single().LookupKey);
    }

    [TestMethod]
    public void ResolvesStablePackageInitializersAndRejectsConstructorReassignments()
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", """
            using UnityEngine;
            using UnityEngine.AddressableAssets;
            class Spawner { void Load() {
                Resources.Load<GameObject>(Addressables.FixedKey);
                Resources.Load<GameObject>(Addressables.ChangedKey);
            } }
            """)]);
        Assert.HasCount(1, facts.Loads.Where(load => load.LookupKey == "Bullet").ToArray());
        Assert.HasCount(1, facts.Loads.Where(load => load.LookupKey is null).ToArray());
    }

    [TestMethod]
    public void AddressableScenesRequireSceneLoadingRatherThanObjectLoading()
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", """
            using UnityEngine;
            using UnityEngine.AddressableAssets;
            class Spawner : MonoBehaviour {
                void Load() { Addressables.LoadAssetAsync<Object>("main"); Addressables.LoadSceneAsync("main"); }
            }
            """)]);
        var data = new UnityCodeAssetReferenceData(2, "unused", "unused", [], [], [], [],
            [new(BulletGuid, ["main"], ["UnityEngine.CoreModule::UnityEngine.Object"])], []);
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument([new AssetIdentity(BulletGuid, "Assets/Main.unity")],
            facts.Graph, data, facts.Fields, facts.Loads);
        Assert.AreEqual("Addressables.LoadSceneAsync", document.Edges.Single().Sites.Single().Kind);
        Assert.AreEqual("UnresolvedAssetLoad", document.Diagnostics.Single().Code);
    }

    [TestMethod]
    public void UsesCatalogTypesForAddressablesAndCollectsPrivateManagedAssetReferences()
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", """
            using UnityEngine;
            using UnityEngine.AddressableAssets;
            class Spawner : MonoBehaviour {
                [SerializeReference] private AssetReference prefab;
                void Load() { Addressables.LoadAssetAsync<Spawner>("actor"); Resources.Load<Spawner>("Bullet"); }
            }
            """)]);
        Assert.AreEqual("prefab", facts.Fields.Single().FieldName);
        var data = new UnityCodeAssetReferenceData(2, "unused", "unused",
            [new(BulletGuid, [GameObjectType, "Assembly-CSharp::Spawner"])], [], [], [],
            [new(BulletGuid, ["actor"], [GameObjectType])], []);
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), facts.Graph, data, facts.Fields, facts.Loads);
        Assert.AreEqual("Resources.Load", document.Edges.Single().Sites.Single().Kind);
        Assert.AreEqual("UnresolvedAssetLoad", document.Diagnostics.Single().Code);
    }

    [TestMethod]
    public void DoesNotTreatReassignedLocalsOrConstructorAssignedReadonlyFieldsAsConstants()
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", """
            using UnityEngine;
            class Spawner : MonoBehaviour {
                static readonly string path = "Bullet";
                static Spawner() { Spawner.path = System.Environment.GetEnvironmentVariable("ASSET"); }
                void Start(string dynamicKey) {
                    string key = "Bullet";
                    (key, dynamicKey) = (dynamicKey, key);
                    Resources.Load<GameObject>(key);
                    Resources.Load<GameObject>(path);
                }
            }
            """)]);
        Assert.IsTrue(facts.Loads.All(load => load.LookupKey is null));
    }

    [TestMethod]
    public void CollectsGenericLeafFieldsAndKeepsAddressableKeysCaseSensitive()
    {
        var facts = CollectCodeFacts([("Assets/Slots.cs", """
            using UnityEngine;
            using UnityEngine.AddressableAssets;
            [System.Serializable] class Slot<T> { public T prefab; }
            class Spawner : MonoBehaviour { void Start() { Addressables.LoadAssetAsync<GameObject>("BULLET"); } }
            """)]);
        Assert.AreEqual("prefab", facts.Fields.Single().FieldName);
        var data = new UnityCodeAssetReferenceData(2, "unused", "unused", [new(BulletGuid, [GameObjectType])], [], [], [],
            [new(BulletGuid, ["bullet"], [GameObjectType])], []);
        var document = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), facts.Graph, data, facts.Fields, facts.Loads);
        Assert.IsEmpty(document.Edges);
        Assert.AreEqual("UnresolvedAssetLoad", document.Diagnostics.Single().Code);
    }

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
    public void DiagnosesAmbiguousAndDynamicLoadsAndMarksPossibleTargets()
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
        Assert.IsTrue(edgeDocument.Edges.Where(edge => edge.Relationship == CodeAssetRelationships.LoadsAsset
                && (edge.TargetNodeId == BulletGuid || edge.TargetNodeId == duplicateGuid))
            .All(edge => edge.Sites.All(site => site.IsPotential == true)));
        var loadEdge = edgeDocument.Edges.Single(edge => edge.Relationship == CodeAssetRelationships.LoadsAsset
            && edge.Sites.All(site => site.IsPotential != true));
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

    [TestMethod]
    [DataRow("resourceKey = \"Other\";", "resourceKey", "resourceKey")]
    [DataRow("resourceKey += \"Other\";", "resourceKey", "resourceKey")]
    [DataRow("SetKey(ref resourceKey);", "resourceKey", "resourceKey")]
    [DataRow("settings.resourceKey = \"Other\";", "settings.resourceKey", "settings.resourceKey")]
    [DataRow("ResourceKey = \"Other\";", "ResourceKey", "<ResourceKey>k__BackingField")]
    public void DoesNotResolveSavedKeysThatCodeCanChange(string assignment, string keyExpression, string propertyPath)
    {
        var facts = CollectCodeFacts([("Assets/Spawner.cs", $$"""
            using UnityEngine;
            [System.Serializable] class Settings { public string resourceKey; }
            class Spawner : MonoBehaviour {
                public string resourceKey;
                public Settings settings;
                [field: SerializeField] public string ResourceKey { get; set; }
                static void SetKey(ref string key) { key = "Other"; }
                void Load() { {{assignment}} Resources.Load<GameObject>({{keyExpression}}); }
            }
            """)]);
        var data = CreateReferenceData() with
        {
            ScriptReferences = [], SerializedReferences = [],
            SerializedValues = [new(OwnerGuid, "UnityAssembly:Assembly-CSharp::T:Spawner", propertyPath, "Bullet", "Player[0]", "String")]
        };

        var result = CodeAssetEdgeExtractor.BuildEdgeDocument(CreateAssets(), facts.Graph, data, facts.Fields, facts.Loads);

        Assert.IsEmpty(result.Edges);
        Assert.IsTrue(result.Diagnostics.Any(diagnostic => diagnostic.Code == "DynamicAssetPath"));
    }
}
