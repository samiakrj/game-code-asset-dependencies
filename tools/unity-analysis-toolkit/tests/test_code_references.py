"""Checks for saved project evidence in the heuristic code report."""

import os
import shutil
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import fixtures
from scripts import code_references


class CodeReferenceTests(unittest.TestCase):
    def setUp(self):
        self.tmp, self.project = fixtures.temporary_project()
        self.addCleanup(self.tmp.cleanup)

    def test_saved_build_scenes_keep_configuration_order(self):
        path = os.path.join(self.project, "ProjectSettings", "EditorBuildSettings.asset")
        for newline in ("\n", "\r\n"):
            with self.subTest(newline=repr(newline)):
                fixtures.write_text(path, newline.join([
                    "%YAML 1.1", "EditorBuildSettings:", "  m_Scenes:",
                    "  - enabled: 1", "    path: Assets/Scenes/Z Main.unity",
                    "    guid: 123456", "  - enabled: 0",
                    "    path: Assets/Scenes/Disabled.unity", "    guid: 234567",
                    "    path: not-a-scene", "  m_configObjects: {}", "",
                ]))
                self.assertEqual(["Assets/Scenes/Z Main.unity", "Assets/Scenes/Disabled.unity"],
                                 code_references._parse_editor_build_settings(self.project))
        fixtures.write_text(path, "EditorBuildSettings:\n  m_Scenes: []\n  m_configObjects: {}\n")
        self.assertEqual([], code_references._parse_editor_build_settings(self.project))

    def test_resources_summary_matches_nested_asset_inventory(self):
        assets = os.path.join(self.project, "Assets")
        shutil.rmtree(os.path.join(assets, "Resources"))
        for directories in [[], ["Resources"], ["Gameplay/Resources"], ["Resources", "Gameplay/Resources"], ["ResourcesOld"]]:
            with self.subTest(directories=directories):
                for directory in directories:
                    fixtures.write_text(os.path.join(assets, directory, "Hero.prefab"), "prefab")
                _, lookup, _, resources = code_references._build_asset_lookup(assets, self.project)
                expected_count = len(set().union(*lookup.values())) if lookup else 0
                summary = code_references.detect_loading_systems(assets, self.project)["Resources/"]
                self.assertEqual(resources, summary)
                self.assertEqual("Used" if expected_count else "Not used", summary["status"])
                if expected_count:
                    self.assertEqual(f"{expected_count} assets", summary["details"])
                for directory in directories:
                    shutil.rmtree(os.path.join(assets, directory))
        os.makedirs(os.path.join(assets, "Empty/Resources"))
        self.assertEqual({"status": "Used", "details": "0 assets"},
                         code_references.detect_loading_systems(assets, self.project)["Resources/"])
