# Getting started

Export and query Unity asset dependencies, C# type/file dependencies, and the
links between them. The .NET graph engines and Windows viewer use the original
asset and code graphs. A local Analysis API generates all three outputs for a
GUI without opening the Unity Editor UI. A separate Python toolkit produces
project reports.

| Output | Contents |
| --- | --- |
| `scan_output.json` | Imported assets and scripts from `Assets/` and packages, identified by Unity GUID, with asset dependencies |
| `code-graph.json` | C# type nodes, type relationships, and file relationships |
| `code-asset-edges.json` | Optional cross-graph edges using the existing IDs and code-file paths |

The API names its asset output `asset-graph.json`; the scan window defaults to
`scan_output.json`. Both use the same format.

## Prerequisites

- .NET 10 SDK for the backend and viewer
- Unity 2022.3 or later for the Editor package
- Python 3.10 or later for the independent reporting toolkit; standard library only
- Windows for the full solution build and WinForms viewer

Analyze trusted projects only. Unity imports and Editor initialization execute
project code even without Play Mode. The extractor runs source generators inside
its process; a generator load context is not a sandbox. Native local API clients
and configured Editor executables are trusted.

## Build and test

Run from the repository root:

```sh
dotnet restore GraphEngine.slnx
dotnet build GraphEngine.slnx --no-restore
dotnet test --solution GraphEngine.slnx --no-build
python -m unittest discover -s tools/unity-analysis-toolkit/tests
```

The .NET suite includes a controlled code-extraction fixture that does not
require Unity to be installed. Additional real-project and Unity checks are
described in the integration-testing guide below.

## Scan a Unity project

Add `unity/com.gamedev.asset-dependency-visualizer` through Unity Package Manager
as a local package. In Unity, open **Window > Scan Asset Dependencies**, click
**Get Total Assets**, then **Start Scan**. Choose an output folder and click
**Save Scan**. Save generated output outside the project's `Assets/` folder.

For code extraction and the optional third edge file, follow the
[extractor guide](guides/code-extraction.md).

## Analyze through the API

Start the Analysis API:

```sh
dotnet run --project src/AnalysisApi
```

Open `http://127.0.0.1:5288/swagger` to browse and test the endpoints, or
`POST {"projectPath": "..."}` to `http://127.0.0.1:5288/api/unity/analysis`.
For a project without the exporter, close Unity once and let the first extraction
request install the bundled package automatically. Existing installations are
preserved. The API reuses a connected Editor or launches Unity in the background.
Graphs are stored in `Library/CodeGraphExtractor/` and returned by `GET` endpoints. See the
[Analysis API guide](guides/analysis-api.md) for requests and downloads.

## View a graph

For the new desktop platform, run `dotnet run --project src/DependencyExplorer.Desktop`
with AnalysisApi running separately. Select a Unity project, analyze it, and
search/select a node to render its focused neighborhood. See the
[Dependency Explorer guide](guides/dependency-explorer.md).

The original GraphViewer remains available as a reference tool:

```sh
dotnet run --project src/GraphViewer
```

Select the asset or code mode before opening the corresponding JSON file. The
viewer loads those two formats separately. See the [viewer guide](guides/viewer.md)
for controls and a screenshot. Cross-graph visualization is separate work.

## Documentation

| Topic | Home |
| --- | --- |
| Code/edge export, .NET API, and JSON contracts | [Extractor guide](guides/code-extraction.md) |
| How code-to-asset edges are resolved, with implementation links | [Edge resolution](guides/asset-linking.md) |
| HTTP endpoints for GUIs, prerequisites, and errors | [Analysis API guide](guides/analysis-api.md) |
| Viewer controls and graph engine responsibilities | [Viewer guide](guides/viewer.md) |
| Expected-graph comparison and the real Unity compatibility fixture | [Integration testing](guides/testing.md) |
| Python report commands, options, and output descriptions | [Unity Analysis Toolkit](guides/python-toolkit.md) |
| Branches, validation before review, and pull requests | [Contributing](../CONTRIBUTING.md) |

## Repository layout

```text
src/       .NET extractors, CLI, Analysis API, graph engines, and Windows viewer
docs/      Guides, API reference, and generated documentation site
tests/     Unit/integration tests, expected graphs, and Unity fixtures
tools/     Independent Python analysis toolkit
unity/     Unity Editor asset scanner, reference/compilation exporters, and batch entry point
```
