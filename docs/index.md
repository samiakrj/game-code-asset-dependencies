# Game Code Asset Dependencies

Analyze the dependencies developers manage in a Unity project: assets, C# code,
Inspector references, and recognized asset-loading calls. Extraction reads saved
project data and source code without entering Play Mode or modifying game scripts.

## Start here

- [Getting started](getting-started.md): prerequisites, package installation, and running the tools.
- [Architecture](architecture.md): how Unity, Roslyn, the resolver, and graph consumers fit together.
- [Code extraction](guides/code-extraction.md): CLI and .NET usage, JSON formats, and supported source analysis.
- [Asset linking](guides/asset-linking.md): how each code-to-asset relationship is resolved.
- [Analysis API](guides/analysis-api.md): generate and download graphs using a project path.
- [Graph viewer](guides/viewer.md): explore asset and code dependencies on Windows.
- [Python toolkit](guides/python-toolkit.md): independent project reports without Unity.
- [Testing](guides/testing.md): controlled fixtures and real Unity checks.
- [.NET API reference](reference.md): generated types and members from the source projects.

## Scope

The graph records saved references and statically discoverable load targets.
Known targets become resolved edges. Ambiguous or execution-dependent choices
remain potential edges. A key supplied only by a server, gameplay input, or an
unsupported custom loader produces a diagnostic instead of a guessed dependency.

Only persistent project assets are target nodes. Temporary scene objects,
Addressables handles, resource providers, and engine implementation details are
not additional graph nodes. Assets and source packages used by the project remain
available to the analysis.

The current viewer opens the asset and code graphs separately. Displaying their
cross-graph links together is still separate work.
