# Code-to-asset edge resolution

The entry point is
[`ExtractCodeGraphWithAssetEdges`](../../src/CodeGraphExtractor/UnityEditorCodeGraphExtractor.cs).
Unity exports saved references and loading catalogs; Roslyn binds fields and
load calls to C# symbols; [`ExtractEdges`](../../src/CodeGraphExtractor/CodeAssetEdges/CodeAssetEdgeExtractor.cs) joins
that evidence to existing asset GUIDs and code-node IDs. Materials, textures,
audio, prefabs, and other imported files share these reference mechanisms.

See the [example edge document](../../src/CodeGraphExtractor/CodeAssetEdges/example-code-asset-edges.json) for all three
relationships, source evidence, and a potential Addressables match with its
diagnostic. It reuses the types in the [code-graph example](../../src/CodeGraphExtractor/example-code-graph.json).
The illustrative asset GUIDs identify `Assets/Prefabs/Player.prefab` (`111…`)
and `Assets/Resources/Prefabs/Bullet.prefab` (`222…`); the latter also has the
Addressables key `projectiles/bullet`. GUIDs and member locations are illustrative.

| Reference | Edge direction | How the target is found | Main implementation |
| --- | --- | --- | --- |
| Attached script | Asset → code (`UsesScript`) | Read the component/ScriptableObject's `MonoScript`, identify its class, and verify the matching code declaration. | Unity [`AddScriptReference`](../../unity/com.gamedev.asset-dependency-visualizer/Editor/UnityCodeAssetReferenceExporter.cs) → linker [`AddScriptEdge`](../../src/CodeGraphExtractor/CodeAssetEdges/CodeAssetEdgeExtractor.cs) |
| Script-file declaration | `.cs` asset → code (`UsesScript`) | Join type declaration paths to scanned script GUIDs, including unattached helper types. | [`AddScriptFileEdges`](../../src/CodeGraphExtractor/CodeAssetEdges/CodeAssetEdgeExtractor.cs) |
| Saved Unity object field | Code → asset (`ReferencesAsset`) | Walk serialized fields, arrays/lists, nested/managed objects, and auto-properties. Join the declaring field to the persistent target GUID; retain owner/property evidence. | Unity [`CollectSerializedPropertyReference`](../../unity/com.gamedev.asset-dependency-visualizer/Editor/UnityCodeAssetReferenceExporter.cs) → linker [`AddSerializedFieldEdge`](../../src/CodeGraphExtractor/CodeAssetEdges/CodeAssetEdgeExtractor.cs) |
| Saved `AssetReference` / `LazyLoadReference<T>` | Code → asset (`ReferencesAsset`) | Join the saved target GUID to the field and asset; retain Addressables runtime keys for load calls. | [`CollectSerializedKeyReference`](../../unity/com.gamedev.asset-dependency-visualizer/Editor/UnityCodeAssetReferenceExporter.cs) |
| `Resources.Load`, `LoadAsync`, `LoadAll` | Code → asset (`LoadsAsset`) | Match the extension-free path beneath `Resources/`, then apply the requested type. `LoadAll` includes subfolders; prefab component loads inspect root components. | [`GetResourceLookupKey`](../../src/CodeGraphExtractor/CodeAssetEdges/CodeAssetEdgeExtractor.cs), [`AddResolvedAssetLoadEdges`](../../src/CodeGraphExtractor/CodeAssetEdges/CodeAssetEdgeExtractor.cs) |
| `AssetDatabase.LoadAssetAtPath` | Code → asset (`LoadsAsset`) | Match full project asset paths and requested types; set `editorOnly`. | [`AddResolvedAssetLoadEdges`](../../src/CodeGraphExtractor/CodeAssetEdges/CodeAssetEdgeExtractor.cs) |
| Addressables / `AssetReference` load calls | Code → asset (`LoadsAsset`) | Match saved addresses, GUIDs, labels, or subasset keys and types. Merge key sets at catalog-location level before projecting to files. | Unity [`ReadAddressableAssets`](../../unity/com.gamedev.asset-dependency-visualizer/Editor/UnityAddressableAssetReader.cs) → linker [`GetAddressableEntries`](../../src/CodeGraphExtractor/CodeAssetEdges/CodeAssetEdgeExtractor.cs), [`MergeAddressableLocations`](../../src/CodeGraphExtractor/CodeAssetEdges/CodeAssetEdgeExtractor.cs) |
| `SceneManager.LoadScene` / `LoadSceneAsync` | Code → asset (`LoadsAsset`) | Match names/paths or enabled Build Settings indices. Unknown selections and bundled scenes remain potential. | [`AddSceneLoadEdges`](../../src/CodeGraphExtractor/CodeAssetEdges/CodeAssetEdgeExtractor.SceneAndBundleLoads.cs) |
| `AssetBundle` file/member loads | Code → asset (`LoadsAsset`) | Narrow candidates by saved assignments, keys, requested types, and receivers. Member links remain potential; file loads match local paths. | [`AddBundleLoadEdges`](../../src/CodeGraphExtractor/CodeAssetEdges/CodeAssetEdgeExtractor.SceneAndBundleLoads.cs) |

[`TryCreateAssetLoadReference`](../../src/CodeGraphExtractor/CodeAssetEdges/RoslynCodeAssetReferenceCollector.cs) records
each bound load's member, location, key, and type filter. The shared resolver
handles constant expressions, stable locals/readonly values, helpers/getters,
and wrappers across source assemblies ([`ResolveString`](../../src/CodeGraphExtractor/CodeAssetEdges/RoslynAssetKeyResolver.cs)).
Saved keys use owner/property lookups ([`GetFieldLookup`](../../src/CodeGraphExtractor/CodeAssetEdges/RoslynAssetKeyResolver.cs));
constrained dynamic keys select catalog candidates ([`ResolveKeyPattern`](../../src/CodeGraphExtractor/CodeAssetEdges/RoslynAssetKeyResolver.cs)).

Type matching uses corresponding
[Unity](../../unity/com.gamedev.asset-dependency-visualizer/Editor/UnityAddressableAssetReader.cs)
and [Roslyn](../../src/CodeGraphExtractor/CodeAssetEdges/RoslynCodeAssetReferenceCollector.cs) identities, preserving
generic arguments and normalizing core-library names.
Variant generic interfaces retain potential candidates with `DynamicTypeFilter`.

**Resolved** static targets reflect saved/known values, not execution.
**Potential** (`isPotential: true`) marks ambiguous or execution-dependent choices.
Unsupported or unconstrained references produce diagnostics. Extraction never runs gameplay or reads runtime captures.

See the [extractor guide](code-extraction.md#export-code-to-asset-edges) for export commands,
[JSON contracts](code-extraction.md#cross-graph-json-contract), and
[limitations](code-extraction.md#boundaries-and-diagnostics).
