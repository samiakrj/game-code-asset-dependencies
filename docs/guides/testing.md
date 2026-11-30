# Extractor integration testing

Run the [normal build and test commands](../getting-started.md#build-from-source) before the optional Unity checks.
Normal CI uses portable compilation inputs.
Unity tests report a skip when their fixture environment variables are absent.

A **fixture** is a controlled project or data set used to check known results.
Use disposable Unity projects for these tests.
Fixture preparation saves assets and scenes and changes Build Settings or importer assignments.

## Controlled code-graph fixture

The normal suite copies `ControlledUnityProject` to a temporary folder.
It creates a portable compilation manifest for the test.

The [expected graph](../../tests/CodeGraphFixtures/ControlledUnityProject/expected-code-graph.json) lists the expected nodes, type edges, and file edges.
Duplicate records always fail.
The default `strict: true` setting rejects additional records.
Use `strict: false` only for a manually checked subset of a larger graph.

When two assemblies declare the same qualified type name, give each expected node its stable `id`.
For example, use `UnityAssembly:Game.Runtime::T:Game.Player`.
Use the same ID in the corresponding edge `source` and `target` fields.
Other expectations can continue to use qualified type names.

## Validate a real Unity project

1. Keep the game checkout outside this repository.
2. Check that the project compiles.
3. [Refresh the compilation manifest](code-extraction.md#export-a-code-graph).
4. Create an expected graph file by hand.
5. Run this command from the repository root:

   ```powershell
   .\tests\CodeGraphExtractor.Tests\Integration\run-code-graph-validation.ps1 `
     -ProjectPath "C:\path\to\UnityProject" `
     -ExpectedPath "C:\path\to\Game.expected.json"
   ```

The script sets `CODE_GRAPH_PROJECT_PATH` and `CODE_GRAPH_EXPECTED_PATH`.
It runs `CodeGraphIntegration_MatchesExpectedGraph`, then restores both variables.
When you run the test directly, supply both variables together.

Failures identify missing, unexpected, duplicate, or invalid records.
The test writes actual JSON under `TestResults/CodeGraph/`.

## Unity code-to-asset fixture

1. Create a new disposable project that meets the [requirements](../getting-started.md#install-refscope).
2. Install the local exporter package.
3. Copy `tests/CodeGraphFixtures/CodeAssetLinks` to `Assets/CodeAssetLinks` in that project.
4. Close the Unity project.
5. Run:

   ```sh
   /path/to/Unity -batchmode -nographics -quit -projectPath /path/to/scratch-project \
     -executeMethod CodeAssetLinkFixtureSetup.CreateAndVerify -logFile /path/to/fixture.log
   ```

6. Check the log for `CODE_ASSET_EDGE_FIXTURE_PASSED`.

Fixture creation rejects a project that already contains its fixture data.
The setup checks serialized fields, nested prefabs, and Resources load behavior.
It checks that exports preserve asset bytes, scene state, and the original asset scan.
Dirty scenes must stay unsaved.

The setup exports these inputs under `Library/CodeGraphExtractor/`:

| File | Purpose |
| --- | --- |
| `fixture-assets.json` | Asset scan for the comparison. |
| Compilation manifest | C# source files, references, and compiler settings. |
| Reference cache | Saved Unity references paired with the scan. |

To compare the result with the [expected edges](../../tests/CodeGraphFixtures/CodeAssetLinks.expected-edges.json), run:

```powershell
$previousFixturePath = $env:CODE_ASSET_FIXTURE_PROJECT_PATH
try {
  $env:CODE_ASSET_FIXTURE_PROJECT_PATH = "C:\path\to\scratch-project"
  dotnet test --project tests/CodeGraphExtractor.Tests -- --filter "FullyQualifiedName~CodeAssetLinkFixture_MatchesExpectedEdges"
} finally {
  $env:CODE_ASSET_FIXTURE_PROJECT_PATH = $previousFixturePath
}
```

The comparison maps GUIDs to paths for portable expected results.
It checks fixture-owned saved references and load calls.

The test also compares code-only and code-with-edges results.
It checks both graph loaders.
Before you change an expectation, inspect the output under `TestResults/CodeAssetEdges/`.

## Static Addressables fixture

1. Create a separate disposable project.
2. Install Addressables and the local exporter package.
3. Copy `tests/CodeGraphFixtures/ExtendedCodeAssetLinks` to `Assets/ExtendedCodeAssetLinks`.
4. Close the Unity project.
5. Run the batch command above with `ExtendedAssetLinkFixtureSetup.CreateAndVerify` as the `-executeMethod` value.
6. Run it again with `ProjectCoverageFixtureSetup.ConfigureAndVerify`.

The first method creates saved fields and Addressables entries.
The second adds build scenes, bundle assignments, package references, and a built-in sprite.
The fixtures have been checked with Unity 2022.3 and Addressables 1.21.21 / 2.0.8.

Check the logs for both markers:

- `EXTENDED_CODE_ASSET_FIXTURE_PASSED`
- `PROJECT_COVERAGE_FIXTURE_PASSED`

Set `CODE_ASSET_EXTENDED_FIXTURE_PROJECT_PATH` to the prepared project.
Then run:

```sh
dotnet test --project tests/CodeGraphExtractor.Tests -- --filter "FullyQualifiedName~ExtendedUnityFixture_"
```

The checks cover labels, key sets, aliases, managed-reference cycles, generics, lazy references, packages, scripts, scenes, bundles, and built-in resources.
After the tests, restore or remove the fixture environment variable.

To refresh an older fixture:

1. Update the fixture C# sources and retain their `.meta` files.
2. Run `ExtendedAssetLinkFixtureSetup.RefreshConfiguredReferences`.
3. Run `ProjectCoverageFixtureSetup.ConfigureAndVerify`.

If script GUIDs changed, create a new disposable fixture.

### API and open-Editor checks

The prepared extended fixture also supports live API tests.
These tests check batch launch, an open Editor, static analysis, saved scene settings, and protection of unsaved objects.

Run:

```powershell
$env:UNITY_API_FIXTURE_PROJECT_PATH = "C:\path\to\scratch-project"
dotnet test --project tests/AnalysisApi.Tests -- --filter "FullyQualifiedName~UnityApiFixture_"
Remove-Item Env:UNITY_API_FIXTURE_PROJECT_PATH
```

The tests find the matching Editor through Unity Hub.
Set `UNITY_API_FIXTURE_EDITOR_PATH` to use a specific Editor executable.

The tests start disposable Editor processes and change fixture scenes.
Run API and extractor tests against a shared fixture in separate test runs.
Normal CI uses fake runners for HTTP contracts, cancellation, and publication checks.

API exports replace the shared reference cache under `Library/CodeGraphExtractor/`.
Before another extended extractor run, execute `ExtendedAssetLinkFixtureSetup.ExportAndVerify`.
This pairs the cache with `extended-fixture-assets.json` again.

`UnityApiFixture_InstallsExporterAndAnalyzesAnUnconfiguredProject` creates a disposable project and installs the exporter through the API.
It checks automatic installation and all three graph outputs.
It compares source files and the package manifest before and after analysis.

The open-Editor fixture rejects expired requests and requests from another Editor session.
It also finishes an accepted request after the queue deadline.
This checks saved acceptance state.
Before release, also test an accepted command through actual compilation and domain reload.

## Desktop smoke test

The smoke test opens the real application and analyzes a disposable copy of the controlled fixture.

```powershell
$fixture = & ./tests/DependencyExplorer.Desktop.Smoke/Prepare-Fixture.ps1
dotnet run --project tests/DependencyExplorer.Desktop.Smoke -- $fixture
```

The script creates the project at a short temporary path and prints the path.
It converts namespaces for Unity 2022.3, installs the exporter, and adds a prefab-to-script reference.
Another project must be a git repository that contains `Assets/ExplorerSmokeComponent.cs`.

The test checks these items in all three graph modes:

- Node selection, JavaScript node clicks, the details, and the fit button.
- **Cancel** in the consent dialog. The manifest, the package, and the graphs stay the same.
- The **Unity must be closed** dialog when an Editor lock exists.
- A typed path that loads the saved graphs.
- The stage-time tooltip, the **Uncommitted** filter, and the **Commit…** list.
- The **Changes** tab after a C# change.
- Window shortcuts while the graph has the keyboard focus.

To check only the renderer, run:

```powershell
dotnet run --project tests/DependencyExplorer.Desktop.Smoke -- --renderer-only
```

## Release qualification

For each tested Editor and Addressables combination, record:

| Record | Required information |
| --- | --- |
| Environment | Git commit, Windows version, .NET SDK, exact Editor version, and resolved Addressables version. |
| Normal checks | Restore, build, .NET tests, and DocFX with warnings treated as errors. |
| Unity checks | All three fixture markers and non-skipped extractor and API test results. |
| Saved files | Hash comparisons for `Assets/`, `Packages/`, and `ProjectSettings/` after fixture setup. |
| Failure paths | Saved-file and dirty-state checks after rejected, canceled, and failed exports. |
| Scan window | Count-only, recount, interrupted scan, and rejected-save checks. |
| Script reload | An accepted bridge command finishes after compilation and domain reload, even after its queue deadline. |
| Viewer | Valid load, rejected load preserving state, replacement load, and dependency queries in all three modes. |

Attach logs and TRX results.
List skipped checks separately from passed checks.
Run API and extractor tests separately when they share a fixture.

Record the cause of failed and skipped checks.
Use the Unity fixture results for Editor behavior and saved-file checks.
