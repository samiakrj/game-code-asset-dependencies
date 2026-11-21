# Unity Dependency Explorer

The new platform is an Avalonia desktop application with an embedded
NativeWebView/Cytoscape renderer. It is intended to replace the old WinForms
GraphViewer after validation. GraphViewer remains a reference tool; the new
application has no dependency on it.

## Architecture

```text
Local Unity project
    ↓ POST /api/unity/analysis
Existing Analysis API → Unity exporter + C# extraction
    ↓ generated JSON documents (GET endpoints)
AssetGraphEngine / CodeGraphEngine
    ↓ both built graphs + code-asset-edges.json
CodeAssetGraphEngine
    ↓ graph adapters through IGraphQueryService
Focused GraphViewModel
    ↓ Avalonia shell + NativeWebView bridge
Local Cytoscape.js renderer
    ↓ nodeSelected(id)
Application selects and queries the new root
```

The explorer downloads all three outputs after one analysis. It builds the Asset
and Code graphs first, then passes both to `CodeAssetGraphEngine` to validate and
load the relationships in `code-asset-edges.json`.

| Component | Responsibility |
| --- | --- |
| `AnalysisApi` | Validate extraction prerequisites, find/reuse/launch Unity, run extraction, publish outputs, return graph JSON and problem details |
| `DependencyExplorer.Core/AnalysisApiClient` | Send the analysis request and download the three output documents |
| `AssetGraphEngine` / `CodeGraphEngine` | Build/validate logical graphs and implement dependencies, dependents, transitive dependencies and impact queries |
| `CodeAssetGraphEngine` / `CodeAssetGraphAdapter` | Validate cross-graph relationships, reuse Asset and Code nodes, and query cross-graph paths using shared traversal |
| `EngineGraphAdapter<TNode>` | Call the existing `IGraph<TNode>` methods and project their results into metadata and a bounded rendering view |
| `DependencyExplorer.Desktop/MainWindow` | Native folder selection, validation, analysis/loading/error state, mode switching, search, selection and query lists |
| `Renderer/GraphRenderer` | NativeWebView lifecycle, JSON serialization, `renderGraph(data)` and `nodeSelected(id)` bridge |
| `Renderer/Web` | Draw supplied elements, directed layout, pan, zoom, fit and clicks; no extraction or graph-query algorithms |

The core project links the existing API contract source files into its build,
without referencing the API host or duplicating request definitions. Backend
implementation and graph algorithms are unchanged.

## Build and run

Use .NET 10. The Windows prototype requires the Microsoft Edge WebView2 runtime.
Avalonia's [NativeWebView platform requirements](https://docs.avaloniaui.net/docs/app-development/embedding-web-content)
describe other platforms, which have not been validated for this prototype.
Pinned packages are Avalonia 12.1.6 and Avalonia.Controls.WebView 12.1.1.
Cytoscape.js 3.33.1 and its MIT license are bundled under `Renderer/Web/vendor`;
there are no CDN dependencies at runtime.

From the repository root:

```powershell
dotnet build GraphEngine.slnx
dotnet run --project src/AnalysisApi
```

In a second terminal:

```powershell
dotnet run --project src/DependencyExplorer.Desktop
```

The client connects to `http://127.0.0.1:5288`. Start the API separately; the UI
does not launch Unity directly or start a replacement extraction pipeline.

## Demo with a Unity project

1. Install the project's matching Unity Editor and the repository's local
   exporter package, following the [API guide](analysis-api.md).
2. Save Unity scenes/assets. Keep the Editor idle if it is open.
3. Click **Browse…** and select the project root. `Assets`, `Packages`, and
   `ProjectSettings` must all exist. A local path can also be pasted.
4. Click **Analyze**. Duplicate actions and project changes are disabled while
   extraction runs. **Cancel** cancels the HTTP operation; backend cancellation
   semantics are documented in the API guide. The client timeout is 30 minutes.
5. Wait for **Analysis completed**, then choose **Asset Graph**, **Code Graph**,
   or **Code-Asset Graph**.
   The canvas is empty until a node is selected.
6. Search by name, path, type, qualified name or ID and select a result. The
   list shows the first 500 matches; refine the search for others.
7. Click a graph node or a query-list item to recenter and update metadata and
   all four query results. Scroll to zoom, drag to pan, and use **Fit graph**.
8. Enable **Include transitive** or **Include impact** to request those nodes
   from the engine. Mode changes clear selection and the canvas.

All three graph modes update together after successful validation. A failed
analysis keeps the previous results for the same project. Changing the project
path clears its graphs. The status area shows API problems and validation errors.
Graph construction and queries run off the UI thread.

## Focus and readability

No API result is sent directly to JavaScript. Building an engine does not render
anything. The adapter includes the root and interleaves direct dependencies and
dependents, then optional transitive/impact nodes. It sends at most **60 nodes**
and **180 directed edges**. Root edges take priority. The status line reports
omitted related nodes and omitted edges between visible nodes. Full query lists
remain available, including nodes omitted from the canvas.

Colors identify selected (blue), dependency (green), dependent (orange), and
secondary (grey) nodes. Arrows point from source to dependency. If a node has
multiple roles, the first assigned category wins; the root always stays selected.
Parallel relationships in Code mode are collapsed into a single visual
dependency edge. Code-Asset mode labels edges by relationship type. Cytoscape's directed
breadth-first layout arranges the supplied subset; cycles may be less tidy than
a dedicated layered-layout extension. It does not calculate application queries.

## Code-Asset Graph

| Relationship | Direction |
| --- | --- |
| `UsesScript` | Asset → code |
| `ReferencesAsset` | Code → asset |
| `LoadsAsset` | Code → asset |

Search results and selected-node metadata identify each node as Asset or Code.
As in GraphViewer, dependencies and transitive dependencies follow outgoing
cross-graph edges, and dependents and impact follow incoming cross-graph edges.
Asset-only and code-only edges are available in their respective modes.

The application adapter retains diagnostics and complete relationship records,
including source paths, line and column numbers, and potential and editor-only
flags when supplied. Potential links participate in traversal. Diagnostics and
source sites are available through the adapter for a future desktop details view.

## Tests

```powershell
dotnet test --solution GraphEngine.slnx --no-build
python -m unittest discover -s tools/unity-analysis-toolkit/tests
```

`DependencyExplorer.Tests` covers direction, metadata, optional closure,
10,000-neighbor truncation, dense edge limits, invalid builds, HTTP contracts,
problem details and Unity-folder validation.

An opt-in real desktop smoke harness opens the actual window, invokes Analyze,
checks an initially empty NativeWebView canvas, selects nodes in each mode,
emits Cytoscape node taps through the real JavaScript bridge, and verifies
selection/details and fit. Start AnalysisApi first and pass a **disposable**
Unity project containing at least one dependency in each mode:

```powershell
$fixture = & ./tests/DependencyExplorer.Desktop.Smoke/Prepare-Fixture.ps1
dotnet run --project tests/DependencyExplorer.Desktop.Smoke -- $fixture
```

The preparation script creates a short-path temporary copy of the controlled
fixture, adapts its namespaces for Unity 2022.3, installs the local exporter and
adds a prefab/script relationship. It prints the new project path. You can also
pass your own disposable fixture path directly to the harness.

This harness runs extraction and can import/update that project's Library. On
Windows it also opens and cancels the native folder picker. It does not automate
choosing a folder in that dialog or physical mouse gestures, or judge visual
quality. The manual demo steps above remain the acceptance checklist.
Use a short local project path with Unity 2022.3: deeply nested Windows paths
can exceed its file-writing limit. The repository's controlled code fixture
uses file-scoped namespaces for Roslyn testing; a disposable Unity 2022.3 copy
needs those converted to block namespaces and the exporter package installed.

### Prototype validation (November 10, 2026)

- Windows 11, .NET SDK 10.0.401, Unity 2022.3.62f2, disposable prepared fixture.
- Full solution and desktop smoke harness build: zero warnings/errors.
- .NET suite: 202 passed, 8 opt-in integration cases skipped; all 8 new
  application tests passed. Existing API tests require Windows Event Log access
  and passed outside the restricted execution sandbox.
- Python toolkit: 15 passed. DocFX warnings-as-errors build passed.
- Real application → Analysis API → Unity extraction: 44 assets, 54 code nodes.
- Native Browse open/cancel, initially empty canvas, search, focused rendering,
  JavaScript node-click round trip, metadata and fit passed in both modes.
  The selected examples rendered 2 asset nodes and 4 code nodes.
- WebView2 printed `Failed to unregister class Chrome_WidgetWin_0` during smoke
  shutdown. The harness completed successfully with exit code 0; rendering and
  interaction assertions passed. Physical pan/zoom and choosing a folder in the
  native picker still need a manual acceptance pass.
