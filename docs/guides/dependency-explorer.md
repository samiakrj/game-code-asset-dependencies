# Unity Dependency Explorer

Unity Dependency Explorer is the Avalonia desktop application.
It displays related nodes after you select an asset or code type.
It uses the existing Analysis API and graph engines.

The application supports three graph modes: **Assets**, **Code**, and **Code ↔ Assets**.

## Build and run

Use the .NET 10 SDK.
On Windows, install the Microsoft Edge WebView2 runtime.
See the [NativeWebView requirements](https://docs.avaloniaui.net/docs/app-development/embedding-web-content) for platform details.

From the repository root, run:

```powershell
dotnet run --project src/DependencyExplorer.Desktop
```

The application starts the Analysis API in its own process on a free loopback port.
You do not start the API separately. The API starts Unity for analysis.

The project pins Avalonia 12.1.6 and Avalonia.Controls.WebView 12.1.1.
It includes Cytoscape.js 3.33.1 and its MIT license under `Renderer/Web/vendor`.
The renderer loads its JavaScript files from the application directory.

## Demo with a Unity project

1. Install the Editor version required by the project.
2. Save all scene, prefab, and asset changes.
3. If the exporter package is absent, close Unity before analysis.
4. On the start page, click **Open project…**, or press Ctrl+O.
5. Select the project root folder.
6. Click **Analyze**.
7. If the exporter package is absent, click **Install package**.
8. Wait for **Analysis completed**.
9. In the **Graph** box, select **Assets**, **Code**, or **Code ↔ Assets**.
10. Enter a name, path, type, qualified name, or ID in the search field.
11. Select a result.

The project root must contain `Assets`, `Packages`, and `ProjectSettings`.
You can also type or paste the folder path.
The start page lists the last 10 projects that you opened. Click a project to open it again.
If a listed folder is no longer a Unity project root, the application removes it from the list.
The API installs a missing exporter, as described in the [API guide](analysis-api.md#project-prerequisites).

### Exporter package consent

Before **Analyze** or **Rebuild**, the application checks for the exporter package `com.gamedev.asset-dependency-visualizer`.
If the package is absent, a dialog asks for permission to install it.

| Button | Result |
| --- | --- |
| **Install package** | The analysis starts. The API installs the package. |
| **Cancel** | The analysis stops. The application does not change the project. |

If the project is open in Unity, the API cannot install the package.
The **Unity must be closed** dialog opens. Save your work, close Unity, and click **Analyze** again.

## Saved graphs

The application loads the saved graphs when you select a project root.
Click **Open**, or type or paste the path in the toolbar.
After you stop typing for 0.5 seconds, the application loads the graphs.
An incomplete path does not show an error.
The status bar shows when the API created the graphs and if they are current:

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
| **Connected only** | Hide nodes that have no dependency and no dependent in the current mode. |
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
The text under the selector gives the number of changed files, matched nodes, and files that match no node.
Click the refresh button next to the selector to read the commit history and the git changes again, for example after you edit a file.
Hover over the text to see the files that match no node, for example deleted files.
The project must be in a git repository.
An analysis or a project change sets the selector to **All**.

## Appearance

Select **View** > **Theme** > **System**, **Light**, or **Dark**.
**System** follows the Windows setting. The graph canvas uses the same theme.

## Settings

The application keeps these settings between sessions:

- The theme.
- The window size, and if the window is maximized.
- The width of each side pane, and if it is open.
- The recent projects.

The settings file is `%AppData%\Refscope\settings.json`.
To reset all settings, close the application and delete this file.
If the file is damaged, the application uses the default settings and keeps the damaged file as `settings.json.bak`.

To see the version and the license, select **Help** > **About Refscope**.

## Side panes

Drag the edge of the **Explorer** or the **Inspector** pane to change its width.
If you drag a pane narrower than 200 pixels, it collapses to a thin tab.
To open a collapsed pane, click its tab or drag its edge.
Press Ctrl+B to show or hide the **Explorer**. Press Ctrl+Alt+B to show or hide the **Inspector**.

## Focus and readability

The canvas shows at most **60 nodes** and **180 directed edges**.
It gives priority to the selected node and its direct relationships.
The complete query results remain available in the lists.
The text above the canvas reports nodes and edges that the canvas omits.

| Control | Action |
| --- | --- |
| Click a graph node | Select that node and update its details and queries. |
| Click a graph edge | Show the edge on the **Edge** tab. See [Details panel](#details-panel). |
| Right-click a node in a list | Open the node menu. See [Node menu](#node-menu). |
| Click a query-list item | Select that item as the new node. |
| **Transitive** | Add indirect dependencies to the canvas. |
| **Impact** | Add nodes that can depend on the selected node. |
| Fit button, or Ctrl+0 | Fit the visible graph inside the canvas. |
| Mouse wheel | Zoom. |
| Drag the canvas | Pan. |
| **Analyze**, or F5 | Update the changed graphs. |
| **Rebuild**, or Ctrl+F5 | Create all graphs again. Use after you rename a serialized field. |
| **Cancel**, or Esc | Cancel the HTTP operation. |
| **File** > **Clean up project…** | Delete the saved graphs or remove the exporter. See [Clean up a project](#clean-up-a-project). |

![The selected node uses its dependencies. Its dependents can be affected by a change.](../images/dependency-queries.svg)

| Color | Meaning |
| --- | --- |
| Blue | Selected node. |
| Green | Direct dependency. |
| Orange | Direct dependent. |
| Gray | Additional transitive or impact node. |
| Gold border | Node that matches the selected git changes. |
| Dashed edge | Code-Asset relationship with at least one potential reference site. |

Arrows point from a node to its dependency.
A node can have several roles. The first assigned role controls its color.
The selected node always stays blue.

The Code Graph canvas combines parallel relationships into one visible dependency edge.
The Code-Asset Graph canvas labels edges by relationship type.
The graph engines calculate queries. Cytoscape arranges the supplied nodes.
Cycles can make the layout less clear.

## Details panel

The right side of the window has these tabs:

| Tab | Content |
| --- | --- |
| **Node** | Details of the selected node. Below them, the query tabs **Dependencies**, **Dependents**, **Transitive**, **Impact**, and **Changes**. |
| **Edge** | The source, target, relationship, and code file of the clicked edge. For a Code-Asset edge, also each reference site with its kind, member, line, and column. |
| **Diagnostics** | Code-Asset diagnostics, for example an unresolved dynamic load key. The tab shows only in **Code ↔ Assets** mode, and only when diagnostics exist. |

A node selection opens the **Node** tab. An edge click opens the **Edge** tab.
On the **Diagnostics** tab, a diagnostic that names a C# file shows its code as a button. Click the button to open the file.

### Node menu

Right-click a node in the node list, or in the **Dependencies**, **Dependents**, **Transitive**, or **Impact** list, to open its menu.

| Item | Action |
| --- | --- |
| **Open file** | Open the file in its default application. |
| **Show in folder** | Open the folder that contains the file. On Windows, Explorer selects the file. |
| **Copy name** | Copy the node name. |
| **Copy path** | Copy the project-relative path, without a line number. |
| **Copy ID** | Copy the node ID. |

The application finds a package file in `Packages/` or in `Library/PackageCache/`.
If the file does not exist, the notice bar shows an error.

## Analysis and errors

Analysis disables duplicate requests, cleanup, and project changes until the request ends.
The client timeout is 30 minutes.
Cancellation follows the [API rules](analysis-api.md#publication-and-cancellation).

The application updates all three modes after all outputs pass validation.
An analysis failure preserves the previous results for the same project.
Changing the project path clears the displayed graphs, the **Changes** tab, and the stage times.
The status area displays the API error details.
Graph creation and queries run outside the UI thread.
The application ignores results from an outdated selection.
A graph-mode change clears the selection and canvas.

### Stage times

After an analysis, the status bar shows the stage groups that took the most time.
For example: **(Unity 22.8 s, Roslyn 9.4 s)**.
It shows each group that takes at least 0.1 s and at least 10 % of the total time.
To see the time of each stage, hold the pointer on the clock icon in the status bar.

| Stage | Work | Group |
| --- | --- | --- |
| `git`, `fingerprint` | Change checks. Usually less than 0.2 s. | Checks |
| `unity` | Editor start, import, and exports. | Unity |
| `roslyn.load`, `roslyn.compileCheck`, `roslyn.codeGraph`, `roslyn.codeAssetEdges` | C# extraction. | Roslyn |
| `write` | Write the graph files to disk. | Write |

The tooltip lists the stages in the order that they finished.
Publication is not a stage, so the sum of the stages is a little less than the total.

### Changes tab

After an analysis publishes new graphs, the status bar gives the number of changes.
For example: **Changes: +1 / −0 code nodes, +3 / −0 code edges.**

The **Changes** tab lists the nodes that the analysis added or removed in the current mode.

- Click an added node to select it.
- Removed nodes are gray. You cannot select them, because the graph does not contain them.
- The summary gives the number of added and removed edges. The tab does not list edges.

![The Changes tab after a C# change. The status bar gives the stage time and the changes. The added class is selected.](../images/dependency-explorer-changes.png)

The tab compares the new graphs with the graphs that they replaced.
The API keeps only these two graph sets.
After the first analysis, the tab has no comparison.
A graph-mode change updates the tab.

## Clean up a project

1. Close the project in Unity.
2. Click **File** > **Clean up project…**.
3. Select one or both items:
   - **Delete saved graphs and cache** deletes `Library/CodeGraphExtractor/`. The API also removes its cached Roslyn results.
   - **Remove the exporter package** deletes `Packages/com.gamedev.asset-dependency-visualizer/`.
4. Click **Delete**.

The dialog shows the full path of each folder.
**Delete** stays disabled until you select an item.
After a deletion, the application clears the displayed graphs.
After you delete the saved graphs, the next **Analyze** runs Unity.
The next analysis that runs Unity installs a removed exporter again.

The API does not remove an exporter that `Packages/manifest.json` declares.
Remove that package in Unity Package Manager.
For the API rules, see [Remove the exporter and saved data](analysis-api.md#remove-the-exporter-and-saved-data).

## Architecture

![The API creates graph files. The graph engines answer queries for the desktop application.](../images/analysis-flow.svg)

| Component | Responsibility |
| --- | --- |
| `AnalysisApi` | Validate the project, run Unity and extraction, and publish graph files. |
| `ApiHost` | Start the Analysis API in the desktop process on a free loopback port. Stop it when the application closes. |
| `AnalysisApiClient` | Send HTTP requests. Download the graphs and graph comparisons. Delete the saved data and the exporter. |
| `AssetGraphEngine`, `CodeGraphEngine` | Load graphs and answer dependency queries. |
| `CodeAssetGraphEngine`, `CodeAssetGraphAdapter` | Validate cross-graph relationships and query them using nodes from both base graphs. |
| `EngineGraphAdapter<TNode>` | Convert engine results to node details and a limited graph view. |
| `MainWindow` | Manage project selection, analysis, search, modes, query lists, and the details tabs. |
| `FileService` | Find a node file in the project or the package cache. Open the file or its folder. |
| `GraphRenderer` | Manage NativeWebView and the `renderGraph(data)`, `nodeSelected`, and `edgeSelected` messages. |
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

Potential links participate in traversal. The canvas draws them as dashed edges.
The **Diagnostics** tab lists the references that the extractor could not resolve.

## Tests

Run the normal tests after the build:

```powershell
dotnet test --solution GraphEngine.slnx --no-build
```

`DependencyExplorer.Tests` checks query direction, node details, and additional transitive and impact nodes.
It also checks a 10,000-neighbor limit case, dense graphs, invalid inputs, HTTP contracts, errors, and project-folder validation.

For a live desktop check, run these commands.
The check starts the Analysis API in its own process.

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
It checks the empty canvas, selection, JavaScript node clicks, details, and the fit button in all three modes.
It also checks these items:

- If the fixture has no exporter, **Cancel** in the consent dialog leaves the manifest, the package, and the graphs unchanged.
- If the fixture has no exporter, an open Editor lock shows the **Unity must be closed** dialog and blocks the installation.
- A typed path loads the saved graphs without a click.
- The status tooltip lists the stage times.
- **Uncommitted** lists the code node of an edited C# file. The script commits the project to a new git repository first.
- The **Commit…** list selects the fixture commit with the keyboard.
- After a C# change, the **Changes** tab lists the new type and selects it.

On Windows, it also opens and cancels the folder picker.

The test can import files and change the disposable project `Library` directory.
For a visual check, use the demo steps to select a folder, pan, zoom, and fit the graph.

Unity 2022.3 can fail to write files at deeply nested Windows paths.
Use a short local path.
The preparation script also converts the controlled fixture from file-scoped to block namespaces for Unity 2022.3.
