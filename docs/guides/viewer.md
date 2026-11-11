# Graph viewer

The Windows viewer opens the original asset and code graph JSON formats
separately. It does not load `code-asset-edges.json` or display cross-graph links.
See the [root guide](../getting-started.md) for prerequisites and graph generation.

## Open a graph

Run from the repository root:

```sh
dotnet run --project src/GraphViewer
```

1. The viewer starts in asset mode. Click **Open JSON...** and choose an asset scan.
2. Select a node in the left list to show its graph and details.
3. Use **Dependencies**, **Dependents**, **Transitive**, and **Impact Set** to
   inspect direct references, reverse references, all reachable dependencies,
   and nodes affected by a change.
4. To open a code graph, click **Code Graph**, then **Open JSON...**. The mode
   button names the mode it switches to; in code mode it reads **Asset Graph**.

Drag the pane dividers to adjust the list, graph, and details widths.

![Asset mode showing the Player prefab, its dependencies, and asset details](../images/graph-viewer-assets.png)

The screenshot uses the disposable
[code-to-asset fixture](testing.md#unity-code-to-asset-fixture).

## Graph engines

The viewer uses `AssetGraphEngine` and `CodeGraphEngine` to validate and query
their respective inputs. `src/GraphEngine/Shared` contains their shared node
interfaces and cycle detection. These engines remain independent of the HTTP API.
Asset scans require an `items` array; code graphs require schema version 1 and
`nodes`, `edges`, and `fileEdges` arrays. Empty arrays are valid. Null collections,
blank IDs, duplicate IDs, and missing endpoints are rejected. Nonempty code
relationship labels are preserved, including labels unknown to the viewer.
