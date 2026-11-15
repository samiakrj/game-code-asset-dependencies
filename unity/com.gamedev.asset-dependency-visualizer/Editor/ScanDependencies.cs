using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace GameCodeAssetDependencies.Editor
{
    public class ScanDependencies
    {
        /// <summary>Scans imported assets and scripts from Assets/ and registered packages into the original format.</summary>
        public static AssetInfoList ScanProjectAssets()
        {
            var assetGuids = FindScannableAssetGuids();
            var scannedGuids = new HashSet<string>(assetGuids, StringComparer.OrdinalIgnoreCase);
            return new AssetInfoList { items = assetGuids.Select(assetGuid => ExtractAssetInfo(assetGuid, scannedGuids)).ToArray() };
        }

        public static void WriteAssetGraph(AssetInfoList assetGraph, string outputPath)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath)));
            File.WriteAllText(outputPath, JsonUtility.ToJson(assetGraph, true));
            Debug.Log("Asset graph exported to " + outputPath);
        }

        public static string[] FindScannableAssetGuids() => AssetDatabase.GetAllAssetPaths()
            .Where(IsScannableAssetPath).Select(AssetDatabase.AssetPathToGUID).Where(guid => !string.IsNullOrEmpty(guid))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(guid => guid, StringComparer.Ordinal).ToArray();

        // Directories are containers, not imported asset files.
        private static bool IsScannableAssetPath(string assetPath) => !string.IsNullOrEmpty(assetPath)
            && (assetPath.StartsWith("Assets/", StringComparison.Ordinal) || assetPath.StartsWith("Packages/", StringComparison.Ordinal))
            && !AssetDatabase.IsValidFolder(assetPath);

        public static AssetInfo ExtractAssetInfo(string assetGuid, ICollection<string> scannedGuids)
        {
            var assetPath = AssetDatabase.GUIDToAssetPath(assetGuid);
            var mainAssetType = AssetDatabase.GetMainAssetTypeAtPath(assetPath)?.ToString() ?? "";
            var namespaceSeparator = mainAssetType.LastIndexOf('.');
            var assetTypeName = namespaceSeparator >= 0 ? mainAssetType[(namespaceSeparator + 1)..]
                : (mainAssetType.Length > 0 ? mainAssetType : "Unknown");
            // Built-in resources without imported files would be dangling graph edges.
            var dependencyGuids = AssetDatabase.GetDependencies(assetPath, false)
                .Select(AssetDatabase.AssetPathToGUID).Where(scannedGuids.Contains).ToArray();
            return new AssetInfo
            {
                _guid = assetGuid, _name = Path.GetFileName(assetPath), _path = assetPath,
                _type = assetTypeName, _dependencies = dependencyGuids
            };
        }
    }

    [System.Serializable]
    public class AssetInfo
    {
        public string _guid;
        public string _name;
        public string _path;
        public string _type;
        public string[] _dependencies;
    }

    [System.Serializable]
    public class AssetInfoList
    {
        public AssetInfo[] items;
    }

    public class ScanDependenciesMenu : EditorWindow
    {
        private float _progress = 0f;      // 0.0 to 1.0
        private int _scanned = 0;
        private int _total = 0;
        private string[] _filteredGuids;
        private AssetInfo[] _assetInfos;
        private string _saveFileName = "scan_output";
        private string _savePath = "";

        [MenuItem("Window/Scan Asset Dependencies")]
        public static void ShowWindow()
        {
            GetWindow<ScanDependenciesMenu>("Scan Asset Dependencies");

        }

        public void OnGUI()
        {

            if (GUILayout.Button("Get Total Assets"))
            {
                CountAssets();
            }
            // Button
            if (GUILayout.Button("Start Scan") && _filteredGuids != null)
            {
                ScanAssets();
            }



            EditorGUILayout.Space();

            _saveFileName = EditorGUILayout.TextField("File Name", _saveFileName);

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Save Path", _savePath == "" ? "None" : _savePath);
            if (GUILayout.Button("Choose Path", GUILayout.Width(100)))
            {
                _savePath = EditorUtility.OpenFolderPanel("Choose Save Folder", "", "");
            }
            EditorGUILayout.EndHorizontal();

            using (new EditorGUI.DisabledScope(_assetInfos == null || string.IsNullOrWhiteSpace(_savePath)))
            {
                if (GUILayout.Button("Save Scan")) SaveScan();
            }

            EditorGUILayout.Space();

            // Progress bar  (rect, value 0-1, label)
            Rect barRect = GUILayoutUtility.GetRect(18, 18, GUILayout.ExpandWidth(true));
            EditorGUI.ProgressBar(barRect, _progress, $"{_scanned} / {_total}");
        }

        public void CountAssets()
        {
            _assetInfos = null;
            _filteredGuids = null;
            _scanned = 0;
            _progress = 0f;
            _filteredGuids = ScanDependencies.FindScannableAssetGuids();
            _total = _filteredGuids.Length;
        }

        public void ScanAssets()
        {
            _assetInfos = null;
            _scanned = 0;
            _progress = 0f;
            if (_filteredGuids == null) throw new InvalidOperationException("Get Total Assets before scanning.");
            var assetInfos = new AssetInfo[_filteredGuids.Length];
            var scannedGuids = new HashSet<string>(_filteredGuids, StringComparer.OrdinalIgnoreCase);
            foreach (var assetGuid in _filteredGuids)
                assetInfos[_scanned++] = ScanDependencies.ExtractAssetInfo(assetGuid, scannedGuids);
            _assetInfos = assetInfos;
            _progress = 1f;
        }

        public void SaveScan()
        {
            if (_assetInfos == null || string.IsNullOrWhiteSpace(_savePath))
                throw new InvalidOperationException("Complete a scan and choose an output folder before saving.");
            ScanDependencies.WriteAssetGraph(new AssetInfoList { items = _assetInfos }, Path.Combine(_savePath, _saveFileName + ".json"));
        }
    }
}
