<p align="center"><img src="assets/logo.svg" alt="Refscope logo" width="200"></p>

# Refscope

Dependency explorer for game projects.

Find dependencies in a Unity project. The tool reads saved assets and C# source code.
It creates an asset graph, a code graph, and edges that connect code to assets.

## Install

1. Open the [Releases](https://github.com/samiakrj/game-code-asset-dependencies/releases) page.
2. Download `Refscope-win-Setup.exe` and start it.
3. If Windows SmartScreen shows a warning, click **More info**, then click **Run anyway**. The installer has no code signature.

Refscope starts after the installation. To update it, select **Help** > **Check for updates**.

## Analyze a project

Use Windows, the .NET 10 SDK, and the Unity Editor version required by your project.
See [Getting started](docs/getting-started.md) for the full requirements.

1. Save all changes in the Unity project.
2. If the exporter package is absent, close Unity. The API installs the package on the first analysis request.
3. From this repository, start the desktop application. It starts the Analysis API in its own process.

   ```sh
   dotnet run --project src/DependencyExplorer.Desktop
   ```

4. Select the Unity project folder.
5. Click **Analyze**. If the exporter package is absent, click **Install package**.
6. Select a graph mode.
7. Select a node to see its dependencies.

To use the API without the desktop application, run `dotnet run --project src/AnalysisApi`.
The API then provides a request form at `http://127.0.0.1:5288/swagger`.
See the [Analysis API guide](docs/guides/analysis-api.md) for direct HTTP requests.

## How it works

![Unity exports project data. The .NET extractor creates graphs. The API provides the graphs to the viewers.](docs/images/analysis-flow.svg)

Unity exports saved project data. The library in `src/GraphExtraction` creates the code graph and code-to-asset edges.
The graph engines load and query the results.
See [Architecture](docs/architecture.md) for the component and folder descriptions.

## Documentation

Start with the [documentation overview](docs/index.md). It explains the graph terms and links to each guide.

To view the documentation on your computer, run:

```sh
dotnet tool restore
dotnet docfx docfx.json --serve
```

Then open `http://localhost:8080`.
To build the documentation files, run:

```sh
dotnet docfx docfx.json --warningsAsErrors
```

DocFX writes the site to `docs/_site/`.
CI creates a `documentation` artifact for download.

For contribution instructions, read [CONTRIBUTING.md](CONTRIBUTING.md).

## License

Refscope uses the [Apache License 2.0](LICENSE). See [NOTICE](NOTICE).
For the licenses of the third-party software, see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
