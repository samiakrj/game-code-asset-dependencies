# Architecture

The Unity exporter reads saved project data.
The .NET extractor uses that data and C# source code to create graph files.
The graph engines load these files and answer dependency queries.

## Project analysis

![The API asks Unity to export data. Roslyn creates the code graph. The linker creates code-to-asset edges.](images/analysis-flow.svg)

The user supplies a Unity project folder.
The API finds the required Editor version and installs the exporter if it is absent.
It then runs these steps:

1. Unity scans imported assets and exports compilation inputs and saved references.
2. Roslyn reads the compilation inputs and identifies C# types, fields, and load calls.
3. The linker connects this source information to existing asset GUIDs and code-node IDs.
4. The API publishes the completed graph files.

The API uses a connected Editor or starts Unity in the background.

The desktop application starts the API in its own process on a free loopback port.
Scripts and Swagger use the standalone API on port 5288.
The [CLI](guides/code-extraction.md) can also read data that Unity already exported.

Roslyn identifies the meaning of a C# expression.
Roslyn identifies overloaded methods and methods that share a name.
Unity supplies asset identity and saved reference data.

## Folder map

The folders describe responsibilities within the existing .NET library and Unity Editor assembly.

| Folder | `src/GraphExtraction/` | Unity package `Editor/` |
| --- | --- | --- |
| `AssetGraph/` | — | Scan asset dependencies through `AssetDatabase`. |
| `CodeGraph/` | Create code graphs and their data models. | Export the compilation manifest. |
| `CodeAssetEdges/` | Find asset targets and create code-to-asset edges. | Read saved references and asset-loading catalogs. |
| `Shared/` | Load compilations, manage paths, write JSON, and run Unity. | Run batch exports and the Editor bridge. Manage package paths. |

The .NET project is `GraphExtraction/CodeGraphExtractor.csproj`.
Its public namespace is `CodeGraphExtractor`.
Unity uses the `GameCodeAssetDependencies.Editor` assembly defined under `Editor/`.
Generated data is under `Library/CodeGraphExtractor/`.

## Unity export

The package `unity/com.gamedev.asset-dependency-visualizer` runs in the Editor.

| Component | Responsibility |
| --- | --- |
| `ScanDependencies` | Read imported files and direct `AssetDatabase.GetDependencies` links. |
| `UnityCompilationManifestExporter` | Record source files, references, compiler settings, and source-generator inputs. |
| `UnityCodeAssetReferenceExporter` | Read attached scripts, serialized fields, saved keys, build scenes, and bundle assignments. |
| `UnityAddressableAssetReader` | Read Addressables entries, labels, subassets, and types when Addressables is installed. |
| `UnityBatchExporter` | Run the selected exports in one batch Editor process. |
| `UnityAnalysisBridge` | Run exports in an open Editor. Keep command ownership through script reloads. |

API exports require saved data.
The API returns 409 for unsaved scene, prefab, or asset changes.
A request that reuses all graphs runs no export. It does not check the Editor for unsaved changes.
It also returns 409 when an open Editor has no active connection.

## Code extraction and asset resolution

`UnityCompilationManifestLoader` reads Unity assemblies and compiler settings.
`RoslynCodeGraphBuilder` and `RoslynDependencyCollector` create the code graph.

`RoslynCodeAssetReferenceCollector` identifies supported asset-loading calls.
`RoslynAssetKeyResolver` reads known keys, supported helper methods, and partly known key patterns.
`CodeAssetEdgeExtractor` connects these results to saved Unity references.

![UsesScript goes from an asset to code. ReferencesAsset and LoadsAsset go from code to an asset.](images/graph-relationships.svg)

The [linking guide](guides/asset-linking.md) explains each relationship.
An edge keeps its source information, such as the file, line, field, load key, and API.
A possible target remains a potential edge.

## Outputs and publication

| Output | Contents |
| --- | --- |
| Asset graph | Asset GUIDs, asset details, and asset dependencies. |
| Code graph | Code-type IDs, declarations, type dependencies, and file dependencies. |
| Code-to-asset edges | Asset and code endpoint IDs, reference sites, and diagnostics. |

The CLI writes temporary code and edge files before it replaces the previous files.
It attempts to restore the previous files if replacement fails.

The API stores each graph set under `Library/CodeGraphExtractor/graphs/<run-id>/`.
It makes the new set current only after success.
A failed or canceled request keeps the previous published set.
Project locks prevent competing requests within one API process.

Each set contains `snapshot.json`, which records a fingerprint of the project inputs.
The API uses the fingerprint to skip work. See [Reuse of current graphs](guides/analysis-api.md#reuse-of-current-graphs).

Roslyn builds assemblies, parses files, and reads syntax trees in parallel.
The results merge in file order, so the output is always the same.
The API keeps the Roslyn results of each assembly in memory until it stops.
It reads an assembly again only when its sources, settings, or references change.

For an open Editor, a command first waits in a queue.
Cancellation can remove a queued command.
After Unity accepts the command, the API waits for completion before it removes unpublished files.

A batch Editor that the API starts exits after the export.
An Editor that the user opened stays open.
See the [API guide](guides/analysis-api.md#publication-and-cancellation) for download and cancellation limits.

## Graph consumers

The `GraphEngine` project contains three loaders: `AssetGraphEngine`, `CodeGraphEngine`, and `CodeAssetGraphEngine`.
The asset and code graphs share the `Graph<TNode>` base class for dependency queries.
A loader keeps its current graph and throws `InvalidDataException` when the input is not valid.
The code-to-asset engine connects nodes from the other two graphs.

`DependencyExplorer.Core` adapts the three engines for `DependencyExplorer.Desktop`.
The desktop application displays a limited set of related nodes after selection.

### Desktop application

| Component | Responsibility |
| --- | --- |
| `ApiHost` | Start the Analysis API in the desktop process on a free loopback port. Stop it when the application closes. |
| `AnalysisApiClient` | Send HTTP requests. Download the graphs and graph comparisons. Delete the saved data and the exporter. |
| `CodeAssetGraphAdapter` | Query code-to-asset edges with nodes from the asset and code graphs. |
| `EngineGraphAdapter<TNode>` | Convert engine results to node details and a limited graph view. |
| `MainViewModel` | Manage the project, analysis, search, graph modes, queries, and git changes. |
| `MainWindow` | Show the view models. Keep the settings and the pane layout. |
| `FileService` | Find a node file in the project or the package cache. Open the file or its folder. |
| `GraphRenderer` | Manage the web view and its `renderGraph`, `nodeSelected`, `edgeSelected`, and `key` messages. |
| `Renderer/Web` | Draw the nodes and edges with Cytoscape.js. Handle layout, pan, zoom, and clicks. |

The canvas shows at most 60 nodes and 180 edges. It gives priority to the selected node and its direct relationships.
Graph creation and queries run outside the UI thread. The application ignores results from an outdated selection.

## Documentation

DocFX builds the guides and the [.NET API reference](reference.md).
The API reference comes from source code and XML comments.
The root README gives the documentation build commands.
