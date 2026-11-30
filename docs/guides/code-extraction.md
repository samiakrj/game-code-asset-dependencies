# Unity Editor C# and code-to-asset extraction

The extractor analyzes the active Unity **Editor** compilation.
It creates code nodes for source types in `Assets/`, registered packages, and generated source files.
The asset scan includes imported files in `Assets/` and `Packages/`, including scripts and DLLs.

For setup, read [Prerequisites](../getting-started.md#install-refscope).
Run the commands below from the repository root.

Source generators run inside the extractor process.
Each compilation uses a separate assembly load context for generator DLLs.
A generator exception stops extraction before publication.
Generator warnings appear in the compiler diagnostics.

Unity imports can also run project code.
For desktop or HTTP use, read the [Analysis API guide](analysis-api.md).

## Export a code graph

1. In Unity, select **Tools > Code Graph > Export Unity Compilation Manifest**.
2. From the repository root, run:

   ```sh
   dotnet run --project src/CodeGraph.Cli -- \
     --project /path/to/unity-project --output code-graph.json
   ```

The CLI reuses the saved manifest.
To refresh the manifest, close the Unity project and add `--unity-editor /path/to/Unity`.
The Editor version must match `ProjectSettings/ProjectVersion.txt`.
The `--unity-editor` option requests the refresh.

## Export code-to-asset edges

1. [Scan the project assets](../getting-started.md#scan-a-unity-project).
2. Close the Unity project.
3. Run this command with the matching Editor executable:

   ```sh
   dotnet run --project src/CodeGraph.Cli -- \
     --project /path/to/unity-project --output code-graph.json \
     --asset-graph /path/to/scan_output.json --code-asset-output code-asset-edges.json \
     --unity-editor /path/to/Unity
   ```

Supply `--asset-graph` and `--code-asset-output` together.
Use different paths for the asset input, code output, and edge output.

The asset scan supplies asset identities and saved reference data.
Both outputs use the same compilation.
The code graph and code-to-asset edges share their source types and identifiers.

Use inputs from the same project revision.
Refresh Unity data after changes to scripts, packages, defines, or asset settings.

## .NET API

The public namespace is `CodeGraphExtractor`.
For example:

```csharp
using CodeGraphExtractor;

var extractor = new UnityEditorCodeGraphExtractor();
CodeGraph graph = extractor.ExtractCodeGraph(projectPath);
string json = CodeGraphJsonSerializer.SerializeCodeGraph(graph);

var extraction = extractor.ExtractCodeGraphWithAssetEdges(projectPath, assetScanPath);
string edgeJson = CodeGraphJsonSerializer.SerializeCodeAssetEdges(extraction.CodeAssetEdges);
```

| Method | File-write behavior |
| --- | --- |
| `WriteCodeGraphToFileAsync` | Replace the code file after a successful temporary write. |
| `WriteCodeAssetEdgesToFileAsync` | Replace the edge file after a successful temporary write. |
| `WriteCodeGraphWithAssetEdgesToFilesAsync` | Prepare both files. Attempt to restore the previous files if replacement fails. |

See [Publication and cancellation](analysis-api.md#publication-and-cancellation) for HTTP output handling.

## Unity batch export

The entry point `GameCodeAssetDependencies.Editor.UnityBatchExporter.Export` accepts these arguments.
You can combine them in one Editor launch.

| Argument | Result |
| --- | --- |
| `-assetGraphOutput <path>` | Write an asset scan. |
| `-codeGraphManifestOutput <path>` | Write the compilation manifest. |
| `-codeAssetGraphInput <scan>` | Write the reference cache for the supplied asset scan. |

Unity writes the asset scan first.
From .NET, use:

```csharp
await UnityEditorBatchRunner.RunBatchExportAsync(projectPath, unityEditorPath,
    UnityBatchExports.All, assetGraphPath, cancellationToken);
```

The runner requires a closed project and checks the Editor version.
It prepares temporary asset and manifest files before replacement.
The Unity exporter replaces the reference cache separately.
The asset and manifest files share the runner's replacement step.
The reference cache has its own replacement step.

On failure, read `Library/CodeGraphExtractor/unity-editor.log`.
The error also includes compiler messages when they are available.

## Compilation and cached inputs

`UnityProjectPaths` defines the file locations under `Library/CodeGraphExtractor/`.

| File | Contents |
| --- | --- |
| `unity-compilation-manifest.unity-code-graph.json` | Schema 1. Editor sources, references, compiler settings, analyzer inputs, and package locations. |
| `unity-code-asset-references.json` | Schema 2. Saved references, loadable types, Addressables entries, build scenes, and bundle assignments. |

The loader checks the project path and Editor version.
It reads Unity response files, defines, language settings, nullable and unsafe settings, signing options, and reference search paths.
Errors identify missing files or invalid settings and the affected assembly.
Compilation errors stop extraction.

Package declarations use stable `Packages/<name>/...` paths.
This also applies to external local packages and versioned package caches.

Source generators receive their additional files and configuration.
The extractor saves generated source under `GeneratedSources/` in the data directory.
Exported declaration paths use `Generated/<assembly>/...`.

The reference cache must match the project and the SHA-256 hash of the asset scan.
Refresh caches after project changes or exporter updates.

## Code graph JSON contract

The code graph contains `schemaVersion: 1`, `nodes`, `edges`, and `fileEdges`.
See the [example code graph](../../src/GraphExtraction/CodeGraph/example-code-graph.json).

Each node represents a source type.
Its declaration ID includes the assembly identity.
Declaration paths are relative to the project. Line numbers start at 1.
Partial declarations share one node. Generic type IDs include the number of type parameters.

| Relationship | Meaning |
| --- | --- |
| `Inherits` | Explicit base class or base interface. |
| `Implements` | Explicit interface on a class or struct. |
| `ReferencesType` | A source-type reference, including generic type arguments. |
| `Calls` | A method call that Roslyn can bind to a method. |
| `Creates` | Object creation that Roslyn can bind to a source type. |

Type references and inheritance connect to every declaration file of a partial target.
Calls and object creation use the resolved method or constructor file when available.
Cross-file calls within a partial type produce file edges.

Targets follow static C# binding.

## Cross-graph JSON contract

The edge document has this shape:

```json
{ "schemaVersion": 1, "edges": [], "diagnostics": [] }
```

See the [example edge document](../../src/GraphExtraction/CodeAssetEdges/example-code-asset-edges.json).

![Three directed relationships connect the existing asset and code nodes.](../images/graph-relationships.svg)

| Relationship | Source | Target | Source information |
| --- | --- | --- | --- |
| `UsesScript` | Asset GUID | Code-node ID | Attached script, with site kind `Script`. |
| `ReferencesAsset` | Code-node ID | Asset GUID | Saved serialized field. |
| `LoadsAsset` | Code-node ID | Asset GUID | Load call with a resolved or potential target. |

The asset input keeps its `items` array.
Its fields remain `_guid`, `_name`, `_path`, `_type`, and `_dependencies`.
Script declarations stay in the code graph.

Each edge contains `sourceNodeId`, `targetNodeId`, `relationship`, `codeFilePath`, and `sites`.
Endpoint IDs come from the asset and code graphs.
The `codeFilePath` field identifies the declaring file for the code-type node.

A site records where the reference occurs:

| Field | Meaning |
| --- | --- |
| `kind` | Reference mechanism or load API. |
| `ownerAssetGuid`, `objectPath`, `propertyPath` | Optional saved-object location. |
| `member`, `line`, `column` | Optional source member and location. Line and column numbers start at 1. |
| `lookupKey` | Optional asset-loading key. |
| `isPotential` | Marks an uncertain target when `true`. |
| `editorOnly` | Identifies an Editor-only reference. |

JSON omits absent optional values.
Equivalent edges share one record.
Separate object instances and collection elements keep separate sites.
Loads in lambdas or local functions name the enclosing named member.

### Edge resolution

The [asset-linking guide](asset-linking.md) explains each reference mechanism and links to its implementation.

<a id="addressables-are-resolved-without-running-gameplay"></a>

### Addressables keys

An address is a catalog key.

```csharp
Addressables.LoadAssetAsync<GameObject>("actors/primary");
Addressables.LoadAssetsAsync<GameObject>("actors", null);
```

The extractor supports `LoadAssetAsync`, `LoadAssetsAsync`, `InstantiateAsync`, and `LoadSceneAsync`, including `AssetReference` calls.
It reads saved addresses, GUIDs, labels, and subassets.
It respects catalog inclusion flags and key case.

Saved `AssetLabelReference` fields and arrays, local aliases, and `.RuntimeKey` are supported.
Multi-key arrays and lists support these merge modes:

| Mode | Result |
| --- | --- |
| `Union` | Include locations that match any key. |
| `Intersection` | Include locations that match every key. |
| `UseFirst` | Use the first key that has matches. |

The extractor merges catalog locations before it converts them to files.
This preserves the identity of each subasset during a merge.
Addressables type checks are separate from Resources prefab-component checks.

An ambiguous single load keeps all candidates.
Its sites use `isPotential: true`, with an `AmbiguousAssetLoad` diagnostic.
For `"actors/" + selectedName`, matching catalog entries become potential targets.
A key that can match more than 100 assets gives no edges. It gives one `BroadAssetKey` diagnostic.
An unresolved key produces a diagnostic.

<a id="boundaries-and-diagnostics"></a>

### Diagnostics

Asset nodes represent imported files with persistent Unity GUIDs.
Code nodes represent types from the Editor compilation.
External bundles and catalogs use local project information for target matching.

The extractor records diagnostics for dirty, missing, or unreadable assets.
Load diagnostics include the source line.
An `AssetInspectionFailed` diagnostic identifies an asset that Unity failed to open.
The asset stays in the inventory with that diagnostic.

The [Unity fixtures](testing.md#unity-code-to-asset-fixture) check supported references, graph formats, and preservation of saved files.
