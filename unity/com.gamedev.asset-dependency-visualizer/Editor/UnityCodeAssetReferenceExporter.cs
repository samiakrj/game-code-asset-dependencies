using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace GameCodeAssetDependencies.Editor
{
    /// <summary>Reads saved assets without saving scenes, prefabs, or serialized changes.</summary>
    public static class UnityCodeAssetReferenceExporter
    {
        public static void ExportReferenceData(string assetGraphPath)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Wait until the Editor is idle and out of Play mode before exporting.");
            var assetGraphBytes = File.ReadAllBytes(assetGraphPath);
            var assetScan = JsonUtility.FromJson<AssetInfoList>(Encoding.UTF8.GetString(assetGraphBytes).TrimStart('\ufeff'));
            if (assetScan == null || assetScan.items == null) throw new InvalidDataException("Expected the original asset scan with an items array.");
            var referenceData = new ReferenceData { projectRoot = Directory.GetParent(Application.dataPath).FullName };
            using (var hashAlgorithm = SHA256.Create())
                referenceData.assetGraphSha256 = BitConverter.ToString(hashAlgorithm.ComputeHash(assetGraphBytes)).Replace("-", "").ToLowerInvariant();
            var scanState = new ReferenceCollection();
            foreach (var asset in assetScan.items)
            {
                if (asset == null || string.IsNullOrEmpty(asset._guid) || string.IsNullOrEmpty(asset._path)
                    || !string.Equals(AssetDatabase.AssetPathToGUID(asset._path), asset._guid, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The asset scan does not match this Unity project. Regenerate the asset graph.");
                ScanAssetReferences(asset, scanState);
            }
            referenceData.assetTypes = scanState.AssetTypes.ToArray();
            referenceData.scriptReferences = DeduplicateAndSortRecords(scanState.ScriptReferences);
            referenceData.serializedReferences = DeduplicateAndSortRecords(scanState.SerializedReferences);
            referenceData.diagnostics = DeduplicateAndSortRecords(scanState.Diagnostics);
            WriteReferenceData(referenceData);
        }

        private static void ScanAssetReferences(AssetInfo asset, ReferenceCollection scanState)
        {
            try
            {
                var mainAssetType = AssetDatabase.GetMainAssetTypeAtPath(asset._path);
                var assetObjects = AssetDatabase.LoadAllAssetsAtPath(asset._path).Where(unityObject => unityObject != null).ToArray();
                scanState.AssetTypes.Add(new AssetTypesData { assetGuid = asset._guid, loadableTypes = CollectLoadableAssetTypes(mainAssetType, assetObjects) });
                ScanAssetContents(asset, assetObjects, scanState);
            }
            catch (Exception exception) when (!(exception is OperationCanceledException))
            {
                AddAssetDiagnostic(scanState, "AssetInspectionFailed", exception.GetType().Name + ": " + exception.Message, asset._guid);
            }
        }

        private static string[] CollectLoadableAssetTypes(Type mainAssetType, Object[] assetObjects)
        {
            var loadableTypes = new HashSet<string>(StringComparer.Ordinal);
            if (mainAssetType != null) AddLoadableTypes(mainAssetType, loadableTypes);
            foreach (var assetObject in assetObjects)
            {
                // Components inside prefabs are configuration objects, not individually loaded assets.
                if (assetObject is Component) continue;
                AddLoadableTypes(assetObject.GetType(), loadableTypes);
            }
            return loadableTypes.OrderBy(typeName => typeName, StringComparer.Ordinal).ToArray();
        }

        private static void ScanAssetContents(AssetInfo asset, Object[] assetObjects, ReferenceCollection scanState)
        {
            if (asset._path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
            {
                ScanSceneReferences(asset._path, asset._guid, scanState);
                return;
            }
            if (asset._path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                var prefabContents = PrefabUtility.LoadPrefabContents(asset._path);
                try { ScanHierarchyReferences(prefabContents, asset._guid, scanState); }
                finally { PrefabUtility.UnloadPrefabContents(prefabContents); }
                return;
            }
            foreach (var scriptableObject in assetObjects.OfType<ScriptableObject>())
            {
                if (EditorUtility.IsDirty(scriptableObject))
                {
                    AddAssetDiagnostic(scanState, "DirtyAssetSkipped", "Save this asset before exporting its serialized references.", asset._guid);
                    continue;
                }
                ScanObjectReferences(scriptableObject, asset._guid, GetAssetObjectPath(scriptableObject), scanState);
            }
        }

        private static void WriteReferenceData(ReferenceData referenceData)
        {
            var outputPath = Path.Combine(referenceData.projectRoot, "Library", "CodeGraphExtractor", "unity-code-asset-references.json");
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            var temporaryPath = outputPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporaryPath, JsonUtility.ToJson(referenceData, true));
                if (File.Exists(outputPath)) File.Replace(temporaryPath, outputPath, null);
                else File.Move(temporaryPath, outputPath);
            }
            finally { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
            Debug.Log("Unity code/asset reference data exported to " + outputPath);
        }

        private static void ScanSceneReferences(string scenePath, string sceneGuid, ReferenceCollection scanState)
        {
            var activeScene = SceneManager.GetActiveScene();
            var scene = SceneManager.GetSceneByPath(scenePath);
            var wasPresent = scene.IsValid();
            var wasLoaded = wasPresent && scene.isLoaded;
            if (wasLoaded && scene.isDirty)
            {
                AddAssetDiagnostic(scanState, "DirtySceneSkipped", "Save this scene before exporting its serialized references.", sceneGuid);
                return;
            }
            try
            {
                // Only scenes opened here are closed here; existing scene setup stays intact.
                if (!wasLoaded) scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                foreach (var rootObject in scene.GetRootGameObjects())
                    ScanHierarchyReferences(rootObject, sceneGuid, scanState);
            }
            finally
            {
                if (!wasLoaded && scene.IsValid() && scene.isLoaded) EditorSceneManager.CloseScene(scene, !wasPresent);
                if (activeScene.IsValid() && activeScene.isLoaded) SceneManager.SetActiveScene(activeScene);
            }
        }

        private static void ScanHierarchyReferences(GameObject rootObject, string ownerGuid, ReferenceCollection scanState)
        {
            foreach (var transform in rootObject.GetComponentsInChildren<Transform>(true))
                ScanComponentReferences(transform, ownerGuid, scanState);
        }

        private static void ScanComponentReferences(Transform transform, string ownerGuid, ReferenceCollection scanState)
        {
            var components = transform.GetComponents<Component>();
            for (var componentIndex = 0; componentIndex < components.Length; componentIndex++)
            {
                var component = components[componentIndex];
                if (component == null)
                {
                    AddAssetDiagnostic(scanState, "MissingScript", "Missing component at " + GetHierarchyPath(transform) + "#" + componentIndex, ownerGuid);
                    continue;
                }
                if (!(component is MonoBehaviour behaviour)) continue;
                var objectPath = GetHierarchyPath(transform) + "#" + componentIndex + ":" + component.GetType().FullName;
                ScanObjectReferences(behaviour, ownerGuid, objectPath, scanState);
            }
        }

        private static void ScanObjectReferences(Object unityObject, string ownerGuid,
            string objectPath, ReferenceCollection scanState)
        {
            var script = unityObject is MonoBehaviour behaviour ? MonoScript.FromMonoBehaviour(behaviour)
                : unityObject is ScriptableObject scriptableObject ? MonoScript.FromScriptableObject(scriptableObject) : null;
            AddScriptReference(ownerGuid, script, objectPath, scanState);
            using var serializedObject = new SerializedObject(unityObject);
            var serializedProperty = serializedObject.GetIterator();
            var enterChildren = true;
            while (serializedProperty.Next(enterChildren))
            {
                enterChildren = serializedProperty.propertyType != SerializedPropertyType.ObjectReference
                    && serializedProperty.propertyType != SerializedPropertyType.ManagedReference
                    && serializedProperty.propertyType != SerializedPropertyType.String;
                CollectSerializedPropertyReference(unityObject, serializedProperty, ownerGuid, objectPath, scanState);
            }
        }

        private static void CollectSerializedPropertyReference(Object unityObject, SerializedProperty serializedProperty,
            string ownerGuid, string objectPath, ReferenceCollection scanState)
        {
            if (serializedProperty.propertyType == SerializedPropertyType.ManagedReference)
            {
                AddAssetDiagnostic(scanState, "UnsupportedSerializedStructure", "Managed-reference graphs are not collected.", ownerGuid, serializedProperty.propertyPath);
                return;
            }
            if (serializedProperty.propertyType != SerializedPropertyType.ObjectReference || serializedProperty.propertyPath == "m_Script") return;
            var referencedObject = serializedProperty.objectReferenceValue;
            if (referencedObject == null)
            {
                if (serializedProperty.objectReferenceInstanceIDValue != 0)
                    AddAssetDiagnostic(scanState, "MissingSerializedObject", "A serialized object reference could not be resolved.", ownerGuid, serializedProperty.propertyPath);
                return;
            }
            // Local scene/prefab objects do not identify separate asset files.
            if (!EditorUtility.IsPersistent(referencedObject)
                || !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(referencedObject, out string targetGuid, out long _)
                || string.IsNullOrEmpty(targetGuid) || string.Equals(targetGuid, ownerGuid, StringComparison.OrdinalIgnoreCase)) return;
            if (string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(targetGuid)))
            {
                AddAssetDiagnostic(scanState, "BuiltinReferenceSkipped", "The reference does not have an exported asset file.", ownerGuid, serializedProperty.propertyPath);
                return;
            }
            var rootFieldName = serializedProperty.propertyPath.Split('.')[0];
            var declaringField = FindDeclaringField(unityObject.GetType(), rootFieldName);
            if (declaringField == null || !IsSupportedFieldProperty(declaringField, serializedProperty.propertyPath))
            {
                AddAssetDiagnostic(scanState, "UnsupportedSerializedStructure",
                    "Only object-reference fields and arrays/lists of object references are collected.", ownerGuid, serializedProperty.propertyPath);
                return;
            }
            var declaringType = GetGenericTypeDefinition(declaringField.DeclaringType);
            scanState.SerializedReferences.Add(new SerializedReferenceData
            {
                ownerGuid = ownerGuid, codeNodeId = CreateCodeNodeId(declaringType), fieldName = declaringField.Name,
                targetGuid = targetGuid.ToLowerInvariant(), objectPath = objectPath, propertyPath = serializedProperty.propertyPath
            });
        }

        private static void AddScriptReference(string ownerGuid, MonoScript script, string objectPath,
            ReferenceCollection scanState)
        {
            var scriptType = script == null ? null : script.GetClass();
            if (scriptType == null)
            {
                // Helper .cs files need not represent a component; required script dependencies do.
                AddAssetDiagnostic(scanState, "UnresolvedScript", "The referenced script has no loadable class: " + objectPath, ownerGuid);
                return;
            }
            var scriptPath = AssetDatabase.GetAssetPath(script);
            var scriptGuid = AssetDatabase.AssetPathToGUID(scriptPath);
            if (string.IsNullOrEmpty(scriptGuid))
            {
                AddAssetDiagnostic(scanState, "UnresolvedScript", "The script has no asset GUID: " + objectPath, ownerGuid);
                return;
            }
            if (!scriptPath.StartsWith("Assets/", StringComparison.Ordinal)
                && !scriptPath.StartsWith("Packages/", StringComparison.Ordinal))
            {
                AddAssetDiagnostic(scanState, "BuiltinReferenceSkipped", "The script belongs to Unity built-in resources: " + objectPath, ownerGuid);
                return;
            }
            scriptType = GetGenericTypeDefinition(scriptType);
            scanState.ScriptReferences.Add(new ScriptReferenceData
            {
                ownerGuid = ownerGuid, scriptPath = scriptPath,
                codeNodeId = CreateCodeNodeId(scriptType), objectPath = objectPath
            });
        }

        private static bool IsSupportedFieldProperty(FieldInfo declaringField, string propertyPath)
        {
            if (declaringField.IsStatic || declaringField.IsInitOnly || declaringField.IsNotSerialized) return false;
            if (!declaringField.IsPublic && !declaringField.IsDefined(typeof(SerializeField), true)) return false;
            if (typeof(Object).IsAssignableFrom(declaringField.FieldType)) return propertyPath == declaringField.Name;
            Type elementType = null;
            if (declaringField.FieldType.IsArray && declaringField.FieldType.GetArrayRank() == 1)
                elementType = declaringField.FieldType.GetElementType();
            else if (declaringField.FieldType.IsGenericType && declaringField.FieldType.GetGenericTypeDefinition() == typeof(List<>))
                elementType = declaringField.FieldType.GetGenericArguments()[0];
            var arrayElementPrefix = declaringField.Name + ".Array.data[";
            return elementType != null && typeof(Object).IsAssignableFrom(elementType)
                && propertyPath.StartsWith(arrayElementPrefix, StringComparison.Ordinal) && propertyPath.EndsWith("]", StringComparison.Ordinal)
                && int.TryParse(propertyPath.Substring(arrayElementPrefix.Length, propertyPath.Length - arrayElementPrefix.Length - 1), out var elementIndex)
                && elementIndex >= 0;
        }

        private static FieldInfo FindDeclaringField(Type objectType, string fieldName)
        {
            for (var currentType = objectType; currentType != null; currentType = currentType.BaseType)
            {
                var declaringField = currentType.GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (declaringField != null) return declaringField;
            }
            return null;
        }

        private static Type GetGenericTypeDefinition(Type objectType) => objectType.IsGenericType ? objectType.GetGenericTypeDefinition() : objectType;
        private static string CreateCodeNodeId(Type declaringType) =>
            "UnityAssembly:" + declaringType.Assembly.GetName().Name + "::T:" + declaringType.FullName.Replace('+', '.');

        private static void AddLoadableTypes(Type assetType, HashSet<string> loadableTypes)
        {
            for (var currentType = assetType; currentType != null && typeof(Object).IsAssignableFrom(currentType); currentType = currentType.BaseType)
            {
                var typeDefinition = GetGenericTypeDefinition(currentType);
                loadableTypes.Add(typeDefinition.Assembly.GetName().Name + "::" + typeDefinition.FullName);
            }
        }

        private static string GetHierarchyPath(Transform transform)
        {
            var hierarchyParts = new Stack<string>();
            for (var currentTransform = transform; currentTransform != null; currentTransform = currentTransform.parent)
                hierarchyParts.Push(currentTransform.name.Replace("/", "\\/") + "[" + currentTransform.GetSiblingIndex() + "]");
            return string.Join("/", hierarchyParts);
        }

        private static string GetAssetObjectPath(Object unityObject)
        {
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(unityObject, out string _, out long localId);
            return unityObject.GetType().FullName + ":" + unityObject.name + "#" + localId;
        }

        private static void AddAssetDiagnostic(ReferenceCollection scanState, string diagnosticCode, string diagnosticMessage,
            string assetGuid, string propertyPath = "") => scanState.Diagnostics.Add(new ReferenceDiagnosticData
            { code = diagnosticCode, message = diagnosticMessage, assetGuid = assetGuid, propertyPath = propertyPath });

        private static T[] DeduplicateAndSortRecords<T>(IEnumerable<T> records) => records
            .GroupBy(record => JsonUtility.ToJson(record), StringComparer.Ordinal)
            .OrderBy(recordGroup => recordGroup.Key, StringComparer.Ordinal).Select(recordGroup => recordGroup.First()).ToArray();

        private sealed class ReferenceCollection
        {
            internal readonly List<AssetTypesData> AssetTypes = new List<AssetTypesData>();
            internal readonly List<ScriptReferenceData> ScriptReferences = new List<ScriptReferenceData>();
            internal readonly List<SerializedReferenceData> SerializedReferences = new List<SerializedReferenceData>();
            internal readonly List<ReferenceDiagnosticData> Diagnostics = new List<ReferenceDiagnosticData>();
        }

        [Serializable] private sealed class ReferenceData
        {
            public int schemaVersion = 1;
            public string projectRoot;
            public string assetGraphSha256;
            public AssetTypesData[] assetTypes;
            public ScriptReferenceData[] scriptReferences;
            public SerializedReferenceData[] serializedReferences;
            public ReferenceDiagnosticData[] diagnostics;
        }
        [Serializable] private sealed class AssetTypesData
        {
            public string assetGuid;
            public string[] loadableTypes;
        }
        [Serializable] private sealed class ScriptReferenceData
        {
            public string ownerGuid;
            public string codeNodeId;
            public string scriptPath;
            public string objectPath;
        }
        [Serializable] private sealed class SerializedReferenceData
        {
            public string ownerGuid;
            public string codeNodeId;
            public string fieldName;
            public string targetGuid;
            public string objectPath;
            public string propertyPath;
        }
        [Serializable] private sealed class ReferenceDiagnosticData
        {
            public string code;
            public string message;
            public string assetGuid;
            public string propertyPath;
        }
    }
}
