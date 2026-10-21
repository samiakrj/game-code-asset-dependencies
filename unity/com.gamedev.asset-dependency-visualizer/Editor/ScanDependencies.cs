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
        /// <summary>Scans every non-script asset under Assets/ into the original asset-graph format.</summary>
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

        public static string[] FindScannableAssetGuids() => AssetDatabase.FindAssets("", new[] { "Assets" })
            .Where(assetGuid => IsScannableAssetPath(AssetDatabase.GUIDToAssetPath(assetGuid))).ToArray();

        // Folders are not assets, and scripts belong to the code graph. Folder names may contain dots.
        private static bool IsScannableAssetPath(string assetPath) => !string.IsNullOrEmpty(assetPath)
            && !AssetDatabase.IsValidFolder(assetPath) && !assetPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);

        public static AssetInfo ExtractAssetInfo(string assetGuid, ICollection<string> scannedGuids)
        {
            var assetPath = AssetDatabase.GUIDToAssetPath(assetGuid);
            var mainAssetType = AssetDatabase.GetMainAssetTypeAtPath(assetPath)?.ToString() ?? "";
            var namespaceSeparator = mainAssetType.LastIndexOf('.');
            var assetTypeName = namespaceSeparator >= 0 ? mainAssetType[(namespaceSeparator + 1)..]
                : (mainAssetType.Length > 0 ? mainAssetType : "Unknown");
            // Dependencies outside the scan (packages, built-in resources, scripts) would be dangling graph edges.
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
        private bool _running = false;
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
                _scanned = 0;
                _progress = 0f;
                _filteredGuids = ScanDependencies.FindScannableAssetGuids();
                _total = _filteredGuids.Length;
                _assetInfos = new AssetInfo[_total];
            }
            // Button
            if (GUILayout.Button("Start Scan") && _filteredGuids != null)
            {
                _running = true;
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

            if (GUILayout.Button("Save Scan") && _assetInfos != null && _savePath != "")
            {
                SaveScan();
            }

            EditorGUILayout.Space();

            // Progress bar  (rect, value 0-1, label)
            Rect barRect = GUILayoutUtility.GetRect(18, 18, GUILayout.ExpandWidth(true));
            EditorGUI.ProgressBar(barRect, _progress, $"{_scanned} / {_total}");
        }

        public void ScanAssets()
        {
            _scanned = 0;
            _progress = 0f;
            var scannedGuids = new HashSet<string>(_filteredGuids, StringComparer.OrdinalIgnoreCase);
            foreach (var assetGuid in _filteredGuids)
                _assetInfos[_scanned++] = ScanDependencies.ExtractAssetInfo(assetGuid, scannedGuids);
            _progress = 1f;
            _running = false;
        }

        public void SaveScan()
        {
            ScanDependencies.WriteAssetGraph(new AssetInfoList { items = _assetInfos }, Path.Combine(_savePath, _saveFileName + ".json"));
        }
    }
}
