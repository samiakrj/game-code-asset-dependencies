# Unity Analysis Toolkit

This standard-library-only Python tool scans a Unity project without requiring
the Unity Editor. It writes Markdown and JSON reports to `output/` by default.

## Run

From the repository root:

```sh
python tools/unity-analysis-toolkit/run_analysis.py /path/to/unity-project
```

Choose another output directory or skip analyses with:

```sh
python tools/unity-analysis-toolkit/run_analysis.py /path/to/unity-project --output ./reports
python tools/unity-analysis-toolkit/run_analysis.py /path/to/unity-project --skip guid
```

The project path must contain an `Assets/` directory. The `--skip` option
accepts `assets`, `guid`, and `code`.

## Reports

The tool creates a Markdown and JSON report for each analysis:

- `asset_analysis`: file counts, asset categories, Unity version, and special
  folders such as `Resources` and `StreamingAssets`.
- `guid_analysis`: GUID mappings from `.meta` files and script references in
  scenes, prefabs, and assets.
- `code_references`: pattern-based C# reference findings such as serialized
  asset fields and common load calls. This is a report, not a Roslyn analysis
  or a graph merged with GraphEngine.

For prerequisites and the Python test command, see the
[root build and test guide](../getting-started.md#build-and-test).
