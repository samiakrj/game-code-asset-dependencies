#!/usr/bin/env python3
"""
Unity Analysis Toolkit - Main Entry Point

Runs all analysis scripts against a Unity project and outputs structured
markdown reports to the output/ directory.

Usage:
    python run_analysis.py <path-to-unity-project>
    python run_analysis.py .                          # current directory
    python run_analysis.py ../my-game --output ./reports

If no project path is given, the script looks for an Assets/ folder in the
current working directory.
"""

import argparse
import os
import sys
from datetime import datetime

# Allow running from the toolkit directory or as a module
SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, SCRIPT_DIR)

from scripts.analyze_assets import run_analysis as run_asset_analysis
from scripts.guid_analysis import run_analysis as run_guid_analysis
from scripts.code_references import run_analysis as run_code_analysis


def find_unity_project(path):
    """Validate that the given path contains an Assets/ folder."""
    path = os.path.abspath(path)
    assets = os.path.join(path, "Assets")
    if os.path.isdir(assets):
        return path
    return None


def main():
    parser = argparse.ArgumentParser(
        description="Unity Analysis Toolkit - Analyze Unity project assets and dependencies.",
        formatter_class=argparse.RawDescriptionHelpFormatter,
        epilog="""
Examples:
  python run_analysis.py .
  python run_analysis.py C:\\Projects\\MyGame
  python run_analysis.py ../my-game --output ./reports
  python run_analysis.py . --skip guid
        """,
    )
    parser.add_argument(
        "project_path",
        nargs="?",
        default=".",
        help="Path to the Unity project root (default: current directory)",
    )
    parser.add_argument(
        "--output", "-o",
        default=None,
        help="Output directory for reports (default: <toolkit>/output/)",
    )
    parser.add_argument(
        "--skip",
        nargs="*",
        choices=["assets", "guid", "code"],
        default=[],
        help="Skip specific analyses (e.g., --skip guid)",
    )

    args = parser.parse_args()

    # Resolve project path
    project_path = find_unity_project(args.project_path)
    if project_path is None:
        print(f"Error: No Assets/ folder found at '{os.path.abspath(args.project_path)}'")
        print("Make sure you point to a Unity project root directory.")
        sys.exit(1)

    # Resolve output directory
    output_dir = args.output if args.output else os.path.join(SCRIPT_DIR, "output")
    os.makedirs(output_dir, exist_ok=True)

    project_name = os.path.basename(project_path)
    print("=" * 60)
    print(f"  Unity Analysis Toolkit")
    print(f"  Project: {project_name}")
    print(f"  Path:    {project_path}")
    print(f"  Output:  {os.path.abspath(output_dir)}")
    print("=" * 60)

    analyses_run = 0

    # --- Asset Analysis ---
    if "assets" not in args.skip:
        print(f"\n{'-' * 60}")
        print("  Running Asset Analysis...")
        print(f"{'-' * 60}\n")
        run_asset_analysis(project_path, output_dir)
        analyses_run += 1

    # --- GUID Analysis ---
    if "guid" not in args.skip:
        print(f"\n{'-' * 60}")
        print("  Running GUID Analysis...")
        print(f"{'-' * 60}\n")
        run_guid_analysis(project_path, output_dir)
        analyses_run += 1

    # --- Code Reference Analysis ---
    if "code" not in args.skip:
        print(f"\n{'-' * 60}")
        print("  Running Code Reference Analysis...")
        print(f"{'-' * 60}\n")
        run_code_analysis(project_path, output_dir)
        analyses_run += 1

    # Done
    print(f"\n{'=' * 60}")
    print(f"  Complete! {analyses_run} analysis report(s) saved to:")
    print(f"  {os.path.abspath(output_dir)}")
    print(f"{'=' * 60}")


if __name__ == "__main__":
    main()
