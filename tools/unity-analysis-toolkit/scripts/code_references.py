#!/usr/bin/env python3
"""
Unity Code Reference Analysis Module

Scans C# scripts for asset reference patterns to understand how code
connects to assets at runtime. Detects:

- [SerializeField] and public asset fields (Inspector bindings)
- Resources.Load / Resources.LoadAll calls (with path extraction)
- Instantiate calls (MonoBehaviour and ECS, separated)
- SceneManager.LoadScene / LoadSceneAsync calls
- EditorBuildSettings scene list
- AssetDatabase.LoadAssetAtPath (Editor-only references)
- Addressables.LoadAssetAsync / AssetBundle references
- Audio references (.clip=, PlayOneShot, AudioClip fields)
- Animation references (Animator.Play/SetTrigger, AnimationClip fields)
- Material/Shader manipulation (.material=, .SetTexture, Material fields)
- Component lookup (GetComponent, FindObjectOfType)
- Direct asset path strings resolved against actual project files
- Boundary node analysis (scripts/assets with most connections)

Outputs both markdown and JSON.

Usage as standalone:
    python code_references.py <path-to-unity-project> [output-dir]

Usage as module:
    from scripts.code_references import run_analysis
    report = run_analysis("/path/to/unity/project")
"""

import json
import os
import re
import sys
from collections import Counter, defaultdict
from datetime import datetime

SKIP_DIRS = {".git", ".vs", "Library", "Logs", "Obj", "obj", "bin", "Temp", "UserSettings"}

# Asset types that indicate Inspector-bound asset references
ASSET_FIELD_TYPES = {
    "GameObject", "Transform", "AudioClip", "AudioSource", "AudioMixer",
    "AudioMixerGroup", "Material", "Texture", "Texture2D", "Sprite",
    "Mesh", "AnimationClip", "RuntimeAnimatorController", "AnimatorOverrideController",
    "VisualTreeAsset", "StyleSheet", "Font", "TMP_FontAsset",
    "Shader", "ComputeShader", "RenderTexture", "PhysicMaterial",
    "ScriptableObject", "TextAsset", "VideoClip", "Cubemap",
    "SceneAsset", "AssetReference",
}

# Compiled patterns
RESOURCES_API_RE = re.compile(r"\bResources\s*\.\s*(Load|LoadAll|LoadAsync)\s*(?:<\s*(\w+)\s*>)?\s*\(")
INSTANTIATE_RE = re.compile(r"\b(?:GameObject\s*\.\s*)?Instantiate\s*(?:<\s*\w+\s*>)?\s*\(\s*(\w+)")
ECS_INSTANTIATE_RE = re.compile(
    r"(?:ecb|cmdBuffer|commandBuffer|state\.EntityManager)\s*\.\s*Instantiate\s*\(\s*(\w+)"
)
SCENE_LOAD_RE = re.compile(r"\bSceneManager\s*\.\s*(LoadScene(?:Async)?)\s*\(")
AUDIO_CLIP_ASSIGN_RE = re.compile(r"\.\s*clip\s*=")
PLAY_ONESHOT_RE = re.compile(r"\.\s*PlayOneShot\s*\(")
ANIMATOR_METHOD_RE = re.compile(
    r"(?:\bAnimator\b|\banimator\b|\b_animator\b|\bm_Animator\b)[^;\n]*"
    r"\.\s*(?:Play|SetTrigger|SetBool|SetFloat|SetInteger)\s*\(",
    re.IGNORECASE,
)
MATERIAL_ASSIGN_RE = re.compile(r"\.\s*(?:material|sharedMaterial)\s*=")
MATERIAL_SET_RE = re.compile(
    r"(?:\bMaterial\b|\bmaterial\b|\bm_Material\b|\bsharedMaterial\b)[^;\n]*"
    r"\.\s*Set(?:Texture|Float|Color|Vector|Int)\s*\(",
    re.IGNORECASE,
)
GETCOMPONENT_RE = re.compile(
    r"\b(GetComponent|TryGetComponent|GetComponentsInChildren|GetComponentInChildren"
    r"|FindObjectOfType|FindAnyObjectByType|FindFirstObjectByType)\s*[<(]"
)
ADDRESSABLES_RE = re.compile(r"\bAddressables\s*\.\s*(LoadAssetAsync|InstantiateAsync|LoadSceneAsync)\b")
ASSETBUNDLE_RE = re.compile(r"\bAssetBundle\s*\.\s*(Load(?:FromFile|FromMemory|FromStream))\b")
ASSETDB_RE = re.compile(r"\bAssetDatabase\s*\.\s*LoadAssetAtPath\s*<\s*(\w+)\s*>\s*\(")
STRING_LITERAL_RE = re.compile(r'"((?:\\.|[^"\\])*)"')
EDITOR_BUILD_SCENE_RE = re.compile(r"^[ \t]*path:[ \t]*(Assets/[^\n\r]+?\.unity)[ \t]*\r?$", re.MULTILINE)
FIELD_RE = re.compile(
    r"^\s*(public|private|protected|internal)\s+"
    r"(?:static\s+|readonly\s+|const\s+|virtual\s+|override\s+|new\s+|sealed\s+|volatile\s+)*"
    r"([A-Za-z_][A-Za-z0-9_<>,.\[\]?]*)\s+"
    r"([A-Za-z_][A-Za-z0-9_]*)\s*[;=]"
)


def _deterministic_walk(root, skip_dirs=None):
    """Walk directory tree in sorted order for reproducible output."""
    skip = set(skip_dirs or [])
    for current_root, dirs, files in os.walk(root):
        dirs[:] = sorted(d for d in dirs if d not in skip)
        files = sorted(files)
        yield current_root, dirs, files


def _read_file(path):
    try:
        with open(path, "r", encoding="utf-8", errors="ignore") as f:
            return f.read()
    except OSError:
        return ""


def _extract_string_literals(line):
    """Extract string literal values from a C# line."""
    return [m.group(1) for m in STRING_LITERAL_RE.finditer(line)]


def _type_tokens(type_name):
    """Extract identifier tokens from a type declaration."""
    return set(re.findall(r"[A-Za-z_][A-Za-z0-9_]*", type_name))


def _build_asset_lookup(assets_path, project_path):
    """Build lookup tables mapping normalized paths to actual asset files."""
    path_lookup = defaultdict(set)
    resources_lookup = defaultdict(set)
    scene_lookup = defaultdict(set)
    resources_found = False

    for root, _dirs, files in _deterministic_walk(assets_path):
        if "resources" in os.path.relpath(root, assets_path).replace("\\", "/").lower().split("/"):
            resources_found = True
        for filename in files:
            ext = os.path.splitext(filename)[1].lower()
            if ext in (".meta", ".cs"):
                continue

            full = os.path.join(root, filename)
            rel = os.path.relpath(full, project_path).replace("\\", "/")
            key = rel.lower().lstrip("./")
            no_ext = os.path.splitext(key)[0]

            path_lookup[key].add(rel)
            path_lookup[no_ext].add(rel)

            if key.startswith("assets/"):
                path_lookup[key[7:]].add(rel)
                path_lookup[no_ext[7:]].add(rel) if no_ext.startswith("assets/") else None

            # Resources-relative paths
            resources_marker = "/resources/"
            pos = key.find(resources_marker)
            if pos >= 0:
                res_rel = key[pos + len(resources_marker):]
                resources_lookup[res_rel].add(rel)
                resources_lookup[os.path.splitext(res_rel)[0]].add(rel)

            if ext == ".unity":
                scene_name = os.path.splitext(os.path.basename(filename))[0].lower()
                scene_lookup[scene_name].add(rel)

    resource_assets = set().union(*resources_lookup.values()) if resources_lookup else set()
    resources = {"status": "Used" if resources_found else "Not used",
                 "details": f"{len(resource_assets)} assets" if resources_found else "Directory not present"}
    return path_lookup, resources_lookup, scene_lookup, resources


def _parse_editor_build_settings(project_path):
    """Read saved scene paths in configuration order, including disabled scenes."""
    path = os.path.join(project_path, "ProjectSettings", "EditorBuildSettings.asset")
    scenes = []
    if not os.path.isfile(path):
        return scenes
    content = _read_file(path)
    for m in EDITOR_BUILD_SCENE_RE.finditer(content):
        scenes.append(m.group(1).replace("\\", "/"))
    return list(dict.fromkeys(scenes))


def detect_loading_systems(assets_path, project_path, resources=None):
    """Detect which asset loading systems the project uses."""
    systems = {}

    # Resources/
    systems["Resources/"] = resources if resources is not None else _build_asset_lookup(assets_path, project_path)[3]

    # StreamingAssets/
    streaming_path = os.path.join(assets_path, "StreamingAssets")
    if os.path.isdir(streaming_path):
        count = sum(1 for _, _, files in os.walk(streaming_path)
                    for f in files if not f.endswith(".meta"))
        systems["StreamingAssets/"] = {"status": "Used", "details": f"{count} assets"}
    else:
        systems["StreamingAssets/"] = {"status": "Not used", "details": "Directory not present"}

    # Addressables
    manifest = os.path.join(project_path, "Packages", "manifest.json")
    has_addressables = False
    if os.path.isfile(manifest):
        has_addressables = "com.unity.addressables" in _read_file(manifest)
    systems["Addressables"] = {
        "status": "Used" if has_addressables else "Not used",
        "details": "Package in manifest.json" if has_addressables else "Package not in manifest.json",
    }

    # AssetBundles
    has_bundles = False
    for root, dirs, files in _deterministic_walk(assets_path):
        for f in files:
            if f.endswith(".cs") and "AssetBundle" in _read_file(os.path.join(root, f)):
                content = _read_file(os.path.join(root, f))
                if re.search(r"AssetBundle\s*\.\s*(Load|Unload)", content):
                    has_bundles = True
                    break
        if has_bundles:
            break
    systems["AssetBundles"] = {
        "status": "Used" if has_bundles else "Not used",
        "details": "Direct API usage found" if has_bundles else "No direct usage found",
    }

    return systems


def analyze_scripts(project_path):
    """Scan all C# scripts and collect reference data.

    Returns a dict with all analysis results.
    """
    assets_path = os.path.join(project_path, "Assets")
    path_lookup, resources_lookup, scene_lookup, resources = _build_asset_lookup(assets_path, project_path)

    build_scenes = _parse_editor_build_settings(project_path)
    for scene_path in build_scenes:
        name = os.path.splitext(os.path.basename(scene_path))[0].lower()
        scene_lookup.setdefault(name, set()).add(scene_path)

    # Reference collectors
    serialize_fields = []
    public_fields = []
    resources_loads = []
    scene_loads = []
    mono_instantiates = []
    ecs_instantiates = []
    asset_db_loads = []
    addressables_refs = []
    audio_refs = []
    animation_refs = []
    material_refs = []
    component_lookups = []

    # Edge tracking for boundary nodes
    code_asset_edges = set()
    scripts_with_refs = set()
    total_scripts = 0

    for root, _dirs, files in _deterministic_walk(project_path, skip_dirs=SKIP_DIRS):
        for filename in files:
            if not filename.lower().endswith(".cs"):
                continue

            total_scripts += 1
            filepath = os.path.join(root, filename)
            rel_file = os.path.relpath(filepath, project_path).replace("\\", "/")
            content = _read_file(filepath)
            if not content:
                continue

            serialize_pending = False

            for line_num, line in enumerate(content.splitlines(), start=1):
                literals = _extract_string_literals(line)
                is_resources_call = bool(RESOURCES_API_RE.search(line))

                # --- String literal -> asset path resolution ---
                matched_assets = set()
                for literal in literals:
                    key = literal.strip().replace("\\", "/").lstrip("./").lower()
                    if not key:
                        continue
                    looks_path_like = "/" in key or key.startswith("assets/") or bool(os.path.splitext(key)[1])
                    if looks_path_like:
                        for asset in path_lookup.get(key, []):
                            matched_assets.add(asset)
                        for asset in path_lookup.get(os.path.splitext(key)[0], []):
                            matched_assets.add(asset)
                    if is_resources_call:
                        for asset in resources_lookup.get(key, []):
                            matched_assets.add(asset)
                        for asset in resources_lookup.get(os.path.splitext(key)[0], []):
                            matched_assets.add(asset)

                for asset in matched_assets:
                    code_asset_edges.add((rel_file, asset))

                # --- Resources.Load ---
                rm = RESOURCES_API_RE.search(line)
                if rm:
                    path_val = literals[0] if literals else "(variable)"
                    resources_loads.append({
                        "file": rel_file, "line": line_num,
                        "method": f"Resources.{rm.group(1)}",
                        "asset_type": rm.group(2) or "Object",
                        "path": path_val,
                        "resolved_assets": sorted(matched_assets),
                    })
                    scripts_with_refs.add(rel_file)

                # --- Scene loading ---
                sm = SCENE_LOAD_RE.search(line)
                if sm:
                    scene_assets = set()
                    for literal in literals:
                        skey = os.path.splitext(os.path.basename(literal))[0].lower()
                        for asset in scene_lookup.get(skey, []):
                            scene_assets.add(asset)
                    scene_loads.append({
                        "file": rel_file, "line": line_num,
                        "method": f"SceneManager.{sm.group(1)}",
                        "scene_name": literals[0] if literals else "(variable)",
                        "resolved_assets": sorted(scene_assets),
                    })
                    scripts_with_refs.add(rel_file)
                    for asset in scene_assets:
                        code_asset_edges.add((rel_file, asset))

                # --- MonoBehaviour Instantiate ---
                im = INSTANTIATE_RE.search(line)
                if im and not ECS_INSTANTIATE_RE.search(line):
                    mono_instantiates.append({
                        "file": rel_file, "line": line_num,
                        "target": im.group(1),
                    })
                    scripts_with_refs.add(rel_file)

                # --- ECS Instantiate ---
                em = ECS_INSTANTIATE_RE.search(line)
                if em:
                    ecs_instantiates.append({
                        "file": rel_file, "line": line_num,
                        "target": em.group(1),
                    })
                    scripts_with_refs.add(rel_file)

                # --- Audio ---
                if AUDIO_CLIP_ASSIGN_RE.search(line) or PLAY_ONESHOT_RE.search(line):
                    audio_refs.append({"file": rel_file, "line": line_num, "type": "runtime"})
                    scripts_with_refs.add(rel_file)

                # --- Animation ---
                if ANIMATOR_METHOD_RE.search(line):
                    animation_refs.append({"file": rel_file, "line": line_num, "type": "runtime"})
                    scripts_with_refs.add(rel_file)

                # --- Material/Shader ---
                if MATERIAL_ASSIGN_RE.search(line) or MATERIAL_SET_RE.search(line):
                    material_refs.append({"file": rel_file, "line": line_num, "type": "runtime"})
                    scripts_with_refs.add(rel_file)

                # --- Component lookup ---
                cm = GETCOMPONENT_RE.search(line)
                if cm:
                    component_lookups.append({
                        "file": rel_file, "line": line_num,
                        "method": cm.group(1),
                    })

                # --- Addressables ---
                am = ADDRESSABLES_RE.search(line)
                if am:
                    addressables_refs.append({
                        "file": rel_file, "line": line_num,
                        "method": f"Addressables.{am.group(1)}",
                        "path": literals[0] if literals else "(variable)",
                    })
                    scripts_with_refs.add(rel_file)

                # --- AssetBundle ---
                bm = ASSETBUNDLE_RE.search(line)
                if bm:
                    addressables_refs.append({
                        "file": rel_file, "line": line_num,
                        "method": f"AssetBundle.{bm.group(1)}",
                        "path": literals[0] if literals else "(variable)",
                    })
                    scripts_with_refs.add(rel_file)

                # --- AssetDatabase ---
                dm = ASSETDB_RE.search(line)
                if dm:
                    asset_db_loads.append({
                        "file": rel_file, "line": line_num,
                        "asset_type": dm.group(1),
                        "path": literals[0] if literals else "(variable)",
                    })
                    scripts_with_refs.add(rel_file)

                # --- Field declarations ---
                has_serialize_attr = "[SerializeField]" in line
                parsed = FIELD_RE.match(line.lstrip().lstrip("[SerializeField] ") if has_serialize_attr else line)
                # Try proper field parsing
                stripped = line
                if has_serialize_attr:
                    idx = line.find("]")
                    if idx >= 0:
                        stripped = line[idx + 1:]
                parsed = FIELD_RE.match(stripped.lstrip())

                if parsed:
                    visibility, field_type, field_name = parsed.group(1), parsed.group(2), parsed.group(3)
                    tokens = _type_tokens(field_type)
                    is_asset_type = bool(tokens & ASSET_FIELD_TYPES)

                    if is_asset_type and (visibility == "public" or has_serialize_attr or serialize_pending):
                        entry = {
                            "file": rel_file, "line": line_num,
                            "asset_type": field_type, "field_name": field_name,
                        }
                        if has_serialize_attr or serialize_pending:
                            serialize_fields.append(entry)
                        else:
                            public_fields.append(entry)
                        scripts_with_refs.add(rel_file)

                        # Also count domain-specific refs
                        if "AudioClip" in tokens:
                            audio_refs.append({"file": rel_file, "line": line_num, "type": "field"})
                        if tokens & {"AnimationClip", "RuntimeAnimatorController", "AnimatorOverrideController"}:
                            animation_refs.append({"file": rel_file, "line": line_num, "type": "field"})
                        if tokens & {"Material", "Shader"}:
                            material_refs.append({"file": rel_file, "line": line_num, "type": "field"})

                    serialize_pending = False
                else:
                    if has_serialize_attr:
                        serialize_pending = True
                    elif serialize_pending:
                        if line.strip() and not line.strip().startswith("["):
                            serialize_pending = False

    # Boundary nodes
    script_degrees = Counter()
    asset_degrees = Counter()
    for script, asset in code_asset_edges:
        script_degrees[script] += 1
        asset_degrees[asset] += 1

    return {
        "loading_systems": detect_loading_systems(assets_path, project_path, resources),
        "total_scripts": total_scripts,
        "scripts_with_refs": len(scripts_with_refs),
        "serialize_fields": serialize_fields,
        "public_fields": public_fields,
        "resources_loads": resources_loads,
        "scene_loads": scene_loads,
        "mono_instantiates": mono_instantiates,
        "ecs_instantiates": ecs_instantiates,
        "asset_db_loads": asset_db_loads,
        "addressables_refs": addressables_refs,
        "audio_refs": audio_refs,
        "animation_refs": animation_refs,
        "material_refs": material_refs,
        "component_lookups": component_lookups,
        "build_scenes": build_scenes,
        "code_asset_edges": sorted((s, a) for s, a in code_asset_edges),
        "boundary_scripts": [
            {"script": s, "connections": c}
            for s, c in sorted(script_degrees.items(), key=lambda item: (-item[1], item[0]))[:10]
        ],
        "boundary_assets": [
            {"asset": a, "connections": c}
            for a, c in sorted(asset_degrees.items(), key=lambda item: (-item[1], item[0]))[:10]
        ],
    }


def generate_report(project_path):
    """Generate markdown report and structured data.

    Returns:
        Tuple of (markdown_string, data_dict), or (None, None) if Assets/ not found.
    """
    assets_path = os.path.join(project_path, "Assets")
    if not os.path.isdir(assets_path):
        return None, None

    project_name = os.path.basename(os.path.abspath(project_path))
    analysis = analyze_scripts(project_path)
    loading_systems = analysis["loading_systems"]

    all_inspector = analysis["serialize_fields"] + analysis["public_fields"]

    # Build JSON data
    data = {
        "project_name": project_name,
        "project_path": os.path.abspath(project_path).replace("\\", "/"),
        "generated": datetime.now().strftime("%Y-%m-%d %H:%M:%S"),
        "total_scripts": analysis["total_scripts"],
        "scripts_with_refs": analysis["scripts_with_refs"],
        "loading_systems": loading_systems,
        "reference_counts": {
            "serialize_fields": len(analysis["serialize_fields"]),
            "public_fields": len(analysis["public_fields"]),
            "resources_loads": len(analysis["resources_loads"]),
            "scene_loads": len(analysis["scene_loads"]),
            "mono_instantiates": len(analysis["mono_instantiates"]),
            "ecs_instantiates": len(analysis["ecs_instantiates"]),
            "asset_db_loads": len(analysis["asset_db_loads"]),
            "addressables_refs": len(analysis["addressables_refs"]),
            "audio_refs": len(analysis["audio_refs"]),
            "animation_refs": len(analysis["animation_refs"]),
            "material_refs": len(analysis["material_refs"]),
            "component_lookups": len(analysis["component_lookups"]),
        },
        "build_scenes": analysis["build_scenes"],
        "boundary_scripts": analysis["boundary_scripts"],
        "boundary_assets": analysis["boundary_assets"],
        "code_asset_edges_count": len(analysis["code_asset_edges"]),
        "details": {
            "serialize_fields": analysis["serialize_fields"],
            "public_fields": analysis["public_fields"],
            "resources_loads": analysis["resources_loads"],
            "scene_loads": analysis["scene_loads"],
            "mono_instantiates": analysis["mono_instantiates"],
            "ecs_instantiates": analysis["ecs_instantiates"],
            "asset_db_loads": analysis["asset_db_loads"],
            "addressables_refs": analysis["addressables_refs"],
        },
    }

    # Build markdown
    lines = []
    lines.append(f"# Code Reference Analysis: {project_name}")
    lines.append(f"\n**Generated:** {data['generated']}")
    lines.append(f"**Project Path:** `{data['project_path']}`")
    lines.append(f"**C# scripts scanned:** {analysis['total_scripts']}")
    lines.append(f"**Scripts with asset references:** {analysis['scripts_with_refs']}")

    # --- Loading Systems ---
    lines.append("\n## Asset Loading Systems\n")
    lines.append("| System | Status | Details |")
    lines.append("|--------|--------|---------|")
    for system, info in loading_systems.items():
        lines.append(f"| {system} | {info['status']} | {info['details']} |")

    # --- Reference Summary ---
    lines.append("\n## Reference Summary\n")
    lines.append("| Reference Type | Count | Scripts |")
    lines.append("|----------------|------:|--------:|")

    ref_types = [
        ("[SerializeField] asset fields", analysis["serialize_fields"]),
        ("Public asset fields", analysis["public_fields"]),
        ("Resources.Load", analysis["resources_loads"]),
        ("SceneManager.LoadScene", analysis["scene_loads"]),
        ("Instantiate (MonoBehaviour)", analysis["mono_instantiates"]),
        ("Instantiate (ECS)", analysis["ecs_instantiates"]),
        ("AssetDatabase (Editor)", analysis["asset_db_loads"]),
        ("Addressables/AssetBundles", analysis["addressables_refs"]),
        ("Audio references", analysis["audio_refs"]),
        ("Animation references", analysis["animation_refs"]),
        ("Material/Shader references", analysis["material_refs"]),
        ("Component lookup", analysis["component_lookups"]),
    ]
    total_refs = 0
    for name, refs in ref_types:
        if refs:
            script_count = len(set(r["file"] for r in refs))
            lines.append(f"| {name} | {len(refs)} | {script_count} |")
            total_refs += len(refs)
    lines.append(f"| **Total** | **{total_refs}** | **{analysis['scripts_with_refs']}** |")

    # --- Inspector Fields ---
    if all_inspector:
        lines.append("\n## Inspector-Bound Asset Fields\n")
        by_type = defaultdict(list)
        for ref in all_inspector:
            tokens = _type_tokens(ref["asset_type"])
            matching = tokens & ASSET_FIELD_TYPES
            type_key = sorted(matching)[0] if matching else ref["asset_type"]
            by_type[type_key].append(ref)

        lines.append("| Asset Type | Count | Example Fields |")
        lines.append("|------------|------:|----------------|")
        for atype, refs in sorted(by_type.items(), key=lambda x: -len(x[1])):
            names = sorted(set(r["field_name"] for r in refs))
            examples = ", ".join(names[:4])
            if len(names) > 4:
                examples += ", ..."
            lines.append(f"| {atype} | {len(refs)} | `{examples}` |")

    # --- Resources.Load ---
    if analysis["resources_loads"]:
        lines.append("\n## Resources.Load Calls\n")
        lines.append("| Script | Method | Type | Path | Resolved |")
        lines.append("|--------|--------|------|------|----------|")
        for ref in analysis["resources_loads"]:
            script = ref["file"]
            if len(script) > 50:
                script = "..." + script[-47:]
            resolved = ", ".join(ref.get("resolved_assets", [])) or "-"
            if len(resolved) > 40:
                resolved = resolved[:37] + "..."
            lines.append(f"| {script} | {ref['method']} | {ref['asset_type']} | `{ref['path']}` | {resolved} |")

    # --- Scene Loading ---
    if analysis["scene_loads"] or analysis["build_scenes"]:
        lines.append("\n## Scene Loading\n")
        if analysis["scene_loads"]:
            lines.append("| Script | Method | Scene Name |")
            lines.append("|--------|--------|------------|")
            for ref in analysis["scene_loads"]:
                script = ref["file"]
                if len(script) > 55:
                    script = "..." + script[-52:]
                lines.append(f"| {script} | {ref['method']} | `{ref['scene_name']}` |")

        if analysis["build_scenes"]:
            lines.append("\n### EditorBuildSettings Scenes (including disabled entries)\n")
            for scene in analysis["build_scenes"]:
                lines.append(f"- `{scene}`")

    # --- Instantiate ---
    all_instantiates = (
        [dict(r, type="MonoBehaviour") for r in analysis["mono_instantiates"]] +
        [dict(r, type="ECS") for r in analysis["ecs_instantiates"]]
    )
    if all_instantiates:
        lines.append("\n## Instantiate Calls\n")
        lines.append("| Script | Type | Target Variable |")
        lines.append("|--------|------|-----------------|")
        for ref in all_instantiates:
            script = ref["file"]
            if len(script) > 55:
                script = "..." + script[-52:]
            lines.append(f"| {script} | {ref['type']} | `{ref['target']}` |")

    # --- AssetDatabase ---
    if analysis["asset_db_loads"]:
        lines.append("\n## AssetDatabase References (Editor-Only)\n")
        lines.append("| Script | Type | Path |")
        lines.append("|--------|------|------|")
        for ref in analysis["asset_db_loads"]:
            script = ref["file"]
            if len(script) > 50:
                script = "..." + script[-47:]
            path = ref["path"]
            if len(path) > 60:
                path = "..." + path[-57:]
            lines.append(f"| {script} | {ref['asset_type']} | `{path}` |")

    # --- Boundary Nodes ---
    if analysis["boundary_scripts"] or analysis["boundary_assets"]:
        lines.append("\n## Boundary Nodes (Most Connected)\n")

        if analysis["boundary_scripts"]:
            lines.append("### Scripts with most asset connections\n")
            lines.append("| Script | Connections |")
            lines.append("|--------|------------:|")
            for node in analysis["boundary_scripts"][:5]:
                lines.append(f"| {node['script']} | {node['connections']} |")

        if analysis["boundary_assets"]:
            lines.append("\n### Assets referenced by most scripts\n")
            lines.append("| Asset | Connections |")
            lines.append("|-------|------------:|")
            for node in analysis["boundary_assets"][:5]:
                lines.append(f"| {node['asset']} | {node['connections']} |")

    # --- Dependency Patterns ---
    lines.append("\n## Dependency Patterns\n")

    inspector_count = len(all_inspector)
    pattern_num = 0
    if inspector_count > 0:
        pattern_num += 1
        script_count = len(set(r["file"] for r in all_inspector))
        lines.append(
            f"{pattern_num}. **Inspector-Based Asset Binding (dominant)** -- "
            f"{inspector_count} fields across {script_count} scripts. "
            f"Assets assigned via [SerializeField] or public fields."
        )
    if analysis["resources_loads"]:
        pattern_num += 1
        lines.append(
            f"{pattern_num}. **Resources.Load** -- "
            f"{len(analysis['resources_loads'])} calls. String-based paths."
        )
    if analysis["ecs_instantiates"]:
        pattern_num += 1
        lines.append(
            f"{pattern_num}. **ECS Entity Instantiation** -- "
            f"{len(analysis['ecs_instantiates'])} calls."
        )
    if analysis["mono_instantiates"]:
        pattern_num += 1
        lines.append(
            f"{pattern_num}. **MonoBehaviour Instantiate** -- "
            f"{len(analysis['mono_instantiates'])} calls."
        )
    if analysis["audio_refs"]:
        pattern_num += 1
        lines.append(
            f"{pattern_num}. **Audio references** -- "
            f"{len(analysis['audio_refs'])} refs (clip assignments, PlayOneShot, AudioClip fields)."
        )
    if analysis["material_refs"]:
        pattern_num += 1
        lines.append(
            f"{pattern_num}. **Material/Shader manipulation** -- "
            f"{len(analysis['material_refs'])} refs."
        )
    if analysis["asset_db_loads"]:
        pattern_num += 1
        lines.append(
            f"{pattern_num}. **AssetDatabase (Editor-only)** -- "
            f"{len(analysis['asset_db_loads'])} calls."
        )

    # --- Extraction difficulty ---
    lines.append("\n## Extraction Difficulty\n")
    easy = []
    challenging = []

    if inspector_count > 0:
        easy.append("SerializeField refs are explicit in YAML; GUID-to-filepath mapping via .meta is straightforward")
    if not analysis["addressables_refs"]:
        easy.append("No Addressables or AssetBundles to trace")

    if analysis["resources_loads"]:
        var_count = sum(1 for r in analysis["resources_loads"] if r["path"] == "(variable)")
        if var_count:
            challenging.append(f"Resources.Load with variable paths ({var_count} calls) -- cannot resolve statically")
        literal_count = len(analysis["resources_loads"]) - var_count
        if literal_count:
            challenging.append(f"Resources.Load with string paths ({literal_count} calls)")
    if analysis["asset_db_loads"]:
        challenging.append(f"AssetDatabase refs are Editor-only and won't exist in builds")

    if easy:
        lines.append("**Easy:**")
        for e in easy:
            lines.append(f"- {e}")
    if challenging:
        lines.append("\n**Challenging:**")
        for c in challenging:
            lines.append(f"- {c}")

    lines.append("\n---\n*Report generated by Unity Analysis Toolkit*")
    return "\n".join(lines), data


def run_analysis(project_path, output_dir=None):
    """Run code reference analysis and optionally write to files.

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
        md_path = os.path.join(output_dir, "code_references.md")
        json_path = os.path.join(output_dir, "code_references.json")
        with open(md_path, "w", encoding="utf-8") as f:
            f.write(report)
        with open(json_path, "w", encoding="utf-8") as f:
            json.dump(data, f, indent=2)
            f.write("\n")
        print(f"\nReports saved to: {md_path}, {json_path}")

    return report


if __name__ == "__main__":
    if len(sys.argv) < 2:
        print("Usage: python code_references.py <path-to-unity-project> [output-dir]")
        print("\nArguments:")
        print("  path-to-unity-project  Root of the Unity project (contains Assets/)")
        print("  output-dir             Optional directory for the markdown report")
        sys.exit(1)

    project = sys.argv[1]
    output = sys.argv[2] if len(sys.argv) > 2 else None
    run_analysis(project, output)
    sys.exit(0 if os.path.isdir(os.path.join(project, "Assets")) else 1)
