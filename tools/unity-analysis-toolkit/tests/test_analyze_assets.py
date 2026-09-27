"""Unit tests for scripts/analyze_assets.py."""

import os
import sys
import unittest

# Make `scripts.*` importable however the suite is launched (discover, pytest,
# or a plain `python tests/test_analyze_assets.py`), without needing an
# install step.
TOOLKIT_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, TOOLKIT_ROOT)

from scripts.analyze_assets import (  # noqa: E402  (import after sys.path fix)
    collect_data,
    get_category,
    read_project_version,
)

import fixtures  # noqa: E402  (sibling module, see sys.path note above)


class GetCategoryTests(unittest.TestCase):
    """The extension -> category mapping drives the whole report."""

    def test_known_extensions_map_to_their_category(self):
        expected = {
            ".cs": "Code",
            ".png": "Images",
            ".wav": "Audio",
            ".prefab": "Prefabs",
            ".unity": "Scenes",
            ".meta": "Meta",
        }

        for extension, category in expected.items():
            with self.subTest(extension=extension):
                self.assertEqual(category, get_category(extension))

    def test_lookup_is_case_insensitive(self):
        self.assertEqual("Images", get_category(".PNG"))
        self.assertEqual("Code", get_category(".CS"))

    def test_unknown_extension_falls_back_to_other(self):
        self.assertEqual("Other", get_category(".not-a-real-extension"))
        self.assertEqual("Other", get_category(""))


class ReadProjectVersionTests(unittest.TestCase):
    def setUp(self):
        self.tmp, self.project = fixtures.temporary_project()
        self.addCleanup(self.tmp.cleanup)

    def test_reads_the_editor_version(self):
        info = read_project_version(self.project)

        self.assertTrue(info["exists"])
        self.assertEqual(fixtures.UNITY_VERSION, info["editor_version"])

    def test_missing_version_file_reports_not_exists(self):
        bare = os.path.join(self.tmp.name, "NoProjectSettings")
        os.makedirs(bare)

        info = read_project_version(bare)

        self.assertEqual({"exists": False, "editor_version": ""}, info)


class CollectDataTests(unittest.TestCase):
    def setUp(self):
        self.tmp, self.project = fixtures.temporary_project()
        self.addCleanup(self.tmp.cleanup)
        self.data = collect_data(self.project)

    def test_reports_project_identity(self):
        self.assertIsNotNone(self.data)
        self.assertEqual("FixtureProject", self.data["project_name"])
        self.assertEqual(fixtures.UNITY_VERSION, self.data["editor_version"])

    def test_counts_every_file_including_meta(self):
        self.assertEqual(10, self.data["total_files"])
        self.assertEqual(5, self.data["extension_counts"][".meta"])
        self.assertEqual(1, self.data["extension_counts"][".cs"])

    def test_groups_extensions_into_categories(self):
        self.assertEqual(
            {
                "Meta": 5,
                "Audio": 1,
                "Code": 1,
                "Images": 1,
                "Prefabs": 1,
                "Scenes": 1,
            },
            self.data["category_counts"],
        )

    def test_detects_special_folders(self):
        # .meta files are excluded from the special-folder counts.
        self.assertEqual(
            {"exists": True, "file_count": 1},
            self.data["special_folders"]["Resources"],
        )
        self.assertEqual(
            {"exists": False, "file_count": 0},
            self.data["special_folders"]["StreamingAssets"],
        )
        self.assertEqual(["Resources"], self.data["resources_folders"])

    def test_lists_top_level_subdirectories_sorted(self):
        names = [entry["name"] for entry in self.data["top_level_subdirs"]]

        self.assertEqual(sorted(names), names)
        self.assertIn("Resources", names)

    def test_missing_assets_directory_returns_none(self):
        bare = fixtures.make_unity_project(self.tmp.name, name="NotUnity", with_assets=False)

        self.assertIsNone(collect_data(bare))


if __name__ == "__main__":
    unittest.main()
