"""Builders for throwaway Unity projects used by the toolkit's tests.

The toolkit is stdlib-only, and so are its tests: everything here uses
``tempfile`` and ``unittest`` so the suite runs anywhere Python 3 runs, with
nothing to install.
"""

import os
import tempfile

#: Editor version written into the fixture's ProjectVersion.txt.
UNITY_VERSION = "2021.3.0f1"

#: Assets placed in the fixture project: {relative path under Assets/: content}.
#: Five assets plus five .meta files means ``total_files == 10`` in
#: ``analyze_assets.collect_data``.
FIXTURE_ASSETS = {
    "Scenes/Main.unity": "%YAML 1.1\n--- !u!29 &1\nOcclusionCullingSettings:\n",
    "Scripts/PlayerController.cs": (
        "using UnityEngine;\n"
        "\n"
        "public class PlayerController : MonoBehaviour\n"
        "{\n"
        "    [SerializeField] private GameObject enemyPrefab;\n"
        "    private AudioClip music;\n"
        "\n"
        "    private void Start()\n"
        "    {\n"
        "        music = Resources.Load<AudioClip>(\"Music/theme\");\n"
        "    }\n"
        "}\n"
    ),
    "Resources/Music/theme.wav": "RIFF....WAVEfmt ",
    "Prefabs/Enemy.prefab": "%YAML 1.1\n--- !u!1 &1000\nGameObject:\n",
    "Textures/hero.png": "\x89PNG\r\n\x1a\n",
}

#: Deterministic 32-hex-char GUIDs, one per fixture asset.
FIXTURE_GUIDS = {
    "Scenes/Main.unity": "0f1e2d3c4b5a69788796a5b4c3d2e1f0",
    "Scripts/PlayerController.cs": "1a2b3c4d5e6f70819273a4b5c6d7e8f9",
    "Resources/Music/theme.wav": "2b3c4d5e6f7081928374a5b6c7d8e9f0",
    "Prefabs/Enemy.prefab": "3c4d5e6f708192837564a5b6c7d8e9f0",
    "Textures/hero.png": "4d5e6f70819283746555a6b7c8d9e0f1",
}


def write_text(path, content):
    """Write ``content`` to ``path``, creating parent directories as needed."""
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as handle:
        handle.write(content)


def make_unity_project(root, name="FixtureProject", version=UNITY_VERSION, with_assets=True):
    """Create a minimal but realistic Unity project under ``root``.

    Args:
        root: Existing directory to create the project in.
        name: Project folder name.
        version: Value for ``m_EditorVersion`` in ProjectVersion.txt.
        with_assets: When False, create only ProjectSettings (used to test the
            "not a Unity project" error paths).

    Returns:
        Absolute path to the project root.
    """
    project = os.path.join(root, name)
    write_text(
        os.path.join(project, "ProjectSettings", "ProjectVersion.txt"),
        "m_EditorVersion: {0}\n".format(version),
    )

    if not with_assets:
        return project

    assets = os.path.join(project, "Assets")
    for relative_path, content in FIXTURE_ASSETS.items():
        write_text(os.path.join(assets, relative_path), content)
        write_text(
            os.path.join(assets, relative_path + ".meta"),
            "fileFormatVersion: 2\nguid: {0}\n".format(FIXTURE_GUIDS[relative_path]),
        )

    return project


def temporary_project(**kwargs):
    """Create a Unity project inside a TemporaryDirectory.

    Returns:
        Tuple of ``(temporary_directory, project_path)``. The caller owns the
        temporary directory and must call ``cleanup()`` on it (in a test, use
        ``self.addCleanup(tmp.cleanup)``).
    """
    tmp = tempfile.TemporaryDirectory(prefix="unity-analysis-toolkit-")
    return tmp, make_unity_project(tmp.name, **kwargs)
