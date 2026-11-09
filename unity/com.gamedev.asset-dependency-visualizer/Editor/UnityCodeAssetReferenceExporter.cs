using System;
using System.Collections;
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
            var scanState = new ReferenceCollection(GetProjectAssemblyNames());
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
            referenceData.addressableAssets = UnityAddressableAssetReader.ReadAddressableAssets();
            referenceData.serializedValues = DeduplicateAndSortRecords(scanState.SerializedValues);
            referenceData.buildScenes = UnityProjectLoadingCatalog.ReadBuildScenes();
            referenceData.assetBundles = UnityProjectLoadingCatalog.ReadAssetBundles();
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

        // Source assemblies include registered packages; binary-only engine assemblies have no source nodes.
        private static HashSet<string> GetProjectAssemblyNames() => new HashSet<string>(
            UnityEditor.Compilation.CompilationPipeline.GetAssemblies(UnityEditor.Compilation.AssembliesType.Editor)
                .Where(assembly => assembly.sourceFiles.Length > 0)
                .Select(assembly => assembly.name), StringComparer.Ordinal);

        private static string[] CollectLoadableAssetTypes(Type mainAssetType, Object[] assetObjects)
        {
            var loadableTypes = new HashSet<string>(StringComparer.Ordinal);
            if (mainAssetType != null) AddLoadableTypes(mainAssetType, loadableTypes);
            foreach (var assetObject in assetObjects)
            {
                // Resources.Load<T> and LoadAssetAtPath<T> return components of the root GameObject only.
                if (assetObject is Component component && component.transform.parent != null) continue;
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
            // Engine-only objects have no source declaration in the project compilation.
            if (!scanState.IsProjectType(unityObject.GetType())) return;
            var script = unityObject is MonoBehaviour behaviour ? MonoScript.FromMonoBehaviour(behaviour)
                : unityObject is ScriptableObject scriptableObject ? MonoScript.FromScriptableObject(scriptableObject) : null;
            AddScriptReference(ownerGuid, script, objectPath, scanState);
            using var serializedObject = new SerializedObject(unityObject);
            var serializedProperty = serializedObject.GetIterator();
            var enterChildren = true;
            var managedReferences = new Dictionary<string, long>(StringComparer.Ordinal);
            while (serializedProperty.Next(enterChildren))
            {
                enterChildren = serializedProperty.propertyType != SerializedPropertyType.ObjectReference
                    && serializedProperty.propertyType != SerializedPropertyType.String;
                if (serializedProperty.propertyType == SerializedPropertyType.ManagedReference)
                {
                    var propertyPath = serializedProperty.propertyPath;
                    var referenceId = serializedProperty.managedReferenceId;
                    enterChildren = serializedProperty.managedReferenceValue != null && !managedReferences.Any(ancestor =>
                        propertyPath.StartsWith(ancestor.Key + ".", StringComparison.Ordinal) && ancestor.Value == referenceId);
                    managedReferences[propertyPath] = referenceId;
                }
                if (CollectSerializedKeyReference(unityObject, serializedProperty, ownerGuid, objectPath, scanState))
                {
                    enterChildren = false;
                    continue;
                }
                CollectSerializedPropertyReference(unityObject, serializedProperty, ownerGuid, objectPath, scanState);
            }
        }

        private static void CollectSerializedPropertyReference(Object unityObject, SerializedProperty serializedProperty,
            string ownerGuid, string objectPath, ReferenceCollection scanState)
        {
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
            var targetPath = AssetDatabase.GUIDToAssetPath(targetGuid);
            if (!targetPath.StartsWith("Assets/", StringComparison.Ordinal) && !targetPath.StartsWith("Packages/", StringComparison.Ordinal))
            {
                AddAssetDiagnostic(scanState, "BuiltinReferenceSkipped", "The reference does not have an exported asset file.", ownerGuid, serializedProperty.propertyPath);
                return;
            }
            var declaringField = ResolveSerializedField(unityObject, serializedProperty.propertyPath, out var isEngineProperty, out _);
            if (declaringField == null)
            {
                // Engine bookkeeping such as m_CorrespondingSourceObject has no C# field and is not a code reference.
                if (!isEngineProperty)
                    AddAssetDiagnostic(scanState, "UnsupportedSerializedStructure", "Only object-reference fields, one-dimensional arrays/lists, "
                        + "and members of [Serializable] classes or structs are collected.", ownerGuid, serializedProperty.propertyPath);
                return;
            }
            var declaringType = GetGenericTypeDefinition(declaringField.DeclaringType);
            // Engine-only base classes have no source declaration in the code graph.
            if (!scanState.IsProjectType(declaringType)) return;
            scanState.SerializedReferences.Add(new SerializedReferenceData
            {
                ownerGuid = ownerGuid, codeNodeId = CreateCodeNodeId(declaringType), fieldName = declaringField.Name,
                targetGuid = targetGuid.ToLowerInvariant(), objectPath = objectPath, propertyPath = serializedProperty.propertyPath
            });
        }

        private static bool CollectSerializedKeyReference(Object unityObject, SerializedProperty property,
            string ownerGuid, string objectPath, ReferenceCollection scanState)
        {
            if (property.propertyType != SerializedPropertyType.String && property.propertyType != SerializedPropertyType.Generic
                && property.propertyType != SerializedPropertyType.ObjectReference && property.propertyType != SerializedPropertyType.ManagedReference
                && property.propertyType != SerializedPropertyType.Integer && property.propertyType != SerializedPropertyType.Enum) return false;
            var field = ResolveSerializedField(unityObject, property.propertyPath, out _, out var fieldValue);
            if (field == null || !scanState.IsProjectType(field.DeclaringType)) return false;
            var valueType = property.propertyPath.EndsWith("]", StringComparison.Ordinal) ? GetCollectionElementType(field.FieldType) : field.FieldType;
            var isNullKey = fieldValue == null && UnityAddressableAssetReader.IsAddressableKeyType(valueType);
            var isAddressable = UnityAddressableAssetReader.TryReadAssetReferenceGuid(fieldValue, out var targetGuid, out var runtimeKey);
            var isLabel = UnityAddressableAssetReader.TryReadAssetLabel(fieldValue, out var label);
            var isLazyReference = !isAddressable && TryReadLazyReferenceGuid(fieldValue, out targetGuid);
            var isInteger = property.propertyType == SerializedPropertyType.Integer || property.propertyType == SerializedPropertyType.Enum;
            if (!isAddressable && !isLabel && !isLazyReference && !isNullKey && !isInteger && property.propertyType != SerializedPropertyType.String) return false;
            var kind = isNullKey ? "NullKey" : isAddressable ? "AssetReference" : isLabel ? "AssetLabelReference" : isLazyReference ? "LazyAssetReference" : isInteger ? "Integer" : "String";
            var rootField = FindDeclaringField(unityObject.GetType(), property.propertyPath.Split('.')[0]);
            scanState.SerializedValues.Add(new SerializedValueData
            {
                ownerGuid = ownerGuid, codeNodeId = CreateCodeNodeId(GetGenericTypeDefinition(rootField.DeclaringType)),
                propertyPath = property.propertyPath, value = isNullKey ? "" : isAddressable ? runtimeKey : isLabel ? label : isLazyReference ? targetGuid
                    : isInteger ? property.longValue.ToString(System.Globalization.CultureInfo.InvariantCulture) : property.stringValue,
                objectPath = objectPath, kind = kind
            });
            if (!string.IsNullOrEmpty(targetGuid))
                scanState.SerializedReferences.Add(new SerializedReferenceData
                {
                    ownerGuid = ownerGuid, codeNodeId = CreateCodeNodeId(GetGenericTypeDefinition(field.DeclaringType)),
                    fieldName = field.Name, targetGuid = targetGuid.ToLowerInvariant(), objectPath = objectPath,
                    propertyPath = property.propertyPath, kind = kind
                });
            return isAddressable || isLabel || isLazyReference || isNullKey;
        }

        private static bool TryReadLazyReferenceGuid(object fieldValue, out string assetGuid)
        {
            assetGuid = "";
            var valueType = fieldValue?.GetType();
            if (valueType == null || !valueType.IsGenericType
                || valueType.GetGenericTypeDefinition().FullName != "UnityEngine.LazyLoadReference`1") return false;
            var guidMethod = typeof(AssetDatabase).GetMethods(BindingFlags.Static | BindingFlags.Public)
                .Single(method => method.Name == "TryGetGUIDAndLocalFileIdentifier" && method.IsGenericMethodDefinition
                    && method.GetParameters().Length == 3 && method.GetParameters()[0].ParameterType.IsGenericType
                    && method.GetParameters()[0].ParameterType.GetGenericTypeDefinition() == valueType.GetGenericTypeDefinition()
                    && method.GetParameters()[2].ParameterType == typeof(long).MakeByRefType());
            var arguments = new object[] { fieldValue, null, 0L };
            if ((bool)guidMethod.MakeGenericMethod(valueType.GetGenericArguments()).Invoke(null, arguments)) assetGuid = (string)arguments[1];
            return true;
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
            if (string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(scriptPath)))
            {
                AddAssetDiagnostic(scanState, "UnresolvedScript", "The script has no asset GUID: " + objectPath, ownerGuid);
                return;
            }
            scriptType = GetGenericTypeDefinition(scriptType);
            scanState.ScriptReferences.Add(new ScriptReferenceData
            {
                ownerGuid = ownerGuid, scriptPath = scriptPath,
                codeNodeId = CreateCodeNodeId(scriptType), objectPath = objectPath
            });
        }

        /// <summary>
        /// Walks a property path such as "slots.Array.data[2].prefab" to the C# field declaring the referenced value.
        /// Returns null for unsupported shapes; isEngineProperty is true when the root property has no C# field.
        /// </summary>
        private static FieldInfo ResolveSerializedField(Object unityObject, string propertyPath, out bool isEngineProperty, out object fieldValue)
        {
            var pathSegments = propertyPath.Split('.');
            isEngineProperty = FindDeclaringField(unityObject.GetType(), pathSegments[0]) == null;
            var currentType = unityObject.GetType();
            fieldValue = unityObject;
            for (var segmentIndex = 0; segmentIndex < pathSegments.Length; segmentIndex++)
            {
                var serializedField = FindDeclaringField(currentType, pathSegments[segmentIndex]);
                if (serializedField == null || !IsSerializedField(serializedField)) return null;
                var valueType = serializedField.FieldType;
                fieldValue = fieldValue == null ? null : serializedField.GetValue(fieldValue);
                if (segmentIndex + 2 < pathSegments.Length && pathSegments[segmentIndex + 1] == "Array"
                    && IsArrayElementSegment(pathSegments[segmentIndex + 2]))
                {
                    valueType = GetCollectionElementType(serializedField.FieldType);
                    if (valueType == null) return null;
                    var elementIndex = int.Parse(pathSegments[segmentIndex + 2].Substring(5).TrimEnd(']'));
                    fieldValue = fieldValue is IList collection && elementIndex < collection.Count ? collection[elementIndex] : null;
                    segmentIndex += 2;
                }
                if (segmentIndex == pathSegments.Length - 1) return serializedField;
                currentType = fieldValue?.GetType() ?? valueType;
            }
            return null;
        }

        private static bool IsSerializedField(FieldInfo field) =>
            !field.IsStatic && !field.IsInitOnly && !field.IsNotSerialized
            && (field.IsPublic || field.IsDefined(typeof(SerializeField), true) || field.IsDefined(typeof(SerializeReference), true));

        private static bool IsArrayElementSegment(string pathSegment) =>
            pathSegment.StartsWith("data[", StringComparison.Ordinal) && pathSegment.EndsWith("]", StringComparison.Ordinal)
            && int.TryParse(pathSegment.Substring(5, pathSegment.Length - 6), out var elementIndex) && elementIndex >= 0;

        private static Type GetCollectionElementType(Type collectionType)
        {
            if (collectionType.IsArray) return collectionType.GetArrayRank() == 1 ? collectionType.GetElementType() : null;
            return collectionType.IsGenericType && collectionType.GetGenericTypeDefinition() == typeof(List<>)
                ? collectionType.GetGenericArguments()[0] : null;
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
                loadableTypes.Add(UnityAddressableAssetReader.GetLoadableTypeIdentity(currentType));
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
            private readonly HashSet<string> projectAssemblyNames;
            internal ReferenceCollection(HashSet<string> projectAssemblyNames) => this.projectAssemblyNames = projectAssemblyNames;
            internal bool IsProjectType(Type type) => projectAssemblyNames.Contains(type.Assembly.GetName().Name);
            internal readonly List<AssetTypesData> AssetTypes = new List<AssetTypesData>();
            internal readonly List<ScriptReferenceData> ScriptReferences = new List<ScriptReferenceData>();
            internal readonly List<SerializedReferenceData> SerializedReferences = new List<SerializedReferenceData>();
            internal readonly List<SerializedValueData> SerializedValues = new List<SerializedValueData>();
            internal readonly List<ReferenceDiagnosticData> Diagnostics = new List<ReferenceDiagnosticData>();
        }

        [Serializable] private sealed class ReferenceData
        {
            public int schemaVersion = 2;
            public string projectRoot;
            public string assetGraphSha256;
            public AssetTypesData[] assetTypes;
            public ScriptReferenceData[] scriptReferences;
            public SerializedReferenceData[] serializedReferences;
            public ReferenceDiagnosticData[] diagnostics;
            public UnityAddressableAssetReader.AddressableAssetData[] addressableAssets;
            public SerializedValueData[] serializedValues;
            public UnityProjectLoadingCatalog.BuildSceneData[] buildScenes;
            public UnityProjectLoadingCatalog.AssetBundleData[] assetBundles;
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
            public string kind = "SerializedField";
        }
        [Serializable] private sealed class SerializedValueData
        {
            public string ownerGuid;
            public string codeNodeId;
            public string propertyPath;
            public string value;
            public string objectPath;
            public string kind;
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
