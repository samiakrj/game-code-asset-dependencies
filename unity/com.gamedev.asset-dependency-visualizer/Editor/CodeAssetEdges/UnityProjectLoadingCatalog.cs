using System;
using System.Linq;
using UnityEditor;

namespace GameCodeAssetDependencies.Editor
{
    internal static class UnityProjectLoadingCatalog
    {
        internal static BuildSceneData[] ReadBuildScenes() => EditorBuildSettings.scenes.Where(scene => scene.enabled)
            .Select((scene, index) => new BuildSceneData { assetGuid = AssetDatabase.AssetPathToGUID(scene.path), path = scene.path, buildIndex = index })
            .Where(scene => !string.IsNullOrEmpty(scene.assetGuid)).ToArray();

        internal static AssetBundleData[] ReadAssetBundles() => AssetDatabase.GetAllAssetBundleNames().OrderBy(name => name, StringComparer.Ordinal)
            .SelectMany(name => AssetDatabase.GetAssetPathsFromAssetBundle(name).Where(path => !AssetDatabase.IsValidFolder(path))
                .Select(path => new AssetBundleData { bundleName = name, assetGuid = AssetDatabase.AssetPathToGUID(path), path = path,
                    loadableTypes = UnityAddressableAssetReader.ReadLoadableTypes(AssetDatabase.LoadAllAssetsAtPath(path)
                        .Where(asset => asset != null && !(asset is UnityEngine.Component)).Select(asset => asset.GetType())) }))
            .Where(asset => !string.IsNullOrEmpty(asset.assetGuid)).ToArray();

        [Serializable] internal sealed class BuildSceneData { public string assetGuid, path; public int buildIndex; }
        [Serializable] internal sealed class AssetBundleData { public string bundleName, assetGuid, path; public string[] loadableTypes; }
    }
}
