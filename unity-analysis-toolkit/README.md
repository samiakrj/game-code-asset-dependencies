# Unity Analysis Toolkit

A portable set of Python scripts for analyzing Unity project assets. Drop this folder into any Unity project (or run it from anywhere pointing at a project) to generate structured markdown reports.

## Requirements

- Python 3.7+
- No external dependencies (stdlib only)

## Quick Start

### Option 1: Place inside a Unity project

Copy the `unity-analysis-toolkit/` folder into the root of your Unity project and run:

```bash
cd unity-analysis-toolkit
python run_analysis.py ..
```

Or on Windows, double-click `run_analysis.bat` (it auto-detects the parent directory).

### Option 2: Point at any project

```bash
python run_analysis.py /path/to/my-unity-project
```

### Option 3: Custom output directory

```bash
python run_analysis.py /path/to/project --output ./my-reports
```

## Reports Generated

Reports are saved as markdown files in the `output/` directory (or your custom `--output` path).

| Report | File | Description |
|--------|------|-------------|
| Asset Analysis | `asset_analysis.md` | File counts by extension, category breakdown, special folder detection, top-level directory listing |
| GUID Analysis | `guid_analysis.md` | GUID-to-file mapping from `.meta` files, `m_Script` reference tracking across prefabs/scenes/assets, top referenced scripts |

## Usage

```
python run_analysis.py <project-path> [options]

Arguments:
  project-path          Path to Unity project root (must contain Assets/)

Options:
  --output, -o DIR      Output directory for reports (default: toolkit's output/)
  --skip [assets|guid]  Skip specific analyses
```

### Examples

```bash
# Analyze current directory
python run_analysis.py .

# Analyze a specific project, skip GUID analysis
python run_analysis.py C:\Projects\MyGame --skip guid

# Run individual scripts directly
python scripts/analyze_assets.py /path/to/project output/
python scripts/guid_analysis.py /path/to/project output/
```

## Folder Structure

```
unity-analysis-toolkit/
  run_analysis.py      # Main entry point - runs all analyses
  run_analysis.bat     # Windows double-click launcher
  README.md            # This file
  scripts/
    __init__.py
    analyze_assets.py  # Asset file counting and categorization
    guid_analysis.py   # GUID mapping and script reference analysis
  output/              # Generated reports go here
```

## Adding to .gitignore

If you place this inside a Unity project, you may want to ignore the generated output:

```
unity-analysis-toolkit/output/
```

## Extending

Each script in `scripts/` can be used as a standalone CLI tool or imported as a Python module:

```python
from scripts.analyze_assets import generate_report, analyze_assets
from scripts.guid_analysis import build_guid_mapping, find_script_references

# Get raw data
data = analyze_assets("/path/to/project/Assets")
print(data["category_counts"])

# Or generate a full markdown report string
report = generate_report("/path/to/project")
```

To add a new analysis script:
1. Create `scripts/my_analysis.py` with a `run_analysis(project_path, output_dir)` function
2. Import and call it from `run_analysis.py`
