# Extractor integration testing

Use the [root build/test commands](../../../README.md#build-and-test) for normal
CI. Unity-dependent tests are opt-in and reported as skipped when their project
variables are absent.

## Controlled code-graph fixture

Without external-project variables, the suite copies
[ControlledUnityProject](../../CodeGraphFixtures/ControlledUnityProject/) to a
temporary directory and creates a portable compilation manifest. Unity is not required.

The [hand-written expected graph](../../CodeGraphFixtures/ControlledUnityProject/expected-code-graph.json)
checks nodes, type edges, and file edges. Duplicate records always fail. `strict`
defaults to `true`; use `false` for a manually verified subset of a larger project.

## Validate a real Unity project

Keep game checkouts outside this repository. Ensure the project compiles and
[refresh its compilation manifest](../../../src/CodeGraphExtractor/README.md#export-a-code-graph).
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

Use a fresh disposable project meeting the [prerequisites](../../../README.md#prerequisites),
with the local exporter package installed. The fixtures save assets/scenes and
change Build Settings/importer assignments; creation refuses existing fixture data.

Copy [CodeAssetLinks](../../CodeGraphFixtures/CodeAssetLinks/) to `Assets/CodeAssetLinks`.
With the project closed, run:

```sh
/path/to/Unity -batchmode -nographics -quit -projectPath /path/to/scratch-project \
  -executeMethod CodeAssetLinkFixtureSetup.CreateAndVerify -logFile /path/to/fixture.log
```

The setup checks serialized-field shapes, nested prefabs, Resources load semantics,
and preservation of asset bytes, scene setup, and the original scan. Dirty scenes
must remain unsaved. It exports `Library/CodeGraphExtractor/fixture-assets.json`,
the manifest, and reference cache. The log must contain `CODE_ASSET_EDGE_FIXTURE_PASSED`.

Compare with the [expected edges](../../CodeGraphFixtures/CodeAssetLinks.expected-edges.json):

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
evidence. Package versions and separately tested `ScriptFile` associations do not
change this golden file. It also checks identical code-only/edge-enabled graphs
and compatibility with both graph engines. Review normalized output under
`TestResults/CodeAssetEdges/` before updating an expectation.

## Addressables and runtime fixture

Use a separate disposable project with Addressables and the exporter package
installed. Copy [ExtendedCodeAssetLinks](../../CodeGraphFixtures/ExtendedCodeAssetLinks/)
to `Assets/ExtendedCodeAssetLinks`. These fixtures have been checked with Unity
2022.3 and Addressables 1.21.21/2.0.8.

Prepare all static data in order, using the same batch command above with these
`-executeMethod` values:

1. `ExtendedAssetLinkFixtureSetup.CreateAndVerify` creates saved fields and Addressables entries.
2. `ProjectCoverageFixtureSetup.ConfigureAndVerify` adds scene indices, bundle assignments,
   package asset references, and a built-in sprite.

Then run the optional runtime check. It exits Unity itself, so omit `-quit`:

```sh
/path/to/Unity -batchmode -nographics -projectPath /path/to/scratch-project \
  -executeMethod RuntimeCaptureFixtureSetup.RunPlaySession -logFile /path/to/runtime.log
```

Require `EXTENDED_CODE_ASSET_FIXTURE_PASSED`, `PROJECT_COVERAGE_FIXTURE_PASSED`,
and `RUNTIME_CODE_ASSET_FIXTURE_PASSED` in the corresponding logs. Set
`CODE_ASSET_EXTENDED_FIXTURE_PROJECT_PATH` and run:

```sh
dotnet test --project tests/CodeGraphExtractor.Tests -- --filter "FullyQualifiedName~ExtendedUnityFixture_"
```

The static checks cover labels/key sets, managed aliases/cycles, generics, lazy
references, package code/assets, script associations, scenes, bundles, and built-ins.
Only `ResolvesConfiguredAndObservedReferences` requires runtime observations.
For static-only validation, filter to `ResolvesAddressableLabelsAndKeySetsStatically`
or `IncludesPackagesScriptsScenesAndBundleCandidatesWithoutPlayMode`.

To refresh an older fixture, update the C# sources while preserving its `.meta`
files and GUIDs, then run
`ExtendedAssetLinkFixtureSetup.RefreshConfiguredReferences`, then
`ProjectCoverageFixtureSetup.ConfigureAndVerify`. Recapture runtime observations
after any source/asset changes. Recreate the disposable fixture if script GUIDs
changed. Restore or remove the environment variable when done.

### API and open-Editor checks

The prepared extended fixture also checks background launch, reuse of an open
Editor, one-request runtime analysis, scene/start-scene restoration, and protection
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
