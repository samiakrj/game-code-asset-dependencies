# Changelog

All notable changes to CADEX are in this file.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).
The project uses [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- The Apache-2.0 license in `LICENSE`, and a `NOTICE` file.
- `THIRD-PARTY-NOTICES.md` with the licenses of the shipped NuGet packages and Cytoscape.js. Run `pwsh tools/update-third-party-notices.ps1` to update it.
- A root `Directory.Build.props` with version 1.0.0-beta and the CADEX product metadata.
- The CADEX logo in `assets/logo.svg`, a monochrome variant in `assets/logo-mono.svg`, and `assets/cadex.ico`. Run `dotnet run tools/make-icon.cs` to create the icon again.
- A `LICENSE.md` file in the Unity exporter package.
- A start page with the recent projects. It shows while no project is open.
- The application saves the theme, the window size, the side panes, and the recent projects in `%AppData%\CADEX\settings.json`.
- **Help** > **About CADEX** shows the version, the license, and links to the repository.
- The window uses the CADEX icon.
- A `Release` workflow. A `v*` tag publishes the installer, the portable archive, the update packages, and the Unity exporter tarball to GitHub Releases.
- **Help** > **Check for updates** downloads a newer release and restarts the application.
- The progress bar shows the running stage, the elapsed time, and the estimated time left of an analysis. The estimate uses the stage times of the last analysis. The first analysis of a project has no estimate.
- `GET /api/unity/analysis/progress` reports the running stage and the estimated time left.
- A step-by-step user guide with annotated screenshots. Run `dotnet run tools/annotate-screenshots.cs -- <folder>` to draw the numbered boxes again.
- Back and forward arrows above the graph go to the nodes that you selected before. Alt+Left, Alt+Right, and the mouse back and forward buttons do the same. The history keeps the last 50 nodes.

### Changed

- The project name is now CADEX (Code-Asset Dependency Explorer). The application, the installer, the logo, and the documentation use the new name.
- CI publishes the documentation site to GitHub Pages after each push to `main`.
- The Unity exporter package shows the name "CADEX Exporter", the author "CADEX contributors", and the license `Apache-2.0`. The package ID and version do not change.
- The README shows the CADEX name, logo, tagline, screenshots, features, and license.
- The panes are rounded cards with a soft shadow. The dividers are thinner and lighter.
- The graph draws its labels at full resolution. Small graphs show at 100 % zoom, and long names wrap between words.
- The toolbar icons use their design size of 16 pixels.
- Dialogs do not show minimize and maximize buttons.
- Errors and warnings show in a floating bar at the top center of the workspace. The bar fades in over the panes and the graph, and the layout does not move.

### Fixed

- Window shortcuts such as Ctrl+F and F5 work when the graph has the keyboard focus. The browser find bar and page reload do not open.
- The **View** menu shows Ctrl+1, Ctrl+2, Ctrl+3, and Ctrl+0. Before, it showed Ctrl+Cancel, Ctrl+Backspace, Ctrl+Tab, and Ctrl.
- The commit box draws its text once.
- The **Diagnostics** tab shows only the diagnostics of the selected node. Without a selection, it shows all of them.
- The graphs stay current after an analysis that installs the exporter or runs Unity. Before, files that Unity changed, such as a deleted `link.xml`, made the next analysis run Unity again.
- A load key that can match more than 100 assets gives one `BroadAssetKey` diagnostic and no edges. Before, a key such as `"Assets/" + name` gave thousands of potential edges.
- The progress bar shows no time left while a stage takes longer than its recorded duration. Before, the estimate stopped at the time of the later stages, for example "about 10 s left".
- The graph view applies a display scale change at once. Before, it applied the change only after the window moved to another monitor.
