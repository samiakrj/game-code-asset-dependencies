# Graph viewer

GraphViewer is the Windows application for asset, code, and code-to-asset graphs.
It loads JSON files that the API or CLI created.
See [Getting started](../getting-started.md) for requirements and graph creation.

Unity Dependency Explorer is a separate application.
Its current modes cover asset and code graphs.
See the [desktop guide](dependency-explorer.md) for that application.

## Open a graph

From the repository root, run:

```sh
dotnet run --project src/GraphViewer
```

The mode button names the **next** mode.
It cycles through Asset → Code → Code-Asset → Asset.

| Current mode | Button label | File to open |
| --- | --- | --- |
| Asset | **Code Graph** | `asset-graph.json` or `scan_output.json`. |
| Code | **Code-Asset Graph** | `code-graph.json`. |
| Code-Asset | **Asset Graph** | `code-asset-edges.json`. |

To open an asset graph:

1. Start the viewer in Asset mode.
2. Click **Open JSON...**.
3. Select the asset graph file.
4. Select a node in the left list.

![GraphViewer in Asset mode with a selected prefab and its script dependency.](../images/graph-viewer-assets.png)

To view code-to-asset edges:

1. Load the asset graph in Asset mode.
2. Click **Code Graph**.
3. Load the matching code graph through **Open JSON...**.
4. Click **Code-Asset Graph**.
5. Load the matching edge document through **Open JSON...**.
6. Select a node in the left list.

Use all three files from the same analysis result.
Code-Asset mode requires the asset and code graphs first.
A new asset or code graph clears the previously loaded code-to-asset graph.

![GraphViewer in Code-Asset mode with an asset connected to its script type.](../images/graph-viewer-code-assets.png)

## Read the graph

Arrows point from a node to its dependency.

| Query | Result |
| --- | --- |
| **Dependencies** | Nodes that the selected node uses directly. |
| **Dependents** | Nodes that use the selected node directly. |
| **Transitive** | Direct and indirect dependencies. |
| **Impact Set** | Nodes that can be affected by a change to the selected node. |

![A selected node connects to dependencies and dependents. Transitive and impact queries extend those paths.](../images/dependency-queries.svg)

Drag a pane divider to change the widths of the list, graph, and details.
In Code-Asset mode, a dashed connection has only potential sites.
A solid connection has at least one resolved site.

## Graph engines

The viewer uses `AssetGraphEngine`, `CodeGraphEngine`, and `CodeAssetGraphEngine`.
These engines load and query the graph files independently of the HTTP API.

An asset scan requires an `items` array.
A code graph requires schema version 1 and `nodes`, `edges`, and `fileEdges` arrays.
Empty arrays are valid.
The loaders validate collections, IDs, and edge endpoints.
Code edges retain their relationship labels.

If validation fails, the viewer keeps the previously loaded graph.
