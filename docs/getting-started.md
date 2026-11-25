# Getting started

Use the API and desktop application to analyze a Unity project.
Use the CLI to create graph files from a terminal.

## Prerequisites

| Tool | Requirement |
| --- | --- |
| .NET | .NET 10 SDK. |
| Unity | Unity 2022.3 or later. Use the exact Editor version in `ProjectSettings/ProjectVersion.txt`. |
| Windows | Required for the desktop application. |
| WebView2 | Required for the desktop application on Windows. |

Unity imports and Editor initialization run project code.
Source generators run inside the extractor process.

## Build and test

Run these commands from the repository root:

```sh
dotnet restore GraphEngine.slnx
dotnet build GraphEngine.slnx --no-restore
dotnet test --solution GraphEngine.slnx --no-build
```

The normal .NET tests include a controlled fixture with a portable compilation manifest.
See [Testing](guides/testing.md) for the additional Unity checks.

## Analyze through the API

1. Save all scene, prefab, and asset changes.
2. If the exporter package is absent, close Unity for the first analysis request.
3. Start the API:

   ```sh
   dotnet run --project src/AnalysisApi
   ```

4. Open `http://127.0.0.1:5288/swagger`.
5. Expand `POST /api/unity/analysis`.
6. Click **Try it out**.
7. Enter the project folder in the request body:

   ```json
   { "projectPath": "C:/Games/MyGame" }
   ```

8. Click **Execute**.

The API installs its bundled exporter when the project has no exporter package.
The API does not ask first. The desktop application asks before it starts an analysis.
It preserves existing installations. It uses a connected Editor or starts Unity in the background.
The first import can take several minutes.

The response gives the output paths and graph counts.
The API stores results under `Library/CodeGraphExtractor/`.
See the [API guide](guides/analysis-api.md) for downloads, errors, and cancellation.

| Output | Contents |
| --- | --- |
| `asset-graph.json` | Imported assets, their Unity GUIDs, and asset dependencies. |
| `code-graph.json` | C# source types, type dependencies, and file dependencies. |
| `code-asset-edges.json` | Connections between existing asset nodes and code nodes. |

The manual asset scanner uses the name `scan_output.json`. Its format matches `asset-graph.json`.

## View a graph

To start the desktop application, run this command. The application starts the Analysis API itself.

```sh
dotnet run --project src/DependencyExplorer.Desktop
```

1. On the start page, click **Open project…** and select the Unity project folder.
2. Click **Analyze**.
3. In the **Graph** box, select **Assets**, **Code**, or **Code ↔ Assets**.
4. Select a node to display its dependencies.

See the [Dependency Explorer guide](guides/dependency-explorer.md) for controls and screenshots.

## Scan a Unity project

Use the Unity scan window when you need only an asset graph.

1. Add `unity/com.gamedev.asset-dependency-visualizer` as a local package through Unity Package Manager.
2. Open **Window > Scan Asset Dependencies**.
3. Click **Get Total Assets**.
4. Click **Start Scan**.
5. Select an output folder outside the project `Assets/` folder.
6. Click **Save Scan**.

The window saves only a completed scan.
For code graphs and code-to-asset edges, follow the [extractor guide](guides/code-extraction.md).

## Documentation

The [documentation overview](index.md) lists the guides and explains the graph terms.
The [architecture guide](architecture.md) explains the components.
The [contribution guide](../CONTRIBUTING.md) explains branch, test, and PR requirements.

## Repository layout

| Directory | Contents |
| --- | --- |
| `src/GraphExtraction/` | Code graph extraction, code-to-asset edges, and shared extraction code. |
| `src/GraphEngine/` | Graph loaders and dependency queries. |
| `src/AnalysisApi/`, `src/CodeGraph.Cli/` | HTTP and command-line entry points. |
| `src/DependencyExplorer.*` | The desktop application. |
| `unity/` | Unity Editor scanners and exporters. |
| `docs/` | Guides and documentation site configuration. |
| `tests/` | Unit tests, integration tests, expected results, and Unity fixtures. |
