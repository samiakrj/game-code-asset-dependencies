# Unity Analysis Toolkit

A portable set of Python scripts for analyzing Unity project assets and code dependencies. Drop this folder into any Unity project (or run it from anywhere pointing at a project) to generate structured reports in markdown and JSON.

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

Each analysis produces both a markdown report (human-readable) and a JSON file (machine-readable) in the `output/` directory (or your custom `--output` path).

| Report | Files | Description |
|--------|-------|-------------|
| Asset Analysis | `asset_analysis.md` / `.json` | File counts by extension, category breakdown, Unity version, special folder detection (Resources, StreamingAssets, Addressables), top-level directory listing |
| GUID Analysis | `guid_analysis.md` / `.json` | GUID-to-file mapping from `.meta` files across Assets/, Library/PackageCache/, Packages/, and Unity global cache. Tracks `m_Script` references in prefabs/scenes/assets, top referenced scripts |
| Code References | `code_references.md` / `.json` | Code-level asset dependency analysis: SerializeField/public fields, Resources.Load (with path resolution), scene loading, Instantiate (MonoBehaviour + ECS), audio/animation/material references, component lookups, boundary node analysis, dependency patterns |

## Usage

```
python run_analysis.py <project-path> [options]

Arguments:
  project-path               Path to Unity project root (must contain Assets/)

Options:
  --output, -o DIR           Output directory for reports (default: toolkit's output/)
  --skip [assets|guid|code]  Skip specific analyses
```

### Examples

```bash
# Analyze current directory
python run_analysis.py .

# Analyze a specific project, skip GUID analysis
python run_analysis.py C:\Projects\MyGame --skip guid

# Only run code reference analysis
python run_analysis.py . --skip assets guid

# Run individual scripts directly
python scripts/analyze_assets.py /path/to/project output/
python scripts/guid_analysis.py /path/to/project output/
python scripts/code_references.py /path/to/project output/
```

## Folder Structure

```
unity-analysis-toolkit/
  run_analysis.py        # Main entry point - runs all analyses
  run_analysis.bat       # Windows double-click launcher
  README.md              # This file
  scripts/
    __init__.py
    analyze_assets.py    # Asset file counting and categorization
    guid_analysis.py     # GUID mapping and script reference analysis
    code_references.py   # Code-level asset dependency analysis
  output/                # Generated reports go here (md + json)
```

## What Each Analysis Detects

### Asset Analysis (`analyze_assets.py`)
- Unity editor version from ProjectVersion.txt
- File counts by extension with category classification
- Category summary with percentages
- Special folders: Resources/, StreamingAssets/, Addressables, AssetBundles
- All nested Resources/ folders (not just top-level)
- Top-level subdirectory breakdown

### GUID Analysis (`guid_analysis.py`)
- Scans `.meta` files for GUID mappings from multiple sources:
  - `Assets/` (project scripts)
  - `Library/PackageCache/` (downloaded packages, requires opening project in Unity)
  - `Packages/` (local/embedded packages)
  - Unity global cache (platform-specific)
- Finds `m_Script` references in `.prefab`, `.unity`, and `.asset` files
- Shows which scripts are referenced most
- Reports resolved vs unresolved GUIDs with source breakdown

### Code References (`code_references.py`)
- **Inspector fields**: `[SerializeField]` and public asset fields (GameObject, AudioClip, Material, etc.)
- **Resources.Load**: Extracts paths, resolves them against actual project files
- **Scene loading**: `SceneManager.LoadScene/LoadSceneAsync`, EditorBuildSettings scene list
- **Instantiate**: Separates MonoBehaviour vs ECS instantiation patterns
- **Audio**: `.clip=` assignment, `PlayOneShot()`, AudioClip serialized fields
- **Animation**: `Animator.Play/SetTrigger/SetBool/SetFloat`, AnimationClip fields
- **Material/Shader**: `.material=` assignment, `Material.SetTexture/SetFloat/SetColor`
- **Component lookup**: `GetComponent`, `FindObjectOfType`, `FindAnyObjectByType`, etc.
- **Addressables/AssetBundles**: `Addressables.LoadAssetAsync`, `AssetBundle.Load*`
- **AssetDatabase**: Editor-only `LoadAssetAtPath` calls
- **String literal resolution**: Maps string paths in code to actual project files
- **Boundary nodes**: Scripts and assets with the most cross-references
- **Dependency patterns**: Summary of how the project connects code to assets
- **Extraction difficulty**: Rates which dependencies are easy vs hard to trace

## Adding to .gitignore

If you place this inside a Unity project, you may want to ignore the generated output:

```
unity-analysis-toolkit/output/
```

## Extending

Each script in `scripts/` can be used as a standalone CLI tool or imported as a Python module:

```python
from scripts.analyze_assets import generate_report, collect_data
from scripts.guid_analysis import build_guid_mapping, find_script_references
from scripts.code_references import analyze_scripts, detect_loading_systems

# Get raw structured data
data = collect_data("/path/to/project")
print(data["category_counts"])

# Get both markdown and JSON-ready dict
report_md, report_data = generate_report("/path/to/project")
```

To add a new analysis script:
1. Create `scripts/my_analysis.py` with a `run_analysis(project_path, output_dir)` function
2. Have `generate_report()` return a `(markdown_string, data_dict)` tuple
3. Import and call it from `run_analysis.py`
