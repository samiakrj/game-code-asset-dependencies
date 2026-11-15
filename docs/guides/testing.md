# Extractor integration testing

Use the [root build/test commands](../getting-started.md#build-and-test) for normal
CI. Unity-dependent tests are opt-in and reported as skipped when their project
variables are absent.

## Controlled code-graph fixture

Without external-project variables, the suite copies
`ControlledUnityProject` to a
temporary directory and creates a portable compilation manifest. Unity is not required.

The [hand-written expected graph](../../tests/CodeGraphFixtures/ControlledUnityProject/expected-code-graph.json)
checks nodes, type edges, and file edges. Duplicate records always fail. `strict`
defaults to `true`; use `false` for a manually verified subset of a larger project.
When two assemblies declare the same qualified type name, include each expected
node's stable `id` (for example `UnityAssembly:Game.Runtime::T:Game.Player`).
Use that ID in edge `source`/`target` fields for those nodes. Other expectations
can continue to use qualified names.

## Validate a real Unity project

Keep game checkouts outside this repository. Ensure the project compiles and
[refresh its compilation manifest](code-extraction.md#export-a-code-graph).
Create a hand-written expected graph, then run from the repository root:

```powershell
.\tests\CodeGraphExtractor.Tests\Integration\run-code-graph-validation.ps1 `
  -ProjectPath "C:\path\to\UnityProject" `
  -ExpectedPath "C:\path\to\Game.expected.json"
```

The script sets `CODE_GRAPH_PROJECT_PATH` and `CODE_GRAPH_EXPECTED_PATH`, runs
`CodeGraphIntegration_MatchesExpectedGraph`, and restores both variables. Supply
both together when invoking the test directly. Failures name missing, unexpected,
duplicate, or invalid records; actual JSON is saved under `TestResults/CodeGraph/`.

## Unity code-to-asset fixture

Use a fresh disposable project meeting the [prerequisites](../getting-started.md#prerequisites),
with the local exporter package installed. The fixtures save assets/scenes and
change Build Settings/importer assignments; creation refuses existing fixture data.

Copy `CodeAssetLinks` to `Assets/CodeAssetLinks`.
With the project closed, run:

```sh
/path/to/Unity -batchmode -nographics -quit -projectPath /path/to/scratch-project \
  -executeMethod CodeAssetLinkFixtureSetup.CreateAndVerify -logFile /path/to/fixture.log
```

The setup checks serialized-field shapes, nested prefabs, Resources load semantics,
and preservation of asset bytes, scene setup, and the original scan. Dirty scenes
must remain unsaved. It exports `Library/CodeGraphExtractor/fixture-assets.json`,
the manifest, and reference cache. The log must contain `CODE_ASSET_EDGE_FIXTURE_PASSED`.

Compare with the [expected edges](../../tests/CodeGraphFixtures/CodeAssetLinks.expected-edges.json):

```powershell
$previousFixturePath = $env:CODE_ASSET_FIXTURE_PROJECT_PATH
try {
  $env:CODE_ASSET_FIXTURE_PROJECT_PATH = "C:\path\to\scratch-project"
  dotnet test --project tests/CodeGraphExtractor.Tests -- --filter "FullyQualifiedName~CodeAssetLinkFixture_MatchesExpectedEdges"
} finally {
  $env:CODE_ASSET_FIXTURE_PROJECT_PATH = $previousFixturePath
}
```

The comparison normalizes GUIDs to paths and covers fixture-owned configured/load
evidence. Package versions do not change this golden file.
It also checks identical code-only/edge-enabled graphs
and compatibility with both graph engines. Review normalized output under
`TestResults/CodeAssetEdges/` before updating an expectation.

## Static Addressables fixture

Use a separate disposable project with Addressables and the exporter package
installed. Copy `ExtendedCodeAssetLinks`
to `Assets/ExtendedCodeAssetLinks`. These fixtures have been checked with Unity
2022.3 and Addressables 1.21.21/2.0.8.

Prepare all static data in order, using the same batch command above with these
`-executeMethod` values:

1. `ExtendedAssetLinkFixtureSetup.CreateAndVerify` creates saved fields and Addressables entries.
2. `ProjectCoverageFixtureSetup.ConfigureAndVerify` adds scene indices, bundle assignments,
   package asset references, and a built-in sprite.



Require `EXTENDED_CODE_ASSET_FIXTURE_PASSED` and `PROJECT_COVERAGE_FIXTURE_PASSED`
in the corresponding logs. Set
`CODE_ASSET_EXTENDED_FIXTURE_PROJECT_PATH` and run:

```sh
dotnet test --project tests/CodeGraphExtractor.Tests -- --filter "FullyQualifiedName~ExtendedUnityFixture_"
```

The static checks cover labels/key sets, managed aliases/cycles, generics, lazy
references, package code/assets, attached scripts, scenes, bundles, and built-ins.
All extended fixture tests run without Play Mode.

To refresh an older fixture, update the C# sources while preserving its `.meta`
files and GUIDs, then run
`ExtendedAssetLinkFixtureSetup.RefreshConfiguredReferences`, then
`ProjectCoverageFixtureSetup.ConfigureAndVerify`. Recreate the disposable fixture if script GUIDs
changed. Restore or remove the environment variable when done.

### API and open-Editor checks

The prepared extended fixture also checks background launch, reuse of an open
Editor, static analysis, preservation of scene/start-scene settings, and protection
of unsaved objects:

```powershell
$env:UNITY_API_FIXTURE_PROJECT_PATH = "C:\path\to\scratch-project"
dotnet test --project tests/AnalysisApi.Tests -- --filter "FullyQualifiedName~UnityApiFixture_"
Remove-Item Env:UNITY_API_FIXTURE_PROJECT_PATH
```

The matching Editor is found through Unity Hub; `UNITY_API_FIXTURE_EDITOR_PATH`
can override it. Tests launch disposable Editors and modify fixture scenes. Run
separately from extractor tests reading the same project. Normal CI uses fakes
for HTTP contracts, cancellation, and publication; no Unity installation is needed.
API exports replace the shared reference cache in `Library/CodeGraphExtractor`.
Before rerunning the extended extractor fixture after API tests, run
`ExtendedAssetLinkFixtureSetup.ExportAndVerify` to pair that cache with
`extended-fixture-assets.json` again.

`UnityApiFixture_InstallsExporterAndAnalyzesAnUnconfiguredProject` creates its own
disposable project without the exporter and verifies automatic installation and
all three graph outputs. It also checks that source files and the project package
manifest stay unchanged.

The open-Editor fixture also invokes the real bridge to reject pre-expired and
wrong-session requests and to finish an accepted request after its queue deadline.
This checks persisted acceptance state, but does not simulate an actual domain
reload; qualify a refresh that recompiles scripts before release.

## Release qualification

Ordinary CI does not compile or run the Unity package. Before claiming support
for an Editor/Addressables combination, keep a validation receipt with:

- The tested Git revision, Windows version, .NET SDK, exact Unity Editor version,
  and resolved Addressables package version.
- Successful root restore/build/tests, Python tests, and DocFX warnings-as-errors;
  attach logs/TRX and record skips separately from passes.
- The three fixture success markers above and non-skipped extractor/API fixture
  results, run separately against disposable projects.
- Saved Assets/Packages/ProjectSettings hashes and scene/dirty-state comparisons
  taken after fixture setup, including rejected, cancelled, and failed exports.
- Manual scan-window count-only/recount/interrupted-save checks and an accepted
  bridge command surviving compilation/domain reload after its queue deadline.
- All three viewer modes: valid load, invalid load preserving the graph and selection,
  a subsequent valid replacement, and direct/transitive queries.

If Unity cannot start or a required check is skipped, record the reason and leave
that combination unqualified. A standalone compile against installed Unity DLLs
is a useful syntax/API check, but does not establish Editor behavior or preservation.
