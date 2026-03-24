#!/usr/bin/env python3
"""
Unity Asset Analysis Module

Walks a Unity project's Assets directory and produces a comprehensive report:
- File counts by extension with category classification
- Category summary with percentages
- Special folder detection (Resources, StreamingAssets, Addressables)
- Top-level subdirectory breakdown

Usage as standalone:
    python analyze_assets.py <path-to-unity-project>

Usage as module:
    from scripts.analyze_assets import run_analysis
    report = run_analysis("/path/to/unity/project")
"""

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
}


def get_category(ext):
    """Get the category for a file extension (case-insensitive)."""
    return EXTENSION_CATEGORIES.get(ext.lower(), "Other")


def analyze_assets(assets_path):
    """Walk the Assets directory and collect file statistics.

    Returns:
        dict with keys: extension_counts, category_counts, addressable_folders, total_files
    """
    extension_counts = defaultdict(int)
    category_counts = defaultdict(int)
    addressable_folders = []
    total_files = 0

    for root, dirs, files in os.walk(assets_path):
        for d in dirs:
            if "addressable" in d.lower():
                addressable_folders.append(os.path.join(root, d))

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
        "total_files": total_files,
    }


def check_special_folders(assets_path):
    """Check for Unity special folders and return info about them."""
    specials = {}

    for name in ("Resources", "StreamingAssets"):
        folder = os.path.join(assets_path, name)
        if os.path.isdir(folder):
            count = sum(len(files) for _, _, files in os.walk(folder))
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


def generate_report(project_path):
    """Generate a full markdown report string for the given Unity project.

    Args:
        project_path: Path to the Unity project root (containing an Assets/ folder).

    Returns:
        The markdown report as a string, or None if Assets/ not found.
    """
    assets_path = os.path.join(project_path, "Assets")
    if not os.path.isdir(assets_path):
        return None

    project_name = os.path.basename(os.path.abspath(project_path))
    data = analyze_assets(assets_path)
    specials = check_special_folders(assets_path)
    subdirs = get_top_level_subdirs(assets_path)

    lines = []
    lines.append(f"# Asset Analysis Report: {project_name}")
    lines.append(f"\n**Generated:** {datetime.now().strftime('%Y-%m-%d %H:%M:%S')}")
    lines.append(f"**Project Path:** `{os.path.abspath(project_path)}`")
    lines.append(f"**Total Files:** {data['total_files']}")

    # --- File counts by extension ---
    lines.append("\n## File Counts by Extension\n")
    lines.append("| Extension | Count | Percentage | Category |")
    lines.append("|-----------|------:|-----------:|----------|")

    sorted_exts = sorted(data["extension_counts"].items(), key=lambda x: (-x[1], x[0]))
    for ext, count in sorted_exts:
        pct = (count / data["total_files"] * 100) if data["total_files"] > 0 else 0
        cat = get_category(ext) if ext != "(no extension)" else "Other"
        lines.append(f"| {ext} | {count} | {pct:.1f}% | {cat} |")

    # --- Category summary ---
    lines.append("\n## Summary by Category\n")
    lines.append("| Category | Total Files | Percentage |")
    lines.append("|----------|------------:|-----------:|")

    sorted_cats = sorted(data["category_counts"].items(), key=lambda x: (-x[1], x[0]))
    for cat, count in sorted_cats:
        pct = (count / data["total_files"] * 100) if data["total_files"] > 0 else 0
        lines.append(f"| {cat} | {count} | {pct:.1f}% |")

    # --- Special folders ---
    lines.append("\n## Special Folders\n")
    for name, info in specials.items():
        if info["exists"]:
            lines.append(f"- **Assets/{name}/**: {info['file_count']} files")
        else:
            lines.append(f"- **Assets/{name}/**: not found")

    lines.append("\n### Addressables-related Folders\n")
    if data["addressable_folders"]:
        for folder in data["addressable_folders"]:
            rel = os.path.relpath(folder, assets_path)
            count = sum(len(files) for _, _, files in os.walk(folder))
            lines.append(f"- **Assets/{rel}/**: {count} files")
    else:
        lines.append("No Addressables-related folders found.")

    addressable_data = os.path.join(assets_path, "AddressableAssetsData")
    if os.path.isdir(addressable_data) and addressable_data not in data["addressable_folders"]:
        count = sum(len(files) for _, _, files in os.walk(addressable_data))
        lines.append(f"- **Assets/AddressableAssetsData/**: {count} files")

    # --- Top-level subdirectories ---
    lines.append("\n## Top-Level Subdirectories\n")
    lines.append("| Directory | Files |")
    lines.append("|-----------|------:|")
    for name, count in subdirs:
        lines.append(f"| {name} | {count} |")

    lines.append("\n---\n*Report generated by Unity Analysis Toolkit*")
    return "\n".join(lines)


def run_analysis(project_path, output_dir=None):
    """Run asset analysis and optionally write to a file.

    Args:
        project_path: Path to the Unity project root.
        output_dir: If provided, write the report to this directory.

    Returns:
        The report string.
    """
    report = generate_report(project_path)
    if report is None:
        msg = f"Error: Assets directory not found at {os.path.join(project_path, 'Assets')}"
        print(msg)
        return msg

    print(report)

    if output_dir:
        os.makedirs(output_dir, exist_ok=True)
        out_path = os.path.join(output_dir, "asset_analysis.md")
        with open(out_path, "w", encoding="utf-8") as f:
            f.write(report)
        print(f"\nReport saved to: {out_path}")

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
