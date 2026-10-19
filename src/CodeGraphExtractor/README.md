# Unity Editor C# and code-to-asset extraction

This backend uses the active Unity **Editor** compilation. Types declared under
`Assets/` become code nodes; packages participate in binding but are not code
nodes. Player and platform-only compilations are outside this graph.

See the root guide for [prerequisites](../../README.md#prerequisites),
[build/test commands](../../README.md#build-and-test), and
[local package installation and asset scanning](../../README.md#scan-a-unity-project).
All commands below run from the repository root.

## Export a code graph

In Unity, choose **Tools > Code Graph > Export Unity Compilation Manifest**.
Then run:

```sh
dotnet run --project src/CodeGraph.Cli -- \
  --project /path/to/unity-project --output code-graph.json
```

The CLI reads the existing manifest by default. Add
`--unity-editor /path/to/Unity` to refresh it in a closed project before extraction.
The executable's `-version` must match `ProjectSettings/ProjectVersion.txt`.
`UNITY_EDITOR_PATH` alone does not trigger a refresh.

## Export code-to-asset edges

After exporting the asset scan, generate the code graph and its cross-graph
edges together:

```sh
dotnet run --project src/CodeGraph.Cli -- \
  --project /path/to/unity-project --output code-graph.json \
  --asset-graph /path/to/scan_output.json --code-asset-output code-asset-edges.json \
  --unity-editor /path/to/Unity
```

The two extra options must be supplied together. Code, asset, and edge output
paths must differ. The asset scan is read without modification, and enabling
edge export does not change the code graph. Both outputs share one compilation
load. The input scan retains its original `items` array and `_guid`, `_path`,
`_name`, `_type`, and `_dependencies` fields.

Export from the same project revision. Refresh Unity data after project changes;
without `--unity-editor`, extraction reuses the caches described below.

## .NET API

```csharp
using CodeGraphExtractor;

var extractor = new UnityEditorCodeGraphExtractor();
CodeGraph codeGraph = extractor.ExtractCodeGraph(projectPath);
string codeJson = CodeGraphJsonSerializer.SerializeCodeGraph(codeGraph);

var extraction = extractor.ExtractCodeGraphWithAssetEdges(projectPath, assetScanPath);
string edgeJson = CodeGraphJsonSerializer.SerializeCodeAssetEdges(extraction.CodeAssetEdges);
```

`WriteCodeGraphToFileAsync` and `WriteCodeAssetEdgesToFileAsync` save their respective
outputs. Edge-file writes replace the destination only after a successful write.

## Compilation and cached inputs

The compilation manifest lives at
`Library/CodeGraphExtractor/unity-compilation-manifest.unity-code-graph.json`.
Its independent schema version is 1. It records sources, references, compiler
options, analyzers, additional files, and analyzer configuration. Refresh it
after changing scripts, packages, defines, or build settings.

The loader validates the project and Editor version, parses Unity response files
and additional compiler arguments, and applies defines, language version,
nullable/unsafe settings, signing, and reference search paths. Relative paths
resolve from the project root; reference lookup also uses `/lib` directories
and the manifest's compiled-reference directories. Invalid options or missing
response files identify the affected assembly.

Roslyn source generators run with their additional files and analyzer configuration.
Generated code participates in binding but is not exported as nodes when outside
`Assets/`. Compilation errors stop extraction instead of returning a partial
code graph.

For edge export, Unity additionally writes
`Library/CodeGraphExtractor/unity-code-asset-references.json`. This internal cache
holds serialized-reference facts and loadable asset types; it is not another
graph. It must match the project and SHA-256 of the supplied asset scan.

## Code graph JSON contract

The graph has `schemaVersion: 1`, `nodes`, `edges`, and `fileEdges`. See the
[minimal example](example-code-graph.json).

Each node represents a project type with an assembly-qualified declaration ID
and `declarations` containing project-relative paths and one-based lines.
Partial types have one node with all included declarations. Generic IDs encode
arity, so renaming a type parameter does not change the ID.

| Relationship | Meaning |
| --- | --- |
| `Inherits` | Explicit base class or base interface |
| `Implements` | Explicit interface on a class or struct |
| `ReferencesType` | Bound use of a project type, including generic arguments |
| `Calls` | Explicit invocation resolved to a method |
| `Creates` | Object creation resolved to a project type |

File edges originate at the referring file. Type references and inheritance
point to every declaration file of a partial target; method calls and construction
point to the resolved method/constructor file when available. Same-file edges
and type-level self-edges are omitted, while calls across partial-type files
retain file edges.

Targets use static binding. Runtime virtual dispatch, reflection, dynamic
injection, arbitrary string lookup, and implicit calls for operators, `foreach`,
`await`, and property/event access are not recovered.

## Cross-graph JSON contract

The third document is `{ "schemaVersion": 1, "edges": [...], "diagnostics": [...] }`.
It contains no nodes or internal code-to-code / asset-to-asset edges.

| Relationship | Source ID | Target ID | Evidence |
| --- | --- | --- | --- |
| `UsesScript` | Original asset GUID | Original code-node ID | Attached script and object instance |
| `ReferencesAsset` | Original code-node ID | Original asset GUID | Serialized field declaration and configured instance |
| `LoadsAsset` | Original code-node ID | Original asset GUID | Bound constant load call |

Each edge has `sourceNodeId`, `targetNodeId`, `relationship`, `codeFilePath`, and
`sites`. IDs are copied from the existing graphs without prefixes. Because the
code graph is type-level, `codeFilePath` anchors the edge to its declaring file
without replacing code nodes or partial declarations.

Sites contain `kind` and optional `ownerAssetGuid`, `objectPath`, `propertyPath`,
`member`, one-based `line`/`column`, and `lookupKey`, plus `editorOnly`. Equivalent
edges are deduplicated while distinct instance/collection-element sites remain.
Inherited fields point to their declaring type and file.

Supported evidence is ordinary serialized Unity object fields, one-dimensional
arrays/lists, and constant `Resources.Load`, `Resources.LoadAsync`, and
`AssetDatabase.LoadAssetAtPath` calls. Only persistent asset-file targets are
linked; local scene/prefab objects remain local. Co-dependencies alone do not
establish a code-to-asset reference. Addressables and arbitrary wrapper-method
data flow are outside this collector.

Ambiguous/dynamic loads, missing targets, built-in scripts, dirty assets/scenes,
and unsupported nested or managed-reference structures produce diagnostics
instead of guessed edges. The [Unity compatibility check](../../tests/CodeGraphExtractor.Tests/Integration/README.md#unity-code-to-asset-fixture)
exercises these exports and verifies preservation of the original files.
