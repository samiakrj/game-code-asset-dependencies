"""End-to-end tests that drive run_analysis.py the way a user would."""

import json
import os
import subprocess
import sys
import unittest

TOOLKIT_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
RUN_ANALYSIS = os.path.join(TOOLKIT_ROOT, "run_analysis.py")

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import fixtures  # noqa: E402  (sibling module, see sys.path note above)


class RunAnalysisCliTests(unittest.TestCase):
    def setUp(self):
        self.tmp, self.project = fixtures.temporary_project()
        self.addCleanup(self.tmp.cleanup)
        self.output = os.path.join(self.tmp.name, "reports")

    def run_cli(self, *args):
        """Run the toolkit CLI and return the completed process."""
        return subprocess.run(
            [sys.executable, RUN_ANALYSIS, *args],
            cwd=TOOLKIT_ROOT,
            capture_output=True,
            text=True,
            timeout=300,
            check=False,
        )

    def read_json(self, filename):
        with open(os.path.join(self.output, filename), "r", encoding="utf-8") as handle:
            return json.load(handle)

    def test_writes_markdown_and_json_reports(self):
        # GUID analysis is skipped because it also scans the machine's global
        # Unity package cache, which is absent on CI and slow on a dev box.
        result = self.run_cli(self.project, "--output", self.output, "--skip", "guid")

        self.assertEqual(0, result.returncode, result.stderr)
        for filename in (
            "asset_analysis.md",
            "asset_analysis.json",
            "code_references.md",
            "code_references.json",
        ):
            self.assertTrue(
                os.path.isfile(os.path.join(self.output, filename)),
                "expected {0} to be written".format(filename),
            )

    def test_json_report_matches_the_fixture(self):
        self.run_cli(self.project, "--output", self.output, "--skip", "guid")

        payload = self.read_json("asset_analysis.json")

        self.assertEqual(10, payload["total_files"])
        self.assertEqual(fixtures.UNITY_VERSION, payload["editor_version"])

    def test_skip_flag_runs_nothing(self):
        result = self.run_cli(
            self.project, "--output", self.output, "--skip", "assets", "guid", "code"
        )

        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual([], os.listdir(self.output))
        self.assertIn("Complete! 0 analysis report(s)", result.stdout)

    def test_rejects_a_directory_without_assets(self):
        not_a_project = os.path.join(self.tmp.name, "NotAUnityProject")
        os.makedirs(not_a_project)

        result = self.run_cli(not_a_project, "--output", self.output)

        self.assertEqual(1, result.returncode)
        self.assertIn("No Assets/ folder found", result.stdout)


if __name__ == "__main__":
    unittest.main()
