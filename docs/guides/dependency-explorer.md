# User guide

Refscope shows the dependencies in a Unity project.
Select an asset or a C# type. Refscope shows what it uses and what uses it.

This guide uses a small sample project. The numbers in each screenshot match the numbered steps or items below it.

## Before you start

- Install Refscope. See [Install](../getting-started.md#install-refscope).
- Install the Unity Editor version that your project uses.
- Save all scene, prefab, and asset changes in Unity.
- For the first analysis of a project, close the project in Unity.

## Open a project

![The Start page with the Open project button and the recent projects.](../images/start.png)

1. Click **Open project…** and select the Unity project folder.
   The folder must contain `Assets`, `Packages`, and `ProjectSettings`.
2. Or, click a project under **RECENT**. The list keeps the last 10 projects.

You can also type or paste the folder path in the toolbar. Press Ctrl+O to open a project at any time.

If the project has saved graphs, Refscope loads them. The status bar tells you if the graphs are current:

| Status | Next step |
| --- | --- |
| **They are current.** | Use the graphs. |
| **C# files changed.** | Click **Analyze**. Unity does not run. |
| **The project changed.** | Click **Analyze**. Unity runs. |

## Analyze the project

1. Click **Analyze**, or press F5.
2. The first time, Refscope asks to install its Unity exporter package in the project.

   ![The dialog that asks to install the exporter package.](../images/consent.png)

   1. Click **Install package** to continue.
   2. Click **Cancel** to stop. Refscope does not change the project.

3. Wait for the analysis to complete.

   ![The window during an analysis.](../images/analyzing.png)

   1. Click **Cancel**, or press Esc, to stop the analysis.
   2. The status bar shows the current step.
   3. The progress bar shows the running stage, the elapsed time, and the time left, for example **Running Unity · 0:42 · about 2 min left**.

   Refscope estimates the time left from the last analysis of the project. The first analysis has no estimate, so the bar only moves.

The first analysis imports the project in Unity. This can take several minutes.
The next analyses run Unity only when assets, settings, or the C# file list change.

![The window after the analysis.](../images/analyzed.png)

1. The **Explorer** lists the nodes of the graph.
2. The **Changes** tab lists the nodes that the analysis added or removed.
3. The status bar shows the time of the analysis and the number of changes.
4. Hold the pointer on the clock to see the time of each analysis stage.

If the project is open in Unity, the **Unity must be closed** dialog opens. Save your work, close Unity, and click **Analyze** again.

Click **Rebuild**, or press Ctrl+F5, to create all graphs again. Use it after you rename a serialized field.

## Explore a node

![The main window with a selected prefab.](../images/main-window.png)

1. The project folder. Click **Open** to select a different project.
2. **Analyze** updates the graphs.
3. **Graph** selects the graph mode. See [Graph modes](#graph-modes).
4. Click a node in the **Explorer** list.
5. The graph shows the selected node in blue, its dependencies in green, and its dependents in orange.
6. The **Inspector** shows the type, the path, and the ID of the node.
7. The tabs list the **Dependencies**, **Dependents**, **Transitive** dependencies, and **Impact** of the node.

Arrows point from a node to its dependency.
Click a node in the graph or in a tab list to select it.
Scroll to zoom. Drag the canvas to pan. Press Ctrl+0 to fit the graph.

To go back to the previous node, click the back arrow above the graph, press Alt+Left, or press the mouse back button.
To go forward again, click the forward arrow or press Alt+Right.
The history keeps the last 50 nodes. A change of the graph mode or of the graphs clears it.

### Find a node

Type a name, path, type, or ID in the search box, or press Ctrl+F.
The list shows the first 500 matches.

| Control | Action |
| --- | --- |
| **Connected only** | Hide the nodes that have no dependency and no dependent. |
| **Packages** | Show or hide the nodes of each package under `Packages/`. |

Right-click a node in a list to open its menu:

| Item | Action |
| --- | --- |
| **Open file** | Open the file in its default application. |
| **Show in folder** | Open the folder that contains the file. |
| **Copy name**, **Copy path**, **Copy ID** | Copy the value to the clipboard. |

### Show indirect dependencies

![The graph with Transitive on.](../images/transitive.png)

1. Click **Transitive**.
2. The graph adds the dependencies of the dependencies in gray.
3. The **Transitive** tab lists all of them.

### Find what a change can break

![The graph with Impact on for a script.](../images/impact.png)

1. Select the node that you plan to change, for example `Health.cs`.
2. Click **Impact**.
3. The graph adds each node that a change to the selected node can affect.
4. The **Impact** tab lists all of them.

### Inspect an edge

![The Edge tab for a prefab-to-material edge.](../images/edge.png)

1. Click an edge in the graph.
2. The **Edge** tab opens.
3. It shows the source, the target, and the number of reference sites.

## Graph modes

| Mode | Nodes | Edges |
| --- | --- | --- |
| **Assets** | Unity assets: prefabs, materials, textures, scripts. | One asset uses another asset. |
| **Code** | C# types. | One type uses another type. |
| **Code ↔ Assets** | Assets and C# types. | An asset uses a script, or code references or loads an asset. |

Press Ctrl+1, Ctrl+2, or Ctrl+3 to change the mode.

### Connect code and assets

![The Code ↔ Assets graph for the Weapon class.](../images/code-assets.png)

1. In **Graph**, select **Code ↔ Assets**.
2. Type a class name in the search box, for example `Weapon`.
3. Select the class.
4. `UsesScript` edges come from the prefabs that use the class.
5. A `ReferencesAsset` edge goes to the asset that the class references.

![The Edge tab for a ReferencesAsset edge.](../images/code-edge.png)

1. Click a `ReferencesAsset` edge.
2. The **Edge** tab shows the relationship and the C# file.
3. Each site shows where the reference is: the asset, the object, the property, and the line.

A dashed edge is a potential reference. Refscope found a possible target, but not a certain one.

### Diagnostics

![The Diagnostics tab with a dynamic asset path.](../images/diagnostics.png)

1. In **Code ↔ Assets** mode, click the **Diagnostics** tab. It shows only when diagnostics exist.
   When a node is selected, the tab shows only the diagnostics of that node. Without a selection, it shows all of them.
2. Each diagnostic tells you why Refscope could not find a link, for example a non-constant asset path.
3. Click **Open file** to open the C# file.

## Show git changes

Use git changes to see the nodes of the files that you changed. The project must be in a git repository.

![The Git changes list.](../images/git-sources.png)

1. Click the **Git changes** box.
2. Select the changes to show:

| Selection | Nodes |
| --- | --- |
| **All** | All nodes. |
| **Uncommitted** | The nodes of staged, unstaged, and untracked files. |
| **Commit…** | The nodes of the files in one commit. |
| **Since commit…** | The nodes of the files changed after a commit, and uncommitted work. |

![The uncommitted changes with a changed script selected.](../images/git-changes.png)

1. The selected changes.
2. Click refresh after you edit or commit a file.
3. The number of changed files, and the files that match no node.
4. The list shows only the changed nodes.
5. The graph gives a changed node a gold border.

For **Commit…** and **Since commit…**, select a commit in the list. Or, type a SHA or a revision such as `HEAD~3` and press Enter.

## Clean up a project

Remove the Refscope data from a project when you do not use Refscope with it.

![The Clean up project dialog.](../images/cleanup.png)

1. Close the project in Unity. Then click **File** > **Clean up project…**.
2. Select **Delete saved graphs and cache** to delete `Library/CodeGraphExtractor/`.
3. Select **Remove the exporter package** to delete `Packages/com.gamedev.asset-dependency-visualizer/`.
4. Click **Delete**.

The next analysis installs the exporter again.
Refscope does not remove an exporter that `Packages/manifest.json` declares. Remove it in Unity Package Manager.

## Layout and settings

- Drag the edge of a side pane to change its width. A pane narrower than 200 pixels collapses to a tab. Click the tab to open it.
- Press Ctrl+B to show or hide the **Explorer**. Press Ctrl+Alt+B to show or hide the **Inspector**.
- Select **View** > **Theme** > **System**, **Light**, or **Dark**.

Refscope keeps the theme, the window size, the panes, and the recent projects in `%AppData%\Refscope\settings.json`.
To reset the settings, close Refscope and delete the file.

Select **Help** > **Check for updates** to install a new version.
Select **Help** > **About Refscope** to see the version and the licenses.

## Keyboard shortcuts

| Keys | Action |
| --- | --- |
| Ctrl+O | Open a project. |
| F5 | Analyze. |
| Ctrl+F5 | Rebuild all graphs. |
| Esc | Cancel the analysis. |
| Ctrl+F | Find a node. |
| Ctrl+1, Ctrl+2, Ctrl+3 | Show the Assets, Code, or Code ↔ Assets graph. |
| Ctrl+0 | Fit the graph. |
| Alt+Left, Alt+Right | Go back or forward to a node that you selected before. |
| Ctrl+B | Show or hide the Explorer. |
| Ctrl+Alt+B | Show or hide the Inspector. |

## Reference

### Graph colors

| Color | Meaning |
| --- | --- |
| Blue | The selected node. |
| Green | A direct dependency. |
| Orange, dashed border | A direct dependent. |
| Gray | A transitive or impact node. |
| Gold border | A node that matches the git changes. |
| Dashed edge | A potential code-to-asset reference. |

The graph shows at most 60 nodes and 180 edges. The tab lists show all results.
The text above the graph tells you the number of nodes and edges that it does not show.

### Stage times

| Stage | Work |
| --- | --- |
| `git`, `fingerprint` | Change checks. |
| `unity` | Editor start, import, and exports. |
| `roslyn.*` | C# extraction. |
| `write` | Write the graph files. |

### Changes tab

The **Changes** tab compares the new graphs with the graphs that they replaced.
Click an added node to select it. A removed node is gray, because the graph does not contain it.
The first analysis of a project has no comparison.

For the analysis rules and the HTTP routes, see the [Analysis API guide](analysis-api.md).
