# Code-to-asset edge resolution

The entry point is
[`ExtractCodeGraphWithAssetEdges`](../UnityEditorCodeGraphExtractor.cs#L16).
Unity exports saved references and loading catalogs; Roslyn binds fields and
load calls to C# symbols; [`ExtractEdges`](CodeAssetEdgeExtractor.cs#L18) joins
that evidence to existing asset GUIDs and code-node IDs. Materials, textures,
audio, prefabs, and other imported files share these reference mechanisms.

See the [example edge document](example-code-asset-edges.json) for all three
relationships, source evidence, and a potential Addressables match with its
diagnostic. It reuses the types in the [code-graph example](../example-code-graph.json).
The illustrative asset GUIDs identify `Assets/Prefabs/Player.prefab` (`111…`)
and `Assets/Resources/Prefabs/Bullet.prefab` (`222…`); the latter also has the
Addressables key `projectiles/bullet`. GUIDs and member locations are illustrative.

| Reference | Edge direction | How the target is found | Main implementation |
| --- | --- | --- | --- |
| Attached script | Asset → code (`UsesScript`) | Read the component/ScriptableObject's `MonoScript`, identify its class, and verify the matching code declaration. | Unity [`AddScriptReference`](../../../unity/com.gamedev.asset-dependency-visualizer/Editor/UnityCodeAssetReferenceExporter.cs#L294) → linker [`AddScriptEdge`](CodeAssetEdgeExtractor.cs#L115) |
| Script-file declaration | `.cs` asset → code (`UsesScript`) | Join type declaration paths to scanned script GUIDs, including unattached helper types. | [`AddScriptFileEdges`](CodeAssetEdgeExtractor.cs#L104) |
| Saved Unity object field | Code → asset (`ReferencesAsset`) | Walk serialized fields, arrays/lists, nested/managed objects, and auto-properties. Join the declaring field to the persistent target GUID; retain owner/property evidence. | Unity [`CollectSerializedPropertyReference`](../../../unity/com.gamedev.asset-dependency-visualizer/Editor/UnityCodeAssetReferenceExporter.cs#L204) → linker [`AddSerializedFieldEdge`](CodeAssetEdgeExtractor.cs#L134) |
| Saved `AssetReference` / `LazyLoadReference<T>` | Code → asset (`ReferencesAsset`) | Join the saved target GUID to the field and asset; retain Addressables runtime keys for load calls. | [`CollectSerializedKeyReference`](../../../unity/com.gamedev.asset-dependency-visualizer/Editor/UnityCodeAssetReferenceExporter.cs#L244) |
| `Resources.Load`, `LoadAsync`, `LoadAll` | Code → asset (`LoadsAsset`) | Match the extension-free path beneath `Resources/`, then apply the requested type. `LoadAll` includes subfolders; prefab component loads inspect root components. | [`GetResourceLookupKey`](CodeAssetEdgeExtractor.cs#L414), [`AddResolvedAssetLoadEdges`](CodeAssetEdgeExtractor.cs#L307) |
| `AssetDatabase.LoadAssetAtPath` | Code → asset (`LoadsAsset`) | Match full project asset paths and requested types; set `editorOnly`. | [`AddResolvedAssetLoadEdges`](CodeAssetEdgeExtractor.cs#L307) |
| Addressables / `AssetReference` load calls | Code → asset (`LoadsAsset`) | Match saved addresses, GUIDs, labels, or subasset keys and types. Merge key sets at catalog-location level before projecting to files. | Unity [`ReadAddressableAssets`](../../../unity/com.gamedev.asset-dependency-visualizer/Editor/UnityAddressableAssetReader.cs#L13) → linker [`GetAddressableEntries`](CodeAssetEdgeExtractor.cs#L379), [`MergeAddressableLocations`](CodeAssetEdgeExtractor.cs#L287) |
| `SceneManager.LoadScene` / `LoadSceneAsync` | Code → asset (`LoadsAsset`) | Match names/paths or enabled Build Settings indices. Unknown selections and bundled scenes remain potential. | [`AddSceneLoadEdges`](CodeAssetEdgeExtractor.SceneAndBundleLoads.cs#L32) |
| `AssetBundle` file/member loads | Code → asset (`LoadsAsset`) | Narrow candidates by saved assignments, keys, requested types, and receivers. Member links remain potential; file loads match local paths. | [`AddBundleLoadEdges`](CodeAssetEdgeExtractor.SceneAndBundleLoads.cs#L74) |
| Observed runtime loads (optional) | Code → asset (`LoadsAsset`, `Runtime.*` site) | Record successful Resources loads or explicit custom/Addressables observations; resolve result GUIDs and caller locations. Reject stale inputs before merging. | Recorder [`RecordResult`](../../../unity/com.gamedev.asset-dependency-visualizer/Editor/UnityRuntimeAssetReferenceCapture.cs#L166) → importer [`AddObservedEdge`](RuntimeCodeAssetEdgeImporter.cs#L67) |

[`TryCreateAssetLoadReference`](RoslynCodeAssetReferenceCollector.cs#L107) records
each bound load's member, location, key, and type filter. The shared resolver
handles constant expressions, stable locals/readonly values, helpers/getters,
and wrappers across source assemblies ([`ResolveString`](RoslynAssetKeyResolver.cs#L196)).
Saved keys use owner/property lookups ([`GetFieldLookup`](RoslynAssetKeyResolver.cs#L511));
constrained dynamic keys select catalog candidates ([`ResolveKeyPattern`](RoslynAssetKeyResolver.cs#L41)).

Type matching uses corresponding
[Unity](../../../unity/com.gamedev.asset-dependency-visualizer/Editor/UnityAddressableAssetReader.cs#L84)
and [Roslyn](RoslynCodeAssetReferenceCollector.cs#L266) identities, preserving
generic arguments and normalizing core-library names.
Variant generic interfaces retain potential candidates with `DynamicTypeFilter`.

**Resolved** static targets reflect saved/known values, not execution.
**Potential** (`isPotential: true`) marks ambiguous or execution-dependent choices.
**Observed** (`Runtime.*`) means a successful load was captured. Unsupported or
unconstrained references produce diagnostics; they do not prove missing runtime dependencies.

See the [extractor guide](../README.md#export-code-to-asset-edges) for export commands,
[JSON contracts](../README.md#cross-graph-json-contract), and
[limitations](../README.md#boundaries-and-diagnostics).
