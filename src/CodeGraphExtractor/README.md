# Unity Editor C# code graph

This extractor creates type and file dependency JSON from the active **Editor**
compilation. It includes types declared under the Unity project's `Assets/` tree.
Project-local and external packages participate in binding but are not graph
nodes. Player and platform-only compilations are outside this graph.
Unity 2022.3 or later is required.

## Run with an open Unity Editor

Install `unity/com.gamedev.asset-dependency-visualizer` as a local Unity package.
In Unity, choose **Tools > Code Graph > Export Unity Compilation Manifest**.
Then run from this repository with .NET 10:

```sh
dotnet run --project src/CodeGraph.Cli -- \
  --project /path/to/unity-project \
  --output code-graph.json
```

The manifest is saved under the project's `Library/CodeGraphExtractor/` directory.
Its `schemaVersion` is `1`. Each assembly records source and reference paths,
compiler options, analyzer DLLs, additional files, and analyzer configuration.
Export it again after changing scripts, packages, defines, or build settings.
The CLI reads this existing manifest and does not open Unity by default.

For unattended runs, add `--unity-editor /path/to/Unity` to refresh the manifest
first. This requires the project to be closed in any other Editor. The CLI
checks the executable's `-version` against `ProjectSettings/ProjectVersion.txt`
before opening the project. `UNITY_EDITOR_PATH` alone does not trigger refresh.

## API

```csharp
CodeGraph graph = new UnityEditorCodeGraphExtractor().ExtractCodeGraph(projectPath);
string json = CodeGraphJsonSerializer.SerializeCodeGraph(graph);
```

The extractor checks the manifest's project and Editor version, runs Unity's
Roslyn source generators with their additional files and analyzer configuration,
then checks for compilation errors. This path is validated with Unity 2022.3.
Generated code participates in semantic binding, but generated syntax trees are
not graph nodes because they are outside `Assets/`. Dependencies originating
only in generated code are not emitted.
Unity response files and additional compiler arguments are parsed by Roslyn and
applied to the compilation, including nullable settings, defines, language
version, unsafe code, signing, references, and source generator inputs. Relative paths
are resolved from the Unity project root; reference lookup also uses `/lib`
directories and the directories of the manifest's compiled references.
Missing response files and invalid compiler options cause an error identifying
the assembly. It never returns a partial graph.

## JSON contract

The graph JSON has `schemaVersion: 1`, `nodes`, `edges`, and `fileEdges`.
Each node is a project type with an assembly-qualified declaration ID and a
`declarations` list of file paths and one-based lines. Partial types have one
node and all included declaration locations. Generic IDs encode arity, so renaming a type
parameter does not change the ID. Type edges describe deduplicated relationships;
file edges retain cross-file provenance. See
[example-code-graph.json](example-code-graph.json) for a minimal output example.
This document is an extractor contract for a later code/asset merge. The
existing GraphEngine and GraphViewer consume asset scan JSON, not this JSON.

- `Inherits`: an explicitly named base class or base interface.
- `Implements`: an explicitly named interface on a class or struct.
- `ReferencesType`: a bound use of a project type, including generic arguments.
- `Calls`: an explicit invocation resolved to a method.
- `Creates`: an object creation resolved to a project type.

File edges use the file containing the dependency as their source. For a
partial target, type references and inheritance point to all declaration files;
method calls and construction point to the resolved method or constructor file
when available. Same-file edges and type-level self-edges are omitted. Cross-file
calls within a partial type remain file edges.

Targets use static binding. Runtime virtual dispatch, reflection, dynamic
injection, string lookup, and implicit calls for operators, `foreach`, `await`,
and property or event access are not recovered.
