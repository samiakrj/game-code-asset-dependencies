# Graph Engine & Graph Viewer
Graphviewer UI to visualize code graph and asset graphs. Takes the respective .json files as input and displays nodes, edges, and dependency information.

# Components
- `AssetGraphEngine`: Builds graph for asset dependencies
- `CodeGraphEngine`: Builds graph for code dependencies
- `Shared`: Shared utilities for both asset and code graph usage
- `GraphViewer`: App with UI to display the generated graphs

# Usage

Run:
```sh
dotnet run --project .\src\GraphViewer\GraphViewer.csproj
```
The graph viewer starts in asset graph mode, select your asset graph json file by clicking on the `Open JSON...` button

To switch modes, click on the other button. *Note that this button does not display the current display mode, instead it displays the mode you will be switching to after clicking on it*

To display the code graph, select your code graph json file while inside the code graph mode