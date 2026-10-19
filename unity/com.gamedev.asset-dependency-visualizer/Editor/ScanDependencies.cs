using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
namespace GameCodeAssetDependencies.Editor
{
    public class ScanDependencies
    {
        public static AssetInfo ExtractAssetInfo(string assetGuid)
        {
            var assetPath = AssetDatabase.GUIDToAssetPath(assetGuid);
            var mainAssetType = AssetDatabase.GetMainAssetTypeAtPath(assetPath)?.ToString() ?? "";
            var namespaceSeparator = mainAssetType.LastIndexOf('.');
            var assetTypeName = namespaceSeparator >= 0 ? mainAssetType[(namespaceSeparator + 1)..]
                : (mainAssetType.Length > 0 ? mainAssetType : "Unknown");
            var dependencyGuids = AssetDatabase.GetDependencies(assetPath, false)
                .Where(dependencyPath => !string.IsNullOrEmpty(Path.GetExtension(dependencyPath)) && Path.GetExtension(dependencyPath) != ".cs")
                .Select(AssetDatabase.AssetPathToGUID).ToArray();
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
                _total = 0;
                _scanned = 0;
                _filteredGuids = null;
                _assetInfos = null;
                _progress = 0f;
                string[] guids = AssetDatabase.FindAssets("", new[] { "Assets" });
                string[] filteredGuids = new string[guids.Length];
                
                
                int filteredCount = 0;
                foreach (string guid in guids)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    string ext = Path.GetExtension(path);
                    if (string.IsNullOrEmpty(ext)) continue; // folder
                    if (ext == ".cs") continue;              // script
                    filteredGuids[filteredCount++] = guid;
                }
                string[] finalGuids = new string[filteredCount];
                System.Array.Copy(filteredGuids, finalGuids, filteredCount);
                _total = filteredCount;
                _filteredGuids = finalGuids;
                _assetInfos = new AssetInfo[_total];
            }
            // Button
            if (GUILayout.Button("Start Scan"))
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

            if (GUILayout.Button("Save Scan"))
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
            foreach (var assetGuid in _filteredGuids)
            {
                if (string.IsNullOrEmpty(assetGuid)) continue;
                _assetInfos[_scanned++] = ScanDependencies.ExtractAssetInfo(assetGuid);
            }
            _running = false;
        }

        public void SaveScan()
        {
            string json = JsonUtility.ToJson(new AssetInfoList { items = _assetInfos }, true);
            File.WriteAllText(Path.Combine(_savePath, _saveFileName + ".json"), json);
            Debug.Log($"Saved to {_savePath}/{_saveFileName}.json");
        }
    }
}
