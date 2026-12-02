# CADEX documentation

CADEX (Code-Asset Dependency Explorer) finds the dependencies in a Unity project.
It reads the saved assets and the C# source code, and it shows the asset graph, the code graph, and the links between them.

## Start here

| Task | Guide |
| --- | --- |
| Install CADEX or build it from source | [Getting started](getting-started.md) |
| Use the desktop application, step by step | [User guide](guides/dependency-explorer.md) |
| Send analysis requests through HTTP | [Analysis API](guides/analysis-api.md) |
| Create graphs through the CLI or .NET library | [Code extraction](guides/code-extraction.md) |
| Understand how the tool finds code-to-asset edges | [Asset linking](guides/asset-linking.md) |
| Read the component and folder descriptions | [Architecture](architecture.md) |
| Run tests and Unity fixtures | [Testing](guides/testing.md) |
| Publish a release | [Releasing](guides/releasing.md) |
| Look up public .NET types and methods | [.NET API reference](reference.md) |

## Graph terms

| Term | Meaning in this project |
| --- | --- |
| Asset | An imported Unity file, such as a prefab, material, texture, or script. |
| Node | An asset or C# source type in a graph. |
| Edge | A directed connection between two nodes. |
| Dependency | A node that the selected node uses. |
| Dependent | A node that uses the selected node. |
| GUID | The identifier that Unity stores in the `.meta` file for an asset. |
| Roslyn | The C# compiler tools that the extractor uses to understand source code. |
| Compilation manifest | A file that records Unity source files, references, and compiler settings. |
| Diagnostic | A message that explains an input error, missing target, or uncertain result. |
| Test fixture | A controlled project or data set used to check behavior. |

## Read the results

![An asset can use a script. Code can reference an asset or load an asset.](images/graph-relationships.svg)

A **resolved** edge identifies a target from saved data or a known value in the source code.
A **potential** edge identifies a possible target from the available source information.
Diagnostics explain incomplete or uncertain results.

The asset graph contains imported project files and package files.
The code graph contains C# source types.
See [diagnostics](guides/code-extraction.md#boundaries-and-diagnostics) for messages that the extractor records.
