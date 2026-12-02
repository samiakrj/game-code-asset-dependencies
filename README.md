<p align="center">
  <img src="assets/logo.svg" alt="CADEX logo" width="120">
</p>

<h1 align="center">CADEX</h1>

<p align="center">
  <strong>Code-Asset Dependency Explorer for game projects.</strong><br>
  See what every asset and C# type in your Unity project uses, and what uses it.
</p>

<p align="center">
  <a href="https://github.com/samiakrj/game-code-asset-dependencies/actions/workflows/ci.yml"><img src="https://github.com/samiakrj/game-code-asset-dependencies/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-Apache--2.0-blue" alt="License: Apache-2.0"></a>
  <img src="https://img.shields.io/badge/.NET-10-512BD4" alt=".NET 10">
  <img src="https://img.shields.io/badge/platform-Windows-0078D4" alt="Platform: Windows">
  <img src="https://img.shields.io/badge/Unity-2022.3%2B-black" alt="Unity 2022.3 or later">
</p>

<p align="center">
  <a href="#install">Install</a> ·
  <a href="#quick-start">Quick start</a> ·
  <a href="docs/guides/dependency-explorer.md">User guide</a> ·
  <a href="https://samiakrj.github.io/game-code-asset-dependencies/">Documentation</a> ·
  <a href="CONTRIBUTING.md">Contributing</a>
</p>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/hero-dark.png">
  <img src="docs/images/hero-light.png" alt="CADEX shows the dependencies of Player.prefab in a sample Unity project.">
</picture>

## Video demo

[![Watch the CADEX video demo on YouTube](https://img.youtube.com/vi/LIFQLLG6twc/maxresdefault.jpg)](https://youtu.be/LIFQLLG6twc)

## Why CADEX

A Unity project connects assets and code in many ways. A prefab uses a script. A script holds a reference to a prefab. A material uses a texture.
Before you delete, rename, or change a file, you must know what it touches. Unity does not show you this.

CADEX reads the saved assets and the C# source code. It builds three graphs and lets you explore them.

## Features

- **Three graphs.** Explore the asset graph, the C# code graph, and the links between code and assets.
- **Dependencies and dependents.** Select a node to see what it uses and what uses it.
- **Impact analysis.** See every asset and type that a change can affect, before you make the change.
- **Code-to-asset links.** Find the serialized fields, `Resources.Load` calls, and Addressables keys that connect code to assets. Each link shows its file and line.
- **Git changes.** Show only the nodes of uncommitted files, of one commit, or of all changes since a commit.
- **Fast updates.** CADEX runs Unity only when assets, settings, or the C# file list change. Other C# changes take a few seconds.
- **Diagnostics.** CADEX tells you which references it cannot resolve, and why.
- **Light and dark themes**, keyboard shortcuts, and automatic updates.

## Install

1. Download `CADEX-win-Setup.exe` from the [latest release](https://github.com/samiakrj/game-code-asset-dependencies/releases/latest).
2. Start the installer.
3. If Windows SmartScreen shows a warning, click **More info**, then click **Run anyway**. The installer has no code signature.

CADEX needs Windows 10 or 11 and the Unity Editor version that your project uses.
To update, select **Help** > **Check for updates**.

## Quick start

1. Save your work in Unity. For the first analysis, close the project in Unity.
2. Start CADEX and click **Open project…**. Select the Unity project folder.
3. Click **Analyze**. When CADEX asks to install its exporter package, click **Install package**.
4. Select a node in the **Explorer**. The graph shows its dependencies.

The [User guide](docs/guides/dependency-explorer.md) shows each step with screenshots.

## Screenshots

| Code ↔ Assets graph | Git changes |
| --- | --- |
| ![The links between the Weapon class and its prefabs.](docs/images/code-assets.png) | ![The nodes of the uncommitted files.](docs/images/git-changes.png) |
| **Impact analysis** | **Reference sites** |
| ![The assets that a change to Health.cs can affect.](docs/images/impact.png) | ![The file, line, and property of each reference.](docs/images/code-edge.png) |

## How it works

![Unity exports project data. The .NET extractor creates graphs. The API provides the graphs to the viewers.](docs/images/analysis-flow.svg)

1. A Unity Editor package exports the asset dependencies and the C# compilation settings.
2. Roslyn reads the C# source code and creates the code graph and the code-to-asset edges.
3. The graph engines load the graphs and answer the dependency queries.
4. The desktop application shows the results. It hosts the Analysis API in its own process.

See [Architecture](docs/architecture.md) for the components.

## Build from source

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download). Then run:

```sh
git clone https://github.com/samiakrj/game-code-asset-dependencies.git
cd game-code-asset-dependencies
dotnet build GraphEngine.slnx
dotnet test --solution GraphEngine.slnx --no-build
dotnet run --project src/DependencyExplorer.Desktop
```

To use the HTTP API without the desktop application, run `dotnet run --project src/AnalysisApi` and open `http://127.0.0.1:5288/swagger`.
To create graphs from a terminal, use the [CLI](docs/guides/code-extraction.md).

## Documentation

Read the documentation site at <https://samiakrj.github.io/game-code-asset-dependencies/>.

| Guide | Content |
| --- | --- |
| [Getting started](docs/getting-started.md) | Install, build, and the first analysis. |
| [User guide](docs/guides/dependency-explorer.md) | The desktop application, step by step. |
| [Analysis API](docs/guides/analysis-api.md) | HTTP routes, errors, and cancellation. |
| [Code extraction](docs/guides/code-extraction.md) | The CLI and the .NET library. |
| [Asset linking](docs/guides/asset-linking.md) | How CADEX finds code-to-asset links. |
| [Architecture](docs/architecture.md) | The components and the data flow. |
| [Testing](docs/guides/testing.md) and [Releasing](docs/guides/releasing.md) | For contributors. |

To build the documentation site, run `dotnet tool restore`, then `dotnet docfx docfx.json --serve`, and open `http://localhost:8080`.

## Project structure

| Folder | Content |
| --- | --- |
| `src/DependencyExplorer.Desktop` | The CADEX desktop application (Avalonia). |
| `src/DependencyExplorer.Core` | View models and graph adapters. |
| `src/AnalysisApi` | The HTTP API that runs Unity and the extractor. |
| `src/GraphExtraction` | Roslyn code graph and code-to-asset edges. |
| `src/GraphEngine` | Graph loaders and dependency queries. |
| `src/CodeGraph.Cli` | The command-line extractor. |
| `unity/` | The Unity exporter package. |
| `tests/` | Unit tests, integration tests, and Unity fixtures. |
| `docs/` | The documentation site. |

## Contributing

Read [CONTRIBUTING.md](CONTRIBUTING.md) for the branch, test, and pull request rules.
To report a problem, open an [issue](https://github.com/samiakrj/game-code-asset-dependencies/issues).

## License

CADEX uses the [Apache License 2.0](LICENSE). See [NOTICE](NOTICE).
For the licenses of the third-party software, see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

CADEX uses [Avalonia](https://avaloniaui.net/), [FluentAvalonia](https://github.com/amwx/FluentAvalonia), [Cytoscape.js](https://js.cytoscape.org/), [Roslyn](https://github.com/dotnet/roslyn), and [Velopack](https://velopack.io/).
