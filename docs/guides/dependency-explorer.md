# Unity Dependency Explorer

Unity Dependency Explorer is the Avalonia desktop application.
It displays related nodes after you select an asset or code type.
It uses the existing Analysis API and graph engines.

The application supports **Asset Graph**, **Code Graph**, and **Code-Asset Graph**.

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
8. Select **Asset Graph**, **Code Graph**, or **Code-Asset Graph**.
9. Enter a name, path, type, qualified name, or ID in the search field.
10. Select a result.

The project root must contain `Assets`, `Packages`, and `ProjectSettings`.
You can also enter the folder path directly.
The API installs a missing exporter, as described in the [API guide](analysis-api.md#project-prerequisites).

## Saved graphs

**Browse…** loads the saved graphs of the project.
The status line shows when the API created them and if they are current:

| Status | Next step |
| --- | --- |
| **They are current.** | No analysis is necessary. |
| **C# files changed.** | Click **Analyze**. Unity does not run. |
| **The project changed.** | Click **Analyze**. Unity runs. |

![Dependency Explorer with a selected prefab, its script dependency, and the dependency query list.](../images/dependency-explorer-assets.png)

The canvas stays empty until you select a node.
The result list shows the first 500 matches.
Use a more specific search to find other nodes.

### Filter the node list

| Control | Action |
| --- | --- |
| **Show connected nodes only** | Hide nodes that have no dependency and no dependent in the current mode. |
| **Packages** | Show or hide the nodes of each package under `Packages/`. |

The list hides the exporter package `com.gamedev.asset-dependency-visualizer` by default.
The filters change only the node list. Query lists and the canvas show all related nodes.

### Show git changes

The **Git changes** selector shows the nodes whose files git reports as changed.
It uses the [changes route](analysis-api.md#git-changes) and the loaded graphs. It does not start an analysis.

| Selection | Nodes |
| --- | --- |
| **All** | All nodes. |
| **Uncommitted** | Nodes of staged, unstaged, and untracked files. |
| **Commit…** | Nodes of the files in one commit. |
| **Since commit…** | Nodes of the files changed after a commit, plus uncommitted work. |

To show the nodes of a commit:

1. Select **Commit…** or **Since commit…**.
   The commit list opens. It shows the newest 100 commits that changed files in the project folder.
2. Select a commit in the list. You can also use the Up and Down arrow keys, then press Enter.

To use a commit that is not in the list, type its SHA or another git revision, for example `HEAD~3`. Then press Enter.

The node list shows only the matched nodes. The canvas gives them a gold border.
The text next to the selector gives the number of changed files, matched nodes, and files that match no node.
Click **Refresh** to read the commit history and the git changes again, for example after you edit a file.
Hover over the text to see the files that match no node, for example deleted files.
The project must be in a git repository.
An analysis or a project change sets the selector to **All**.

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
| **Analyze** | Update the changed graphs. |
| **Rebuild** | Create all graphs again. Use after you rename a serialized field. |
| **Cancel** | Cancel the HTTP operation. |

![The selected node uses its dependencies. Its dependents can be affected by a change.](../images/dependency-queries.svg)

| Color | Meaning |
| --- | --- |
| Blue | Selected node. |
| Green | Direct dependency. |
| Orange | Direct dependent. |
| Gray | Additional transitive or impact node. |
| Gold border | Node that matches the selected git changes. |

Arrows point from a node to its dependency.
A node can have several roles. The first assigned role controls its color.
The selected node always stays blue.

The Code Graph canvas combines parallel relationships into one visible dependency edge.
The Code-Asset Graph canvas labels edges by relationship type.
The graph engines calculate queries. Cytoscape arranges the supplied nodes.
Cycles can make the layout less clear.

## Analysis and errors

Analysis disables duplicate requests and project changes until the request ends.
The client timeout is 30 minutes.
Cancellation follows the [API rules](analysis-api.md#publication-and-cancellation).

The application updates all three modes after all outputs pass validation.
An analysis failure preserves the previous results for the same project.
Changing the project path clears the displayed graphs.
The status area displays the API error details.
Graph creation and queries run outside the UI thread.
The application ignores results from an outdated selection.
A graph-mode change clears the selection and canvas.

## Architecture

![The API creates graph files. The graph engines answer queries for the desktop application.](../images/analysis-flow.svg)

| Component | Responsibility |
| --- | --- |
| `AnalysisApi` | Validate the project, run Unity and extraction, and publish graph files. |
| `AnalysisApiClient` | Send HTTP requests and download the asset graph, code graph, and code-to-asset edges. |
| `AssetGraphEngine`, `CodeGraphEngine` | Load graphs and answer dependency queries. |
| `CodeAssetGraphEngine`, `CodeAssetGraphAdapter` | Validate cross-graph relationships and query them using nodes from both base graphs. |
| `EngineGraphAdapter<TNode>` | Convert engine results to node details and a limited graph view. |
| `MainWindow` | Manage project selection, analysis, search, modes, and query lists. |
| `GraphRenderer` | Manage NativeWebView and the `renderGraph(data)` / `nodeSelected(id)` messages. |
| `Renderer/Web` | Draw the supplied nodes and edges. Handle layout, pan, zoom, and clicks. |

The core project includes the existing API contract source files in its build.

## Code-Asset Graph

The desktop application builds the Asset and Code graphs first.
`CodeAssetGraphEngine` uses both to validate and load `code-asset-edges.json`.

| Relationship | Direction |
| --- | --- |
| `UsesScript` | Asset → code |
| `ReferencesAsset` | Code → asset |
| `LoadsAsset` | Code → asset |

Search results and node details identify each node as Asset or Code.
Each script appears as its code node. This mode lists a `.cs` asset only when a relationship names it.
Dependency queries follow outgoing cross-graph edges. Dependents and impact queries
follow incoming cross-graph edges. Asset-only and code-only edges are available
in their respective modes.

Potential links participate in traversal.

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
That project must be a git repository that contains `Assets/ExplorerSmokeComponent.cs`.

The test opens the real application and runs analysis.
It checks the empty canvas, selection, JavaScript node clicks, details, and **Fit graph** in all three modes.
The script commits the project to a new git repository.
The test then edits a C# file and selects **Uncommitted**. The node list must show the matching code node.
It also selects the fixture commit in the **Commit…** list.
On Windows, it also opens and cancels the folder picker.

The test can import files and change the disposable project `Library` directory.
For a visual check, use the demo steps to select a folder, pan, zoom, and fit the graph.

Unity 2022.3 can fail to write files at deeply nested Windows paths.
Use a short local path.
The preparation script also converts the controlled fixture from file-scoped to block namespaces for Unity 2022.3.
