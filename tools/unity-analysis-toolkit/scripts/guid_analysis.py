#!/usr/bin/env python3
"""
Unity GUID Analysis Module

Analyzes .meta files to build GUID-to-file mappings, then scans prefabs,
scenes, and asset files for m_Script references to identify which scripts
are used where.

Scans multiple locations for GUID mappings:
  1. Assets/            - project scripts and assets
  2. Library/PackageCache/ - downloaded packages (if project has been opened in Unity)
  3. Packages/           - local/embedded packages
  4. Unity global cache  - %LOCALAPPDATA%/Unity/cache (Windows)
                           ~/Library/Unity/cache (macOS)
                           ~/.cache/unity (Linux)

Usage as standalone:
    python guid_analysis.py <path-to-unity-project> [output-dir]

Usage as module:
    from scripts.guid_analysis import run_analysis
    report = run_analysis("/path/to/unity/project")
"""

import json
import os
import platform
import re
import sys
from collections import defaultdict
from datetime import datetime

UNKNOWN_LABEL = "Unknown (not resolved)"
PACKAGE_PREFIX = "[Package] "


def _scan_meta_files(search_path, guid_to_path, label_prefix=""):
    """Scan a directory tree for .meta files and add GUID mappings.

    Args:
        search_path: Directory to scan.
        guid_to_path: Dict to update with guid -> (file_path, source_label) entries.
        label_prefix: Prefix for the source label (e.g. "[Package] ").
    """
    if not os.path.isdir(search_path):
        return

    guid_pattern = re.compile(r"^guid:\s*([a-fA-F0-9]+)\s*$")

    for root, dirs, files in os.walk(search_path):
        for filename in files:
            if filename.endswith(".meta"):
                meta_path = os.path.join(root, filename)
                try:
                    with open(meta_path, "r", encoding="utf-8", errors="ignore") as f:
                        for line in f:
                            match = guid_pattern.match(line.strip())
                            if match:
                                guid = match.group(1).lower()
                                actual_file = meta_path[:-5]  # Remove '.meta'
                                if guid not in guid_to_path:
                                    guid_to_path[guid] = (actual_file, label_prefix)
                                break
                except OSError:
                    pass


def _get_unity_global_cache_paths():
    """Return a list of possible Unity global package cache directories."""
    paths = []
    system = platform.system()

    if system == "Windows":
        local_app = os.environ.get("LOCALAPPDATA", "")
        if local_app:
            paths.append(os.path.join(local_app, "Unity", "cache", "packages"))
            paths.append(os.path.join(local_app, "Unity", "cache", "npm"))
    elif system == "Darwin":
        home = os.path.expanduser("~")
        paths.append(os.path.join(home, "Library", "Unity", "cache", "packages"))
        paths.append(os.path.join(home, "Library", "Unity", "cache", "npm"))
    else:  # Linux
        home = os.path.expanduser("~")
        cache = os.environ.get("XDG_CACHE_HOME", os.path.join(home, ".cache"))
        paths.append(os.path.join(cache, "unity", "packages"))
        paths.append(os.path.join(cache, "unity", "npm"))

    return [p for p in paths if os.path.isdir(p)]


def build_guid_mapping(project_path):
    """Build a comprehensive GUID -> file path mapping from all available sources.

    Scans Assets/, Library/PackageCache/, Packages/, and the global Unity cache.

    Returns:
        tuple of (guid_to_path dict, source_stats dict)
        guid_to_path maps GUID -> (file_path, source_label)
        source_stats maps source name -> count of GUIDs found
    """
    guid_to_path = {}
    source_stats = defaultdict(int)

    # 1. Project Assets (highest priority)
    assets_path = os.path.join(project_path, "Assets")
    before = len(guid_to_path)
    _scan_meta_files(assets_path, guid_to_path, label_prefix="")
    source_stats["Assets/"] = len(guid_to_path) - before

    # 2. Library/PackageCache (available if project has been opened in Unity)
    package_cache = os.path.join(project_path, "Library", "PackageCache")
    before = len(guid_to_path)
    _scan_meta_files(package_cache, guid_to_path, label_prefix=PACKAGE_PREFIX)
    source_stats["Library/PackageCache/"] = len(guid_to_path) - before

    # 3. Packages/ directory (local/embedded packages)
    packages_path = os.path.join(project_path, "Packages")
    before = len(guid_to_path)
    _scan_meta_files(packages_path, guid_to_path, label_prefix=PACKAGE_PREFIX)
    source_stats["Packages/"] = len(guid_to_path) - before

    # 4. Global Unity cache
    for cache_path in _get_unity_global_cache_paths():
        before = len(guid_to_path)
        _scan_meta_files(cache_path, guid_to_path, label_prefix=PACKAGE_PREFIX)
        count = len(guid_to_path) - before
        if count > 0:
            source_stats[f"Global cache ({cache_path})"] = count

    return guid_to_path, dict(source_stats)


def find_script_references(assets_path, guid_mapping):
    """Scan .prefab, .unity, and .asset files for m_Script references.

    Returns:
        list of dicts with keys: asset_file, script_path, source, guid
    """
    results = []
    extensions = (".prefab", ".unity", ".asset")

    m_script_block = re.compile(r"m_Script:\s*\{([^}]*)\}", re.DOTALL)
    file_id_check = re.compile(r"fileID:\s*11500000")
    type_check = re.compile(r"type:\s*3")
    guid_extract = re.compile(r"guid:\s*([a-fA-F0-9]+)")

    for root, dirs, files in os.walk(assets_path):
        for filename in files:
            if filename.endswith(extensions):
                file_path = os.path.join(root, filename)
                try:
                    with open(file_path, "r", encoding="utf-8", errors="ignore") as f:
                        content = f.read()

                    found_guids = set()
                    for block in m_script_block.finditer(content):
                        block_content = block.group(1)
                        if file_id_check.search(block_content) and type_check.search(block_content):
                            gm = guid_extract.search(block_content)
                            if gm:
                                found_guids.add(gm.group(1).lower())

                    for guid in found_guids:
                        mapping = guid_mapping.get(guid)
                        if mapping:
                            script_path, source = mapping
                        else:
                            script_path, source = UNKNOWN_LABEL, "unresolved"
                        results.append({
                            "asset_file": file_path,
                            "script_path": script_path,
                            "source": source,
                            "guid": guid,
                        })
                except OSError:
                    pass

    return results


def _format_script_path(entry, project_path):
    """Format a script path for display, with source prefix if from a package."""
    if entry["script_path"] == UNKNOWN_LABEL:
        return UNKNOWN_LABEL

    path = entry["script_path"]

    # For package scripts, try to show package-relative path
    if entry["source"] == PACKAGE_PREFIX:
        # Extract package name from path (e.g. "com.unity.render-pipelines.universal@17.1.0")
        parts = path.replace("\\", "/").split("/")
        for i, part in enumerate(parts):
            if "@" in part or part.startswith("com.") or part.startswith("org."):
                rel = "/".join(parts[i:])
                return PACKAGE_PREFIX + rel
        # Fallback: use path relative to project
        try:
            return PACKAGE_PREFIX + os.path.relpath(path, project_path)
        except ValueError:
            return PACKAGE_PREFIX + os.path.basename(path)

    # Project-local script
    try:
        return os.path.relpath(path, project_path)
    except ValueError:
        return path


def generate_report(project_path, max_entries=100):
    """Generate a markdown GUID analysis report.

    Args:
        project_path: Path to the Unity project root.
        max_entries: Maximum number of reference entries to include in the table.

    Returns:
        Tuple of (markdown_string, data_dict), or (None, None) if Assets/ not found.
    """
    assets_path = os.path.join(project_path, "Assets")
    if not os.path.isdir(assets_path):
        return None, None

    project_name = os.path.basename(os.path.abspath(project_path))

    guid_mapping, source_stats = build_guid_mapping(project_path)
    results = find_script_references(assets_path, guid_mapping)

    lines = []
    lines.append(f"# GUID Analysis Report: {project_name}")
    lines.append(f"\n**Generated:** {datetime.now().strftime('%Y-%m-%d %H:%M:%S')}")
    lines.append(f"**Project Path:** `{os.path.abspath(project_path)}`")

    # GUID source breakdown
    total_guids = sum(source_stats.values())
    lines.append(f"**Total GUIDs mapped:** {total_guids}")
    lines.append(f"**m_Script references found:** {len(results)}")

    lines.append("\n## GUID Sources\n")
    lines.append("| Source | GUIDs Found |")
    lines.append("|--------|------------:|")
    for source, count in sorted(source_stats.items(), key=lambda x: -x[1]):
        if count > 0:
            lines.append(f"| {source} | {count} |")

    if not results:
        lines.append("\nNo m_Script references found in this project.")
        data = {
            "project_name": project_name,
            "project_path": os.path.abspath(project_path).replace("\\", "/"),
            "generated": datetime.now().strftime("%Y-%m-%d %H:%M:%S"),
            "total_guids": total_guids, "source_stats": source_stats,
            "total_references": 0, "results": [],
        }
        return "\n".join(lines), data

    # Reference table
    display = results[:max_entries]
    lines.append(f"\n## m_Script References (showing {len(display)} of {len(results)})\n")
    lines.append("| Asset File | Referenced Script | GUID |")
    lines.append("|------------|-------------------|------|")

    for entry in display:
        asset_rel = os.path.relpath(entry["asset_file"], project_path)
        script_rel = _format_script_path(entry, project_path)

        # Truncate long paths
        if len(asset_rel) > 65:
            asset_rel = "..." + asset_rel[-62:]
        if len(script_rel) > 65:
            script_rel = "..." + script_rel[-62:]

        lines.append(f"| {asset_rel} | {script_rel} | `{entry['guid'][:12]}...` |")

    if len(results) > max_entries:
        lines.append(f"\n*... and {len(results) - max_entries} more entries*")

    # Summary statistics
    unique_scripts = set(r["script_path"] for r in results)
    unique_assets = set(r["asset_file"] for r in results)
    unknown_refs = sum(1 for r in results if r["script_path"] == UNKNOWN_LABEL)
    package_refs = sum(1 for r in results if r["source"] == PACKAGE_PREFIX)
    project_refs = sum(1 for r in results if r["source"] == "" and r["script_path"] != UNKNOWN_LABEL)

    lines.append("\n## Summary Statistics\n")
    lines.append("| Metric | Value |")
    lines.append("|--------|------:|")
    lines.append(f"| Total m_Script references | {len(results)} |")
    lines.append(f"| Unique scripts referenced | {len(unique_scripts)} |")
    lines.append(f"| Unique assets with script refs | {len(unique_assets)} |")
    lines.append(f"| Resolved to project scripts | {project_refs} |")
    lines.append(f"| Resolved to package scripts | {package_refs} |")
    lines.append(f"| Unresolved references | {unknown_refs} |")

    if unknown_refs > 0:
        lines.append(f"\n*Unresolved references are typically from Unity built-in modules or")
        lines.append(f"packages not available locally. Open the project in Unity to populate")
        lines.append(f"Library/PackageCache/ and re-run for better resolution.*")

    # Top referenced scripts
    script_counts = defaultdict(int)
    for r in results:
        display_path = _format_script_path(r, project_path)
        script_counts[display_path] += 1

    top_scripts = sorted(script_counts.items(), key=lambda x: -x[1])[:15]

    lines.append("\n## Top Referenced Scripts\n")
    lines.append("| Script | Reference Count |")
    lines.append("|--------|----------------:|")
    for script, count in top_scripts:
        if len(script) > 70:
            script = "..." + script[-67:]
        lines.append(f"| {script} | {count} |")

    lines.append("\n---\n*Report generated by Unity Analysis Toolkit*")

    # Build JSON data
    data = {
        "project_name": project_name,
        "project_path": os.path.abspath(project_path).replace("\\", "/"),
        "generated": datetime.now().strftime("%Y-%m-%d %H:%M:%S"),
        "total_guids": total_guids,
        "source_stats": source_stats,
        "total_references": len(results),
        "summary": {
            "unique_scripts": len(unique_scripts),
            "unique_assets": len(unique_assets),
            "project_refs": project_refs,
            "package_refs": package_refs,
            "unresolved_refs": unknown_refs,
        },
        "top_scripts": [{"script": s, "count": c} for s, c in top_scripts],
        "results": [
            {
                "asset_file": os.path.relpath(r["asset_file"], project_path).replace("\\", "/"),
                "script_path": _format_script_path(r, project_path),
                "guid": r["guid"],
                "source": "project" if r["source"] == "" else "package" if r["source"] == PACKAGE_PREFIX else "unresolved",
            }
            for r in results
        ],
    }

    return "\n".join(lines), data


def run_analysis(project_path, output_dir=None, max_entries=100):
    """Run GUID analysis and optionally write to files.

    Args:
        project_path: Path to the Unity project root.
        output_dir: If provided, write reports to this directory.
        max_entries: Maximum reference entries in the table.

    Returns:
        The report string.
    """
    result = generate_report(project_path, max_entries)
    if result[0] is None:
        msg = f"Error: Assets directory not found at {os.path.join(project_path, 'Assets')}"
        print(msg)
        return msg

    report, data = result
    print(report)

    if output_dir:
        os.makedirs(output_dir, exist_ok=True)
        md_path = os.path.join(output_dir, "guid_analysis.md")
        json_path = os.path.join(output_dir, "guid_analysis.json")
        with open(md_path, "w", encoding="utf-8") as f:
            f.write(report)
        with open(json_path, "w", encoding="utf-8") as f:
            json.dump(data, f, indent=2)
            f.write("\n")
        print(f"\nReports saved to: {md_path}, {json_path}")

    return report


if __name__ == "__main__":
    if len(sys.argv) < 2:
        print("Usage: python guid_analysis.py <path-to-unity-project> [output-dir]")
        print("\nArguments:")
        print("  path-to-unity-project  Root of the Unity project (contains Assets/)")
        print("  output-dir             Optional directory for the markdown report")
        sys.exit(1)

    project = sys.argv[1]
    output = sys.argv[2] if len(sys.argv) > 2 else None
    run_analysis(project, output)
    sys.exit(0 if os.path.isdir(os.path.join(project, "Assets")) else 1)
