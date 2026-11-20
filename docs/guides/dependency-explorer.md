# Unity Dependency Explorer

Unity Dependency Explorer is the Avalonia desktop application.
It displays related nodes after you select an asset or code type.
It uses the existing Analysis API and graph engines.

The application supports **Asset Graph** and **Code Graph** as separate modes.
Use [GraphViewer](viewer.md) to view code-to-asset edges.

## Build and run

Use the .NET 10 SDK.
On Windows, install the Microsoft Edge WebView2 runtime.
See the [NativeWebView requirements](https://docs.avaloniaui.net/docs/app-development/embedding-web-content) for platform details.

From the repository root, run:

```powershell
dotnet build GraphEngine.slnx
dotnet run --project src/AnalysisApi
```

In a second terminal, run:

```powershell
dotnet run --project src/DependencyExplorer.Desktop
```

The application connects to `http://127.0.0.1:5288`.
Start the API separately. The API starts Unity for analysis.

The project pins Avalonia 12.1.6 and Avalonia.Controls.WebView 12.1.1.
It includes Cytoscape.js 3.33.1 and its MIT license under `Renderer/Web/vendor`.
The renderer loads its JavaScript files from the application directory.

## Demo with a Unity project

1. Install the Editor version required by the project.
2. Save all scene, prefab, and asset changes.
3. If the exporter package is absent, close Unity before analysis.
4. Click **Browse…**.
5. Select the project root folder.
6. Click **Analyze**.
7. Wait for **Analysis completed**.
8. Select **Asset Graph** or **Code Graph**.
9. Enter a name, path, type, qualified name, or ID in the search field.
10. Select a result.

The project root must contain `Assets`, `Packages`, and `ProjectSettings`.
You can also enter the folder path directly.
The API installs a missing exporter, as described in the [API guide](analysis-api.md#project-prerequisites).

![Dependency Explorer with a selected prefab, its script dependency, and the dependency query list.](../images/dependency-explorer-assets.png)

The canvas stays empty until you select a node.
The result list shows the first 500 matches.
Use a more specific search to find other nodes.

## Focus and readability

The canvas shows at most **60 nodes** and **180 directed edges**.
It gives priority to the selected node and its direct relationships.
The complete query results remain available in the lists.
The status line reports nodes and edges that the canvas omits.

| Control | Action |
| --- | --- |
| Click a graph node | Select that node and update its details and queries. |
| Click a query-list item | Select that item as the new node. |
| **Include transitive** | Add indirect dependencies to the canvas. |
| **Include impact** | Add nodes that can depend on the selected node. |
| **Fit graph** | Fit the visible graph inside the canvas. |
| Mouse wheel | Zoom. |
| Drag the canvas | Pan. |
| **Cancel** | Cancel the HTTP operation. |

![The selected node uses its dependencies. Its dependents can be affected by a change.](../images/dependency-queries.svg)

| Color | Meaning |
| --- | --- |
| Blue | Selected node. |
| Green | Direct dependency. |
| Orange | Direct dependent. |
| Gray | Additional transitive or impact node. |

Arrows point from a node to its dependency.
A node can have several roles. The first assigned role controls its color.
The selected node always stays blue.

The canvas combines parallel code relationships into one visible dependency edge.
The graph engines calculate queries. Cytoscape arranges the supplied nodes.
Cycles can make the layout less clear.

## Analysis and errors

Analysis disables duplicate requests and project changes until the request ends.
The client timeout is 30 minutes.
Cancellation follows the [API rules](analysis-api.md#publication-and-cancellation).

An analysis failure clears the displayed graphs.
The status area displays the API error details.
Graph creation and queries run outside the UI thread.
The application ignores results from an outdated selection.
A graph-mode change clears the selection and canvas.

## Architecture

![The API creates graph files. The graph engines answer queries for the desktop application.](../images/analysis-flow.svg)

| Component | Responsibility |
| --- | --- |
| `AnalysisApi` | Validate the project, run Unity and extraction, and publish graph files. |
| `AnalysisApiClient` | Send HTTP requests and download the asset and code graphs. |
| `AssetGraphEngine`, `CodeGraphEngine` | Load graphs and answer dependency queries. |
| `EngineGraphAdapter<TNode>` | Convert engine results to node details and a limited graph view. |
| `MainWindow` | Manage project selection, analysis, search, modes, and query lists. |
| `GraphRenderer` | Manage NativeWebView and the `renderGraph(data)` / `nodeSelected(id)` messages. |
| `Renderer/Web` | Draw the supplied nodes and edges. Handle layout, pan, zoom, and clicks. |

The core project includes the existing API contract source files in its build.
The desktop application downloads the asset and code graphs separately.

## Tests

Run the normal tests after the build:

```powershell
dotnet test --solution GraphEngine.slnx --no-build
python -m unittest discover -s tools/unity-analysis-toolkit/tests
```

`DependencyExplorer.Tests` checks query direction, node details, and additional transitive and impact nodes.
It also checks a 10,000-neighbor limit case, dense graphs, invalid inputs, HTTP contracts, errors, and project-folder validation.

For a live desktop check, start AnalysisApi first.
Then run:

```powershell
$fixture = & ./tests/DependencyExplorer.Desktop.Smoke/Prepare-Fixture.ps1
dotnet run --project tests/DependencyExplorer.Desktop.Smoke -- $fixture
```

The script creates a disposable project with a short temporary path.
It copies the controlled fixture, converts namespaces for Unity 2022.3, installs the exporter, and adds a prefab-to-script reference.
The script prints the project path.
You can also supply another disposable project with a dependency in each graph mode.

The test opens the real application and runs analysis.
It checks the empty canvas, selection, JavaScript node clicks, details, and **Fit graph** in both modes.
On Windows, it also opens and cancels the folder picker.

The test can import files and change the disposable project `Library` directory.
For a visual check, use the demo steps to select a folder, pan, zoom, and fit the graph.

Unity 2022.3 can fail to write files at deeply nested Windows paths.
Use a short local path.
The preparation script also converts the controlled fixture from file-scoped to block namespaces for Unity 2022.3.
