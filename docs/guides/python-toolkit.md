# Unity Analysis Toolkit

The Python toolkit reads Unity project files directly.
It creates Markdown and JSON reports.
It uses the Python standard library.

## Run

From the repository root, run:

```sh
python tools/unity-analysis-toolkit/run_analysis.py /path/to/unity-project
```

The project path must contain an `Assets/` directory.
Reports go to `tools/unity-analysis-toolkit/output/` by default.

To select another output directory, run:

```sh
python tools/unity-analysis-toolkit/run_analysis.py /path/to/unity-project --output ./reports
```

To skip the GUID report, run:

```sh
python tools/unity-analysis-toolkit/run_analysis.py /path/to/unity-project --skip guid
```

The `--skip` option accepts `assets`, `guid`, and `code`.
On Windows, use `py -3` if the `python` command is unavailable.

## Reports

Each analysis creates a `.md` file and a `.json` file.

| Report name | Contents |
| --- | --- |
| `asset_analysis` | File counts, asset categories, Unity version, and special folders such as `Resources` and `StreamingAssets`. |
| `guid_analysis` | GUID-to-file mappings from `.meta` files and script references in scenes, prefabs, and assets. |
| `code_references` | C# text-pattern matches, such as serialized asset fields and common load calls. |

The code report uses text patterns to identify asset fields and load calls.
Each match includes the source location.

For requirements and test commands, read the [build and test guide](../getting-started.md#build-and-test).
