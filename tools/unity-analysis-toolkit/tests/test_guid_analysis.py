"""GUID report classifications use only this test's project and package files."""

import os
import sys
import unittest
from unittest.mock import patch

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import fixtures
from scripts import guid_analysis


class GuidReportTests(unittest.TestCase):
    def test_row_sources_agree_with_summary(self):
        tmp, project = fixtures.temporary_project()
        self.addCleanup(tmp.cleanup)
        project_guid = fixtures.FIXTURE_GUIDS["Scripts/PlayerController.cs"]
        package_guid = "a" * 32
        unresolved = ["b" * 32, "c" * 32]
        fixtures.write_text(os.path.join(project, "Packages", "com.test", "PackageScript.cs.meta"),
                            "guid: " + package_guid + "\n")
        fixtures.write_text(os.path.join(project, "Assets", "References.prefab"), "\n".join(
            "m_Script: {fileID: 11500000, guid: " + guid + ", type: 3}"
            for guid in [project_guid, package_guid, *unresolved]))
        with patch.object(guid_analysis, "_get_unity_global_cache_paths", return_value=[]):
            _, data = guid_analysis.generate_report(project)
        sources = {row["guid"]: row["source"] for row in data["results"]}
        self.assertEqual({project_guid: "project", package_guid: "package",
                          **{guid: "unresolved" for guid in unresolved}}, sources)
        for source, key in [("project", "project_refs"), ("package", "package_refs"), ("unresolved", "unresolved_refs")]:
            self.assertEqual(sum(value == source for value in sources.values()), data["summary"][key])
