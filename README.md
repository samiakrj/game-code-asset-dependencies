# Game Code Asset Dependencies

This project scans Unity asset references and exports them as JSON. A .NET graph
engine loads the scan and supports dependency, dependent, impact-set, and cycle
queries; a Windows viewer displays the graph. A separate Python toolkit creates
asset, GUID, and pattern-based C# reference reports. The Python reports are not
merged into the .NET graph. The Roslyn code graph extractor is documented in
[CodeGraphExtractor](src/CodeGraphExtractor/README.md).

## Architecture

```text
Unity project ── Unity scanner ──> scan_output.json ──> GraphEngine ──> GraphViewer (Windows)
      ├──────── Python analysis toolkit ──────────────> Markdown and JSON reports
      └──────── Editor manifest ──> Roslyn extractor ──> code-graph.json
```

- `GraphEngine` loads Unity scan JSON and provides direct and transitive
  dependency queries, dependent queries, impact sets, and cycle detection.
- The Unity Editor package records direct asset-to-asset references by GUID.
- The Python toolkit analyzes project files independently of the Unity Editor.
- The code graph JSON is an extractor output for a future merge; GraphEngine and
  GraphViewer do not load it yet.

## Prerequisites

- .NET 10 SDK
- Python 3.10 or later (standard library only)
- Unity 2022.3 or later to use the Editor package
- Windows to run the WinForms viewer

## Setup and build

```sh
dotnet restore GraphEngine.slnx
dotnet build GraphEngine.slnx
```

## Tests

```sh
dotnet test --solution GraphEngine.slnx
python -m unittest discover -s tools/unity-analysis-toolkit/tests
```

## Scan a Unity project

Add `unity/com.gamedev.asset-dependency-visualizer` to the project's `Packages`
folder, or add it through Unity Package Manager as a local package. In Unity,
open **Window > Scan Asset Dependencies**, click **Get Total Assets**, then
**Start Scan**. Choose an output folder and click **Save Scan**.

## View a scan

On Windows, run:

```sh
dotnet run --project src/GraphViewer
```

Use **Open** to select the JSON scan file.

## Run the Python reports

```sh
python tools/unity-analysis-toolkit/run_analysis.py /path/to/unity-project --output ./reports
```

See the [toolkit README](tools/unity-analysis-toolkit/README.md) for report
details and options.

## Repository layout

```text
src/       .NET graph engine and Windows viewer
tests/     GraphEngine tests
tools/     Python analysis toolkit and tests
unity/     Unity Editor package
```

See [CONTRIBUTING.md](CONTRIBUTING.md) for the branch and Pull Request workflow.
