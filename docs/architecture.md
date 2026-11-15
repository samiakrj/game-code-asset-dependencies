# Architecture

## Project analysis

The normal user input is the Unity project folder. The matching Unity Editor must
be installed. The [Analysis API](guides/analysis-api.md) installs a missing exporter
package, generates all three outputs, and exposes downloads.
The [CLI](guides/code-extraction.md) also works directly with Unity's exported data.

1. Unity scans saved assets and exports the project's compilation context and references.
2. Roslyn reconstructs those compilations and binds C# declarations, references, fields, and load calls.
3. The resolver joins the source evidence to existing asset GUIDs and code-node IDs.
4. The API publishes the completed graph files together. The graph engines and viewer consume their established formats.

This division uses Unity's saved metadata for asset identity and Roslyn's semantic
model for code meaning. Text matching alone cannot reliably distinguish overloaded
APIs, similarly named user methods, generic types, or references across assemblies.

## Folder map

Extraction stays within the existing .NET library and Unity Editor assembly:

| Folder | `src/GraphExtraction/` | Unity package `Editor/` |
| --- | --- | --- |
| `AssetGraph/` | Asset scanning runs in Unity. | AssetDatabase dependency scanning. |
| `CodeGraph/` | Roslyn code graphs and export models. | Compilation manifest export. |
| `CodeAssetEdges/` | Reference resolution and cross-graph linking. | Saved references, Addressables, scenes, and bundle catalogs. |
| `Shared/` | Compilation loading, paths, serialization, and Unity execution. | Batch exports, Editor bridge, and package paths. |

The library keeps its `CodeGraphExtractor.csproj` name, assembly identity, and
public namespaces. Unity's assembly definition stays at `Editor/`, and moved
scripts retain their `.meta` GUIDs. Generated data remains under
`Library/CodeGraphExtractor/`.

## Unity export

The package under `unity/com.gamedev.asset-dependency-visualizer` runs in the Editor.
It does not add a runtime assembly or observation calls to the game.

| Component | Responsibility |
| --- | --- |
| `ScanDependencies` | Enumerate imported assets and their direct `AssetDatabase.GetDependencies` links. |
| `UnityCompilationManifestExporter` | Export source files, assembly references, defines, compiler options, and analyzer inputs. |
| `UnityCodeAssetReferenceExporter` | Read attached scripts, serialized object fields, saved keys, scene indices, and bundle assignments. |
| `UnityAddressableAssetReader` | Read Addressables entries, GUIDs, addresses, labels, subassets, and types when that package is present. |
| `UnityBatchExporter` | Run the selected exports in a batch Editor. |
| `UnityAnalysisBridge` | Process fixed exports in an already-open Editor, preserving command ownership across compilation reloads. |

Exports require saved data. The tool refuses unsaved scene, prefab, or asset
changes rather than saving or discarding them. An open project cannot be launched
a second time when its Editor is unavailable to the bridge.

## Code extraction and asset resolution

`UnityCompilationManifestLoader` honors Unity's assembly boundaries and response
files. `RoslynCodeGraphBuilder` and `RoslynDependencyCollector` create the code
graph. `RoslynCodeAssetReferenceCollector` identifies supported asset-loading calls,
and `RoslynAssetKeyResolver` resolves known keys, stable helpers, and constrained
patterns. `CodeAssetEdgeExtractor` joins these facts to the saved Unity references.

| Relationship | Direction | Meaning |
| --- | --- | --- |
| `UsesScript` | Asset to code | An attached script identifies a code type. |
| `ReferencesAsset` | Code to asset | A saved serialized field identifies an asset. |
| `LoadsAsset` | Code to asset | A recognized load call identifies a resolved or potential asset target. |

Each edge retains source evidence such as a file/line, field, property path,
owning asset, load key, and API. The [linking guide](guides/asset-linking.md)
describes the individual mechanisms. An uncertain match remains visibly uncertain;
there is no Play Mode capture or claim that every future execution is predictable.

## Outputs and publication

| Output | Identity and contents |
| --- | --- |
| Asset graph | Unity GUIDs, asset metadata, and asset-to-asset dependencies. |
| Code graph | Stable code-type IDs, declarations, type relationships, and file relationships. |
| Cross-graph edges | Existing endpoint IDs, reference sites, and diagnostics. No duplicate nodes. |

The CLI stages paired code/edge outputs before replacing their previous files.
The API stages a graph generation under `Library/CodeGraphExtractor/graphs/` and
updates its published pointer only after success. Failure or cancellation retains
the previous published generation. Per-project locks prevent competing API
requests from publishing or reading inconsistent sets.

For a connected Editor, an export claims its queued command before running.
Cancellation can withdraw queued work. Once Unity claims it, the API waits for
completion before discarding unpublished outputs, so it does not remove files
Unity is still writing. A batch Editor launched for extraction exits afterward.

## Graph consumers

`GraphEngine/` contains `AssetGraphEngine`, `CodeGraphEngine`, and
`CodeAssetGraphEngine` for loading and querying their existing JSON formats.
Asset and code graphs share `IGraph` and breadth-first dependency/impact traversal;
cross-graph edges connect their existing nodes.

`GraphViewer` supports all three graph modes. `DependencyExplorer.Core` adapts the
asset and code engines for the focused views in `DependencyExplorer.Desktop`.
The Python toolkit is independent: its pattern-based reports do not replace
Roslyn extraction or feed the graph engines.

## Documentation

DocFX builds this site from the guides and generates the [.NET reference](reference.md)
from the source projects. Guides live here rather than in component READMEs.
Generated API metadata and HTML are ignored by Git. See the root README for the
documentation build command.
