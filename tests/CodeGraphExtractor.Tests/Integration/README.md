# Extractor integration testing

Use the [root build/test commands](../../../README.md#build-and-test) for the
normal suite. This guide covers expected-graph comparison against a real project
and the additional Unity code-to-asset fixture.

## Controlled code-graph fixture

With no external-project environment variables set, the integration test copies
[ControlledUnityProject](../../CodeGraphFixtures/ControlledUnityProject/) to a
temporary directory and generates a portable compilation manifest. It runs the
real extractor without requiring Unity installation.

The [hand-written expected graph](../../CodeGraphFixtures/ControlledUnityProject/expected-code-graph.json)
is the reference for nodes, type edges, and file edges. Duplicate records are
always errors. `strict` defaults to `true`, which rejects missing and unexpected
records. Set it to `false` for a manually verified subset of a larger project;
additional records are then allowed.

## Validate a real Unity project

Keep real game checkouts outside this repository. Use the correct project root,
ensure it compiles, and [refresh its compilation manifest](../../../src/CodeGraphExtractor/README.md#export-a-code-graph).
Create a hand-written expected graph following the controlled example, then run
from the repository root:

```powershell
.\tests\CodeGraphExtractor.Tests\Integration\run-code-graph-validation.ps1 `
  -ProjectPath "C:\path\to\UnityProject" `
  -ExpectedPath "C:\path\to\Game.expected.json"
```

The script supplies `CODE_GRAPH_PROJECT_PATH` and `CODE_GRAPH_EXPECTED_PATH`,
runs only `CodeGraphIntegration_MatchesExpectedGraph`, and restores the previous
environment values afterward. Both values must be supplied together when running
that test directly.

`VALIDATION PASSED` means all expected conditions were met under the chosen
strict/subset mode. Failures identify missing, unexpected, duplicate, or invalid
references. The actual JSON is saved under `TestResults/CodeGraph/` for inspection.

## Unity code-to-asset fixture

Use a fresh disposable Unity project that meets the
[root prerequisites](../../../README.md#prerequisites), with the local package
installed. Copy [CodeAssetLinks](../../CodeGraphFixtures/CodeAssetLinks/) into
`Assets/CodeAssetLinks`. Run the fixture with the project closed:

```sh
/path/to/Unity -batchmode -nographics -quit -projectPath /path/to/scratch-project \
  -executeMethod CodeAssetLinkFixtureSetup.CreateAndVerify -logFile /path/to/fixture.log
```

Creation refuses to overwrite existing fixture data. It creates a prefab with
ordinary, inherited, and array references, two scene instances, a Resources
prefab, a texture, and a built-in GUISkin example. The check verifies unchanged
asset bytes, scene setup, and original scan bytes. A dirty scene must remain
unsaved and produce a skip diagnostic.

The original-format scan is written to
`Library/CodeGraphExtractor/fixture-assets.json`; the manifest and reference cache
are also prepared. Use that scan with the
[edge-export command](../../../src/CodeGraphExtractor/README.md#export-code-to-asset-edges).

Check that code-only and edge-enabled extraction produce identical code JSON,
and that the original `CodeGraphEngine` and `AssetGraphEngine` still accept their
respective outputs. The edge file should retain inherited `icon` evidence,
distinct scene/array sites, synchronous/asynchronous load sites, an Editor-only
load from the fixture setup, and diagnostics for the dynamic load and GUISkin.
The [contracts](../../../src/CodeGraphExtractor/README.md#cross-graph-json-contract)
define the expected IDs, directions, and supported reference shapes.
