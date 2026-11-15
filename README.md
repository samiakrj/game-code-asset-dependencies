# Game Code Asset Dependencies

Generate Unity asset dependencies, C# type/file dependencies, and the links
between them. Analysis reads saved project data and source code without entering
Play Mode. Known references resolve to assets; uncertain targets remain potential
or produce diagnostics.

## Architecture

Unity's `Editor/AssetGraph`, `CodeGraph`, and `CodeAssetEdges` folders export saved
asset dependencies, compilation inputs, and reference data. The .NET library in
`src/GraphExtraction` builds code graphs and links code to assets; `GraphEngine`
loads and queries the results. The API, CLI, and viewers use these existing
components. See [Architecture](docs/architecture.md) for the folder map and flow.

## Documentation

The [documentation](docs/index.md) explains setup, architecture, reference
resolution, JSON outputs, the HTTP API, viewer, Python toolkit, and testing.
DocFX generates a searchable HTML site and .NET API reference from these sources.

From the repository root:

```sh
dotnet tool restore
dotnet docfx docfx.json --serve
```

Open `http://localhost:8080`. To build without serving:

```sh
dotnet docfx docfx.json --warningsAsErrors
```

Generated HTML is in `docs/_site/`; it is not committed. CI also builds the site
and uploads it as the `documentation` artifact. This does not publish a public site.

## Analyze a project

The new [Unity Dependency Explorer](docs/guides/dependency-explorer.md) provides
an Avalonia desktop shell with focused Asset and Code graph exploration through
NativeWebView. It reuses the existing API and graph engines; it never displays
the full project graph by default.

Install the matching Unity Editor and add the local package from
`unity/com.gamedev.asset-dependency-visualizer` to the project. Then start the API:

```sh
dotnet run --project src/AnalysisApi
```

Open `http://127.0.0.1:5288/swagger`, or send
`POST /api/unity/analysis` with `{ "projectPath": "C:/Games/MyGame" }`.
The API generates the asset graph, code graph, and cross-graph edges together.
See [getting started](docs/getting-started.md) for the CLI and viewer workflows.

For contributions, see [CONTRIBUTING.md](CONTRIBUTING.md).
