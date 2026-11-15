#!/usr/bin/env python3
"""
Unity Asset Analysis Module

Walks a Unity project's Assets directory and produces a comprehensive report:
- Project version detection
- File counts by extension with category classification
- Category summary with percentages
- Special folder detection (Resources, StreamingAssets, Addressables, AssetBundles)
- Top-level subdirectory breakdown

Outputs both markdown and JSON.

Usage as standalone:
    python analyze_assets.py <path-to-unity-project> [output-dir]

Usage as module:
    from scripts.analyze_assets import run_analysis
    report = run_analysis("/path/to/unity/project")
"""

import json
import os
import sys
from collections import defaultdict
from datetime import datetime

# Extension-to-category mapping (all lowercase)
EXTENSION_CATEGORIES = {
    # Code
    ".cs": "Code",
    # Images
    ".png": "Images", ".jpg": "Images", ".jpeg": "Images", ".bmp": "Images",
    ".tga": "Images", ".psd": "Images", ".exr": "Images", ".hdr": "Images",
    # Audio
    ".wav": "Audio", ".mp3": "Audio", ".ogg": "Audio", ".aif": "Audio", ".aiff": "Audio",
    # Animations
    ".anim": "Animations", ".controller": "Animations",
    # Prefabs
    ".prefab": "Prefabs",
    # Scenes
    ".unity": "Scenes",
    # Materials
    ".mat": "Materials",
    # Assets/Config
    ".asset": "Assets/Config",
    # 3D Models
    ".fbx": "3D Models", ".obj": "3D Models", ".blend": "3D Models", ".dae": "3D Models",
    # Fonts
    ".ttf": "Fonts", ".otf": "Fonts",
    # Textures
    ".tif": "Textures", ".tiff": "Textures",
    # Meta
    ".meta": "Meta",
    # Shaders
    ".shader": "Shaders", ".shadergraph": "Shaders", ".hlsl": "Shaders",
    ".cginc": "Shaders", ".shadersubgraph": "Shaders",
    # Config/Data
    ".json": "Config/Data", ".xml": "Config/Data",
    ".txt": "Text/Data", ".bytes": "Binary/Data",
}


def _deterministic_walk(root):
    """Walk directory tree in sorted order for reproducible output."""
    for current_root, dirs, files in os.walk(root):
        dirs[:] = sorted(dirs)
        files = sorted(files)
        yield current_root, dirs, files


def get_category(ext):
    """Get the category for a file extension (case-insensitive)."""
    return EXTENSION_CATEGORIES.get(ext.lower(), "Other")


def read_project_version(project_path):
    """Read Unity editor version from ProjectSettings/ProjectVersion.txt."""
    version_file = os.path.join(project_path, "ProjectSettings", "ProjectVersion.txt")
    if not os.path.isfile(version_file):
        return {"exists": False, "editor_version": ""}

    try:
        with open(version_file, "r", encoding="utf-8", errors="ignore") as f:
            content = f.read().strip()
        for line in content.splitlines():
            if line.strip().startswith("m_EditorVersion:"):
                return {"exists": True, "editor_version": line.split(":", 1)[1].strip()}
    except OSError:
        pass
    return {"exists": True, "editor_version": ""}


def analyze_assets(assets_path):
    """Walk the Assets directory and collect file statistics.

    Returns:
        dict with keys: extension_counts, category_counts, addressable_folders,
                        assetbundle_folders, resources_folders, total_files
    """
    extension_counts = defaultdict(int)
    category_counts = defaultdict(int)
    addressable_folders = []
    assetbundle_folders = []
    resources_folders = []
    total_files = 0

    for root, dirs, files in _deterministic_walk(assets_path):
        for d in dirs:
            d_lower = d.lower()
            full = os.path.join(root, d)
            if "addressable" in d_lower:
                addressable_folders.append(full)
            if "assetbundle" in d_lower:
                assetbundle_folders.append(full)
            if d_lower == "resources":
                resources_folders.append(full)

        for filename in files:
            total_files += 1
            ext = os.path.splitext(filename)[1].lower()
            if ext:
                extension_counts[ext] += 1
                category_counts[get_category(ext)] += 1
            else:
                extension_counts["(no extension)"] += 1
                category_counts["Other"] += 1

    return {
        "extension_counts": dict(extension_counts),
        "category_counts": dict(category_counts),
        "addressable_folders": addressable_folders,
        "assetbundle_folders": assetbundle_folders,
        "resources_folders": resources_folders,
        "total_files": total_files,
    }


def check_special_folders(assets_path):
    """Check for Unity special folders and return info about them."""
    specials = {}

    for name in ("Resources", "StreamingAssets"):
        folder = os.path.join(assets_path, name)
        if os.path.isdir(folder):
            count = sum(1 for _, _, files in os.walk(folder)
                        for f in files if not f.endswith(".meta"))
            specials[name] = {"exists": True, "file_count": count}
        else:
            specials[name] = {"exists": False, "file_count": 0}

    return specials


def get_top_level_subdirs(assets_path):
    """Get top-level subdirectories with file counts."""
    subdirs = []
    try:
        for name in sorted(os.listdir(assets_path)):
            full = os.path.join(assets_path, name)
            if os.path.isdir(full):
                count = sum(len(files) for _, _, files in os.walk(full))
                subdirs.append((name, count))
    except OSError:
        pass
    return subdirs


def collect_data(project_path):
    """Collect all analysis data as a structured dict (for JSON output).

    Returns:
        dict with all analysis data, or None if Assets/ not found.
    """
    assets_path = os.path.join(project_path, "Assets")
    if not os.path.isdir(assets_path):
        return None

    project_name = os.path.basename(os.path.abspath(project_path))
    version_info = read_project_version(project_path)
    data = analyze_assets(assets_path)
    specials = check_special_folders(assets_path)
    subdirs = get_top_level_subdirs(assets_path)

    return {
        "project_name": project_name,
        "project_path": os.path.abspath(project_path).replace("\\", "/"),
        "generated": datetime.now().strftime("%Y-%m-%d %H:%M:%S"),
        "editor_version": version_info["editor_version"],
        "total_files": data["total_files"],
        "extension_counts": dict(sorted(data["extension_counts"].items(), key=lambda x: (-x[1], x[0]))),
        "category_counts": dict(sorted(data["category_counts"].items(), key=lambda x: (-x[1], x[0]))),
        "special_folders": {
            name: {
                "exists": info["exists"],
                "file_count": info["file_count"],
            }
            for name, info in specials.items()
        },
        "addressable_folders": [os.path.relpath(f, assets_path).replace("\\", "/") for f in data["addressable_folders"]],
        "assetbundle_folders": [os.path.relpath(f, assets_path).replace("\\", "/") for f in data["assetbundle_folders"]],
        "resources_folders": [os.path.relpath(f, assets_path).replace("\\", "/") for f in data["resources_folders"]],
        "top_level_subdirs": [{"name": n, "files": c} for n, c in subdirs],
    }


def generate_report(project_path):
    """Generate a full markdown report string for the given Unity project.

    Args:
        project_path: Path to the Unity project root (containing an Assets/ folder).

    Returns:
        Tuple of (markdown_string, data_dict), or (None, None) if Assets/ not found.
    """
    data = collect_data(project_path)
    if data is None:
        return None, None

    assets_path = os.path.join(project_path, "Assets")

    lines = []
    lines.append(f"# Asset Analysis Report: {data['project_name']}")
    lines.append(f"\n**Generated:** {data['generated']}")
    lines.append(f"**Project Path:** `{data['project_path']}`")
    if data["editor_version"]:
        lines.append(f"**Unity Version:** {data['editor_version']}")
    lines.append(f"**Total Files:** {data['total_files']}")

    # --- File counts by extension ---
    lines.append("\n## File Counts by Extension\n")
    lines.append("| Extension | Count | Percentage | Category |")
    lines.append("|-----------|------:|-----------:|----------|")

    for ext, count in data["extension_counts"].items():
        pct = (count / data["total_files"] * 100) if data["total_files"] > 0 else 0
        cat = get_category(ext) if ext != "(no extension)" else "Other"
        lines.append(f"| {ext} | {count} | {pct:.1f}% | {cat} |")

    # --- Category summary ---
    lines.append("\n## Summary by Category\n")
    lines.append("| Category | Total Files | Percentage |")
    lines.append("|----------|------------:|-----------:|")

    for cat, count in data["category_counts"].items():
        pct = (count / data["total_files"] * 100) if data["total_files"] > 0 else 0
        lines.append(f"| {cat} | {count} | {pct:.1f}% |")

    # --- Special folders ---
    lines.append("\n## Special Folders\n")
    for name, info in data["special_folders"].items():
        if info["exists"]:
            lines.append(f"- **Assets/{name}/**: {info['file_count']} assets (non-meta)")
        else:
            lines.append(f"- **Assets/{name}/**: not found")

    if data["resources_folders"]:
        lines.append("\n### All Resources/ Folders\n")
        for folder in data["resources_folders"]:
            lines.append(f"- Assets/{folder}/")

    lines.append("\n### Addressables-related Folders\n")
    if data["addressable_folders"]:
        for folder in data["addressable_folders"]:
            full = os.path.join(assets_path, folder)
            count = sum(len(files) for _, _, files in os.walk(full))
            lines.append(f"- **Assets/{folder}/**: {count} files")
    else:
        lines.append("No Addressables-related folders found.")

    if data["assetbundle_folders"]:
        lines.append("\n### AssetBundle-related Folders\n")
        for folder in data["assetbundle_folders"]:
            full = os.path.join(assets_path, folder)
            count = sum(len(files) for _, _, files in os.walk(full))
            lines.append(f"- **Assets/{folder}/**: {count} files")

    # --- Top-level subdirectories ---
    lines.append("\n## Top-Level Subdirectories\n")
    lines.append("| Directory | Files |")
    lines.append("|-----------|------:|")
    for entry in data["top_level_subdirs"]:
        lines.append(f"| {entry['name']} | {entry['files']} |")

    lines.append("\n---\n*Report generated by Unity Analysis Toolkit*")
    return "\n".join(lines), data


def run_analysis(project_path, output_dir=None):
    """Run asset analysis and optionally write to files.

    Args:
        project_path: Path to the Unity project root.
        output_dir: If provided, write reports to this directory.

    Returns:
        The report string.
    """
    report, data = generate_report(project_path)
    if report is None:
        msg = f"Error: Assets directory not found at {os.path.join(project_path, 'Assets')}"
        print(msg)
        return msg

    print(report)

    if output_dir:
        os.makedirs(output_dir, exist_ok=True)
        md_path = os.path.join(output_dir, "asset_analysis.md")
        json_path = os.path.join(output_dir, "asset_analysis.json")
        with open(md_path, "w", encoding="utf-8") as f:
            f.write(report)
        with open(json_path, "w", encoding="utf-8") as f:
            json.dump(data, f, indent=2)
            f.write("\n")
        print(f"\nReports saved to: {md_path}, {json_path}")

    return report


if __name__ == "__main__":
    if len(sys.argv) < 2:
        print("Usage: python analyze_assets.py <path-to-unity-project> [output-dir]")
        print("\nArguments:")
        print("  path-to-unity-project  Root of the Unity project (contains Assets/)")
        print("  output-dir             Optional directory for the markdown report")
        sys.exit(1)

    project = sys.argv[1]
    output = sys.argv[2] if len(sys.argv) > 2 else None
    run_analysis(project, output)
    sys.exit(0 if os.path.isdir(os.path.join(project, "Assets")) else 1)
