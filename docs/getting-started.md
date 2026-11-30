# Getting started

Install Refscope to analyze a Unity project.
Build from source to change the code, use the Analysis API, or use the CLI.

## Install Refscope

1. Open the [Releases](https://github.com/samiakrj/game-code-asset-dependencies/releases) page.
2. Download `Refscope-win-Setup.exe` and start it.
3. If Windows SmartScreen shows a warning, click **More info**, then click **Run anyway**. The installer has no code signature.

Refscope starts after the installation. To update it, select **Help** > **Check for updates**.
To use Refscope, read the [User guide](guides/dependency-explorer.md).

| Requirement | Version |
| --- | --- |
| Windows | Windows 10 or 11, 64-bit. |
| WebView2 | Included in Windows 11. For Windows 10, install the [WebView2 runtime](https://developer.microsoft.com/microsoft-edge/webview2/). |
| Unity | Unity 2022.3 or later. Use the Editor version in `ProjectSettings/ProjectVersion.txt`. |

Unity imports and Editor initialization run project code. Analyze only projects that you trust.

## Build from source

Install the .NET 10 SDK. Then run these commands from the repository root:

```sh
dotnet restore GraphEngine.slnx
dotnet build GraphEngine.slnx --no-restore
dotnet test --solution GraphEngine.slnx --no-build
```

See [Testing](guides/testing.md) for the Unity checks.

To start the desktop application, run:

```sh
dotnet run --project src/DependencyExplorer.Desktop
```

The application starts the Analysis API in its own process.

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
