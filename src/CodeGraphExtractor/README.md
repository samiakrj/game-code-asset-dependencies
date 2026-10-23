# Unity Editor C# and code-to-asset extraction

The backend analyzes the active Unity **Editor** compilation. Source types from
`Assets/`, registered packages, and source generators become code nodes. The asset
scan includes imported files under `Assets/` and `Packages/`, including scripts
and DLLs. Player-only code, inactive conditional branches, and binary library
implementations are outside the source graph.

See the root guide for [prerequisites](../../README.md#prerequisites),
[build/test commands](../../README.md#build-and-test), and
[package installation](../../README.md#scan-a-unity-project).
Commands below run from the repository root. For GUI integration, use the
[Analysis API](../AnalysisApi/README.md).

## Export a code graph

In Unity, choose **Tools > Code Graph > Export Unity Compilation Manifest**, then:

```sh
dotnet run --project src/CodeGraph.Cli -- \
  --project /path/to/unity-project --output code-graph.json
```

The CLI reuses the manifest by default. Add `--unity-editor /path/to/Unity` to
refresh it in a closed project. The executable's version must match
`ProjectSettings/ProjectVersion.txt`; `UNITY_EDITOR_PATH` alone does not trigger a refresh.

## Export code-to-asset edges

After [scanning assets](../../README.md#scan-a-unity-project), export code and
cross-graph edges together:

```sh
dotnet run --project src/CodeGraph.Cli -- \
  --project /path/to/unity-project --output code-graph.json \
  --asset-graph /path/to/scan_output.json --code-asset-output code-asset-edges.json \
  --unity-editor /path/to/Unity
```

The two extra options must be supplied together. All three paths must differ.
The asset input is unchanged, and enabling edges does not change the code graph;
both outputs share one compilation load. Export from the same project revision
and refresh Unity data after scripts, packages, defines, or asset settings change.

## .NET API

```csharp
using CodeGraphExtractor;

var extractor = new UnityEditorCodeGraphExtractor();
CodeGraph graph = extractor.ExtractCodeGraph(projectPath);
string json = CodeGraphJsonSerializer.SerializeCodeGraph(graph);

var extraction = extractor.ExtractCodeGraphWithAssetEdges(projectPath, assetScanPath);
string edgeJson = CodeGraphJsonSerializer.SerializeCodeAssetEdges(extraction.CodeAssetEdges);
```

`WriteCodeGraphToFileAsync` and `WriteCodeAssetEdgesToFileAsync` replace their
respective files only after a successful write.
`WriteCodeGraphWithAssetEdgesToFilesAsync` stages both outputs and restores the
previous files if replacement fails. HTTP publication is described in the
[API guide](../AnalysisApi/README.md#publication-and-cancellation).

## Unity batch export

`GameCodeAssetDependencies.Editor.UnityBatchExporter.Export` accepts any
combination of these arguments:

| Argument | Output |
| --- | --- |
| `-assetGraphOutput <path>` | Original-format asset scan |
| `-codeGraphManifestOutput <path>` | Compilation manifest |
| `-codeAssetGraphInput <scan>` | Reference cache linked to the supplied scan |

The asset scan is written first. From .NET:

```csharp
await UnityEditorBatchRunner.RunBatchExportAsync(projectPath, unityEditorPath,
    UnityBatchExports.All, assetGraphPath, cancellationToken);
```

The runner requires a closed project and checks the Editor version. It stages
asset/manifest files; the Unity exporter replaces its reference cache separately.
These caches are not published as one transaction. Failures identify
`Library/CodeGraphExtractor/unity-editor.log` and include available compiler errors.

## Compilation and cached inputs

`UnityProjectPaths` names the files under `Library/CodeGraphExtractor/`:

| File | Contents |
| --- | --- |
| `unity-compilation-manifest.unity-code-graph.json` | Schema 1: Editor sources, references, compiler options, analyzers, additional files/configuration, package locations |
| `unity-code-asset-references.json` | Schema 2: saved references, loadable types, Addressables entries, scene indices, and bundle assignments |
| `runtime-code-asset-references.json` | Optional observed loads, described below |

The loader validates project/Editor identity and honors Unity response files,
defines, language version, nullable/unsafe settings, signing, and reference search
paths. Missing files or invalid compiler options identify the affected assembly.
Compilation errors stop extraction rather than returning a partial code graph.

Package declarations use stable `Packages/<name>/...` paths, including external
local packages and versioned cache directories. Source generators run with their
additional files/configuration; output is saved under `GeneratedSources/` in the
data directory and exported as `Generated/<assembly>/...` declaration paths.

Reference data must match the project and SHA-256 of the supplied asset scan.
Refresh caches after project changes or exporter upgrades; the CLI does not
check every cached input for freshness.

## Code graph JSON contract

The graph has `schemaVersion: 1`, `nodes`, `edges`, and `fileEdges`. See the
[minimal example](example-code-graph.json). Each node is a type with an
assembly-qualified declaration ID and project-relative declarations with
one-based lines. Partial types share one node; generic IDs encode arity.

| Relationship | Meaning |
| --- | --- |
| `Inherits` | Explicit base class or base interface |
| `Implements` | Explicit interface on a class or struct |
| `ReferencesType` | Bound use of a source type, including generic arguments |
| `Calls` | Explicit invocation resolved to a method |
| `Creates` | Object creation resolved to a source type |

Type references and inheritance point to every declaration file of a partial
target. Calls/construction use the resolved method/constructor file when available.
Same-file edges and type-level self-edges are omitted; cross-file calls within a
partial type retain file edges. Targets use static binding. Virtual dispatch,
reflection, dynamic injection, and implicit operator/property/event/iteration
calls are not recovered.

## Cross-graph JSON contract

The third document is `{ "schemaVersion": 1, "edges": [...], "diagnostics": [...] }`.
It contains no nodes or internal code-to-code / asset-to-asset edges. Asset input
retains its `items` array and `_guid`, `_name`, `_path`, `_type`, `_dependencies` fields.
See the [example edge document](CodeAssetEdges/example-code-asset-edges.json).

| Relationship | Source ID | Target ID | Evidence |
| --- | --- | --- | --- |
| `UsesScript` | Asset GUID | Code-node ID | Attached script (`Script`) or script-file declaration (`ScriptFile`) |
| `ReferencesAsset` | Code-node ID | Asset GUID | Saved serialized field reference |
| `LoadsAsset` | Code-node ID | Asset GUID | Bound load call with resolved or potential targets |

Edges have `sourceNodeId`, `targetNodeId`, `relationship`, `codeFilePath`, and
`sites`. IDs come directly from the two graphs. `codeFilePath` anchors an edge
to its declaring file without replacing type-level code nodes.

Sites contain `kind`, optional `ownerAssetGuid`, `objectPath`, `propertyPath`,
`member`, one-based `line`/`column`, `lookupKey`, and `isPotential`, plus `editorOnly`.
Absent optional values are omitted. Equivalent edges are deduplicated; distinct
instance/collection-element sites remain. Lambda/local-function loads report
the enclosing named member.

### Edge resolution

See [Code-to-asset edge resolution](CodeAssetEdges/README.md) for the reference
mechanisms, resolution steps, and links to the implementation.

### Addressables are resolved without running gameplay

An address is a catalog key, not necessarily a path:

```csharp
Addressables.LoadAssetAsync<GameObject>("actors/primary");
Addressables.LoadAssetsAsync<GameObject>("actors", null);
```

`LoadAssetAsync`, `LoadAssetsAsync`, `InstantiateAsync`, and `LoadSceneAsync`,
including AssetReference calls, use saved addresses, GUIDs, labels, and subassets.
Catalog inclusion flags and case-sensitive keys are honored. `Async` does not
require analysis to enter Play Mode.

Saved `AssetLabelReference` fields/arrays, local aliases, and `.RuntimeKey` work.
Multi-key arrays/lists honor `Union`, `Intersection`, and `UseFirst` (first key
with matches). Merging uses catalog locations before projecting to files, so
different subassets in one file do not falsely intersect. Addressable type checks
are separate from Resources prefab-component loads. Ambiguous single loads keep
all candidates with `isPotential: true` and `AmbiguousAssetLoad`.

For `"actors/" + selectedName`, matching catalog entries become potential targets.
An unconstrained server-supplied key remains unresolved. Addressables is optional
in the analyzed project.

### Boundaries and diagnostics

Only persistent asset-file targets are linked. Local scene/prefab objects,
folders, `.meta` sidecars, and built-in resources without an imported file are not
separate target nodes. Engine/binary-only types have no source declarations.
Co-dependencies alone do not establish code-to-asset links.

Whole-program data flow, callers outside the supported helper analysis,
reflection/custom loaders, preload-only `DownloadDependenciesAsync`, and future
network/user inputs are not resolved. External bundles/catalogs need local
project evidence. Dirty/missing/uninspectable assets produce diagnostics; load
diagnostics include the source line. Some package test/template scenes cannot be
opened by Unity and remain in the inventory with `AssetInspectionFailed`.

The [Unity fixtures](../../tests/CodeGraphExtractor.Tests/Integration/README.md#unity-code-to-asset-fixture)
check supported references, original graph formats, and preservation of saved files.

## Resolve values observed at runtime

Use the [API capture workflow](../AnalysisApi/README.md#runtime-capture-from-a-gui),
or choose **Tools > Code Graph > Capture Next Play Session** in Unity, select the
same asset scan, enter Play Mode, exercise gameplay, then stop. **Stop Runtime
Asset Capture** finishes capture or cancels an armed session. An existing
Resources API override prevents capture.

Successful `Resources.Load`, `LoadAll`, and `LoadAsync` results are observed without
changing the game calls or returned requests. Extraction reads the optional
runtime cache and adds `Runtime.Resources.*` sites. Source symbols attribute
lambda/async callers. Scan hashes, project/package C# hashes, asset-file stamps,
and compilation context must still match. Changes to scripting defines, build
target, or compiler inputs require recapture even if the source text is unchanged.

Dynamic Addressables/custom results need an explicit observation after completion:

```csharp
GameCodeAssetDependencies.RuntimeAssetObservations.RecordLoadedAsset(
    handle.Result, key, "Addressables.LoadAssetAsync");
```

The observed location is this call, which can differ from the original load.
Calling assemblies with asmdefs must reference `GameCodeAssetDependencies.Runtime`.
Observation calls are conditional on `UNITY_EDITOR` and omitted from player builds.
Only executed paths with local persistent targets are captured; static unresolved
load diagnostics remain visible. Normal analysis never arms gameplay capture.
An unreadable or obsolete cache produces `InvalidRuntimeCapture` and is ignored
without blocking static extraction.
