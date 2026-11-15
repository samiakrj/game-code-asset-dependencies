# Code-to-asset edge resolution

Code-to-asset edges connect the existing asset and code nodes.

![UsesScript connects an asset to code. ReferencesAsset and LoadsAsset connect code to an asset.](../images/graph-relationships.svg)

| Relationship | Direction | Meaning |
| --- | --- | --- |
| `UsesScript` | Asset → code | A saved object uses a project script. |
| `ReferencesAsset` | Code → asset | A saved serialized field refers to an asset. |
| `LoadsAsset` | Code → asset | A supported load call identifies an asset target or possible targets. |

Materials, textures, audio, prefabs, and other imported files use these same mechanisms.

## How the extractor finds a target

The entry point is [`ExtractCodeGraphWithAssetEdges`](../../src/GraphExtraction/Shared/UnityEditorCodeGraphExtractor.cs).

1. Unity exports saved references and asset-loading catalogs.
2. Roslyn identifies the C# fields and supported load calls.
3. The linker matches this information to asset GUIDs and code-node IDs.
4. The edge document records the target and the source information for each match.

A **resolved** target follows saved data or a known source value.
A **potential** target has `isPotential: true`.
Diagnostics explain references that need additional information.

## Saved references

For an attached script, Unity reads the `MonoScript` from a component or ScriptableObject.
The linker checks that its class has a matching source declaration.
This creates a `UsesScript` edge.

For a saved object field, Unity reads the serialized target GUID.
The linker connects the declaring C# field to that asset.
It keeps the owning object and property path as source information.
Supported shapes include arrays, lists, nested serializable objects, managed references, and auto-properties.

Saved `AssetReference` and `LazyLoadReference<T>` values also identify target GUIDs.
The exporter keeps Addressables runtime keys for later load-call matching.

## Load calls

| API | How the extractor finds the target |
| --- | --- |
| `Resources.Load`, `LoadAsync`, `LoadAll` | Match an extension-free path under a `Resources/` folder and check the requested type. |
| `AssetDatabase.LoadAssetAtPath` | Match a full asset path and the requested type. Mark the site `editorOnly`. |
| Addressables and `AssetReference` load methods | Match saved addresses, GUIDs, labels, subassets, and requested types. |
| `SceneManager.LoadScene`, `LoadSceneAsync` | Match a scene name, path, or enabled Build Settings index. |
| `AssetBundle` load methods | Use saved bundle assignments, file keys, member keys, requested types, and the receiving bundle. |

`Resources.LoadAll` includes subfolders.
A Resources component load checks components on the prefab root.

Addressables key sets merge catalog locations before they become file targets.
See [Addressables details](code-extraction.md#addressables-are-resolved-without-running-gameplay) for merge modes and type checks.

Unknown scene choices and bundled scene targets remain potential.
Bundle member links also remain potential.
A bundle file load can match a local file path.

## Keys and type checks

The key resolver supports constant expressions, stable local values, readonly values, and supported helper methods or getters.
It also supports wrappers across source assemblies.
Saved keys use the owning object and property path.
A partly known dynamic key can restrict the possible catalog targets.

Unity and Roslyn type identities must agree.
Type matching keeps generic arguments and accounts for equivalent core-library names.
Variant generic interfaces keep possible targets with a `DynamicTypeFilter` diagnostic.

## Example

The [example edge document](../../src/GraphExtraction/CodeAssetEdges/example-code-asset-edges.json) shows all three relationships.
It includes source sites and a potential Addressables match with its diagnostic.
The code types come from the [example code graph](../../src/GraphExtraction/CodeGraph/example-code-graph.json).

The example uses these illustrative targets:

| GUID prefix | Asset path | Addressables key |
| --- | --- | --- |
| `111…` | `Assets/Prefabs/Player.prefab` | None shown. |
| `222…` | `Assets/Resources/Prefabs/Bullet.prefab` | `projectiles/bullet`. |

The example includes asset GUIDs and source locations for each relationship.

## Implementation references

| Responsibility | Source and main methods |
| --- | --- |
| Collect attached scripts and fields | [Unity reference exporter](../../unity/com.gamedev.asset-dependency-visualizer/Editor/CodeAssetEdges/UnityCodeAssetReferenceExporter.cs): `AddScriptReference`, `CollectSerializedPropertyReference`, `CollectSerializedKeyReference`. |
| Read Addressables data and Unity types | [Addressables reader](../../unity/com.gamedev.asset-dependency-visualizer/Editor/CodeAssetEdges/UnityAddressableAssetReader.cs): `ReadAddressableAssets`. |
| Read load calls and Roslyn types | [Load-call collector](../../src/GraphExtraction/CodeAssetEdges/RoslynCodeAssetReferenceCollector.cs): `TryCreateAssetLoadReference`. |
| Read known and partly known keys | [Key resolver](../../src/GraphExtraction/CodeAssetEdges/RoslynAssetKeyResolver.cs): `ResolveString`, `GetFieldLookup`, `ResolveKeyPattern`. |
| Create script, field, and asset-load edges | [Edge extractor](../../src/GraphExtraction/CodeAssetEdges/CodeAssetEdgeExtractor.cs): `ExtractEdges`, `AddScriptEdge`, `AddSerializedFieldEdge`, `GetResourceLookupKey`, `AddResolvedAssetLoadEdges`, `GetAddressableEntries`, `MergeAddressableLocations`. |
| Create scene and bundle edges | [Scene and bundle linker](../../src/GraphExtraction/CodeAssetEdges/CodeAssetEdgeExtractor.SceneAndBundleLoads.cs): `AddSceneLoadEdges`, `AddBundleLoadEdges`. |

See the [export commands](code-extraction.md#export-code-to-asset-edges), [JSON format](code-extraction.md#cross-graph-json-contract), and [diagnostics](code-extraction.md#boundaries-and-diagnostics).
