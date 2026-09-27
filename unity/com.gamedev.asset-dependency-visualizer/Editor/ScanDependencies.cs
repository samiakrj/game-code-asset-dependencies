using System.IO;
using UnityEditor;
using UnityEngine;
namespace GameCodeAssetDependencies.Editor
{
    public class ScanDependencies
    {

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
            foreach (string guid in _filteredGuids)
            {
                if (string.IsNullOrEmpty(guid)) continue;
                string path = AssetDatabase.GUIDToAssetPath(guid);
                string name = Path.GetFileName(path);
                var assetType = AssetDatabase.GetMainAssetTypeAtPath(path);
                string fullType = assetType?.ToString() ?? "";
                int dotIndex = fullType.LastIndexOf('.');
                string type = dotIndex >= 0 ? fullType[(dotIndex + 1)..] : (fullType.Length > 0 ? fullType : "Unknown");
                string[] dependencies = AssetDatabase.GetDependencies(path, false);
                string[] cleanDependencies = new string[dependencies.Length];

                //get the guid for each dependency
                int filteredDepCount = 0;
                for (int i = 0; i < dependencies.Length; i++)
                {   
                    
                    string ext = Path.GetExtension(dependencies[i]);
                    if (string.IsNullOrEmpty(ext)) continue; // folder
                    if (ext == ".cs") continue;              // script
                    string depGuid = AssetDatabase.AssetPathToGUID(dependencies[i]);
                    cleanDependencies[filteredDepCount++] = depGuid;
                }
                string[] finalDeps = new string[filteredDepCount];
                System.Array.Copy(cleanDependencies, finalDeps, filteredDepCount);

                // Store info in _assetInfos
                _assetInfos[_scanned] = new AssetInfo
                {
                    _guid = guid,
                    _name = name,
                    _path = path,
                    _type = type,
                    _dependencies = finalDeps
                };
                _scanned++;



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
