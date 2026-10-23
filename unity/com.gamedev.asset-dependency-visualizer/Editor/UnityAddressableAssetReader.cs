using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace GameCodeAssetDependencies.Editor
{
    // Reflection keeps Addressables optional; projects without the package still use the same exporter assembly.
    internal static class UnityAddressableAssetReader
    {
        internal static AddressableAssetData[] ReadAddressableAssets()
        {
            var settings = ReadSavedSettings();
            if (settings == null) return Array.Empty<AddressableAssetData>();
            if (EditorUtility.IsDirty(settings)) throw new InvalidOperationException("Save Addressables settings before exporting references.");
            var collectAssets = settings.GetType().GetMethod("GetAllAssets");
            var entries = (IList)Activator.CreateInstance(collectAssets.GetParameters()[0].ParameterType);
            collectAssets.Invoke(settings, new object[] { entries, false, null, null });
            var validLabels = new HashSet<string>(((IEnumerable)settings.GetType().GetMethod("GetLabels").Invoke(settings, null)).Cast<string>(), StringComparer.Ordinal);
            return entries.Cast<object>().SelectMany(entry => ReadEntry(entry, validLabels))
                .OrderBy(entry => entry.assetGuid, StringComparer.Ordinal).ToArray();
        }

        private static ScriptableObject ReadSavedSettings()
        {
            // The package's Settings getter migrates legacy projects and saves assets. Read the stored config directly.
            if (EditorBuildSettings.TryGetConfigObject<ScriptableObject>("com.unity.addressableassets", out var config))
            {
                using var serializedConfig = new SerializedObject(config);
                var settingsGuid = serializedConfig.FindProperty("m_AddressableAssetSettingsGuid")?.stringValue;
                if (!string.IsNullOrEmpty(settingsGuid))
                    return AssetDatabase.LoadAssetAtPath<ScriptableObject>(AssetDatabase.GUIDToAssetPath(settingsGuid));
            }
            return EditorBuildSettings.TryGetConfigObject<ScriptableObject>("AddressableAssetSettings", out var legacySettings) ? legacySettings : null;
        }

        private static IEnumerable<AddressableAssetData> ReadEntry(object entry, HashSet<string> validLabels)
        {
            var assetGuid = (string)ReadProperty(entry, "guid");
            if (string.IsNullOrEmpty(assetGuid) || AssetDatabase.IsValidFolder(AssetDatabase.GUIDToAssetPath(assetGuid))) yield break;
            var group = ReadProperty(entry, "parentGroup");
            if (EditorUtility.IsDirty((UnityEngine.Object)group)) throw new InvalidOperationException("Save Addressables settings before exporting references.");
            var schemas = ((IEnumerable)ReadProperty(group, "Schemas")).Cast<object>();
            if (schemas.Any(schema => schema.GetType().FullName == "UnityEditor.AddressableAssets.Settings.GroupSchemas.PlayerDataGroupSchema")) yield break;
            var bundleSchema = schemas.SingleOrDefault(schema => schema.GetType().FullName == "UnityEditor.AddressableAssets.Settings.GroupSchemas.BundledAssetGroupSchema");
            if (bundleSchema == null) throw new NotSupportedException("Addressable groups require a supported content schema: " + ReadProperty(group, "Name"));
            if (!(bool)ReadProperty(bundleSchema, "IncludeInBuild")) yield break;
            var keys = new List<string>();
            if ((bool)ReadProperty(bundleSchema, "IncludeAddressInCatalog")) keys.Add((string)ReadProperty(entry, "address"));
            if ((bool)ReadProperty(bundleSchema, "IncludeGUIDInCatalog")) keys.Add(assetGuid);
            if ((bool)ReadProperty(bundleSchema, "IncludeLabelsInCatalog"))
                keys.AddRange(((IEnumerable)ReadProperty(entry, "labels")).Cast<string>().Where(validLabels.Contains));
            var assetPath = AssetDatabase.GUIDToAssetPath(assetGuid);
            var assetObjects = AssetDatabase.LoadAllAssetsAtPath(assetPath).Where(asset => asset != null && !(asset is Component)).ToArray();
            yield return new AddressableAssetData
            {
                assetGuid = assetGuid.ToLowerInvariant(), keys = keys.Distinct(StringComparer.Ordinal).OrderBy(key => key, StringComparer.Ordinal).ToArray(),
                loadableTypes = ReadLoadableTypes(assetObjects.Select(asset => asset.GetType()))
            };
            foreach (var subAsset in AssetDatabase.LoadAllAssetRepresentationsAtPath(assetPath).Where(asset => asset != null && !(asset is Component)))
            {
                var suffix = "[" + subAsset.name + "]";
                var subKeys = new List<string>();
                if ((bool)ReadProperty(bundleSchema, "IncludeAddressInCatalog")) subKeys.Add((string)ReadProperty(entry, "address") + suffix);
                if ((bool)ReadProperty(bundleSchema, "IncludeGUIDInCatalog")) subKeys.Add(assetGuid + suffix);
                yield return new AddressableAssetData { assetGuid = assetGuid.ToLowerInvariant(), keys = subKeys.ToArray(), loadableTypes = ReadLoadableTypes(new[] { subAsset.GetType() }) };
            }
        }

        internal static string[] ReadLoadableTypes(IEnumerable<Type> assetTypes)
        {
            var types = new HashSet<string>(StringComparer.Ordinal);
            foreach (var assetType in assetTypes)
            {
                for (var type = assetType; type != null; type = type.BaseType)
                    types.Add(GetLoadableTypeIdentity(type));
                foreach (var interfaceType in assetType.GetInterfaces()) types.Add(GetLoadableTypeIdentity(interfaceType));
            }
            return types.OrderBy(type => type, StringComparer.Ordinal).ToArray();
        }

        internal static string GetLoadableTypeIdentity(Type type)
        {
            if (type.IsArray) return GetLoadableTypeIdentity(type.GetElementType()) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
            var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
            var assemblyName = definition.Assembly.GetName().Name;
            if (assemblyName is "mscorlib" or "netstandard" or "System.Private.CoreLib" or "System.Runtime") assemblyName = "CoreLibrary";
            var name = assemblyName + "::" + definition.FullName;
            return !type.IsGenericType ? name : name + "<" + string.Join(",", type.GetGenericArguments().Select(GetLoadableTypeIdentity)) + ">";
        }

        internal static bool TryReadAssetReferenceGuid(object value, out string assetGuid, out string runtimeKey)
        {
            assetGuid = "";
            runtimeKey = "";
            for (var type = value?.GetType(); type != null; type = type.BaseType)
            {
                if (type.FullName != "UnityEngine.AddressableAssets.AssetReference" || type.Assembly.GetName().Name != "Unity.Addressables") continue;
                assetGuid = (string)type.GetProperty("AssetGUID").GetValue(value) ?? "";
                runtimeKey = type.GetProperty("RuntimeKey").GetValue(value)?.ToString() ?? "";
                return true;
            }
            return false;
        }

        internal static bool TryReadAssetLabel(object value, out string label)
        {
            label = "";
            if (value?.GetType().FullName != "UnityEngine.AddressableAssets.AssetLabelReference"
                || value.GetType().Assembly.GetName().Name != "Unity.Addressables") return false;
            label = value.GetType().GetProperty("labelString").GetValue(value) as string ?? "";
            return true;
        }

        internal static bool IsAddressableKeyType(Type type)
        {
            for (var current = type; current != null; current = current.BaseType)
                if (current.Assembly.GetName().Name == "Unity.Addressables" && (current.FullName == "UnityEngine.AddressableAssets.AssetReference"
                    || current.FullName == "UnityEngine.AddressableAssets.AssetLabelReference")) return true;
            return false;
        }

        private static object ReadProperty(object value, string name) => value.GetType().GetProperty(name).GetValue(value);

        [Serializable] internal sealed class AddressableAssetData
        {
            public string assetGuid;
            public string[] keys;
            public string[] loadableTypes;
        }
    }
}
