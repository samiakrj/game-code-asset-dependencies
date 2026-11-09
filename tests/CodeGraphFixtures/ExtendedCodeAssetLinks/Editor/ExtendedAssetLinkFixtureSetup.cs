using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using GameCodeAssetDependencies.Editor;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEngine;
using UnityEngine.AddressableAssets;
using Object = UnityEngine.Object;

public static class ExtendedAssetLinkFixtureSetup
{
    private const string DataPath = "Assets/ExtendedCodeAssetLinks/Data";

    public static void CreateAndVerify()
    {
        if (Directory.Exists(DataPath)) throw new InvalidOperationException("Use a fresh disposable fixture project.");
        Directory.CreateDirectory(DataPath + "/Resources/ExtendedLinks");
        AssetDatabase.Refresh();
        var resourcePrefab = CreatePrefab(DataPath + "/Resources/ExtendedLinks/Resource.prefab");
        var primaryPrefab = CreatePrefab(DataPath + "/Primary.prefab");
        var secondaryPrefab = CreatePrefab(DataPath + "/Secondary.prefab");
        CreateSpriteAsset();
        ConfigureAddressables(primaryPrefab, secondaryPrefab);
        CreateConfiguredOwner(resourcePrefab, primaryPrefab);
        AssetDatabase.SaveAssets();
        ExportAndVerify();
    }

    public static void ExportAndVerify()
    {
        var beforeFiles = ReadAssetHashes();
        var scanPath = Path.Combine(Directory.GetParent(Application.dataPath).FullName,
            "Library/CodeGraphExtractor/extended-fixture-assets.json");
        ScanDependencies.WriteAssetGraph(ScanDependencies.ScanProjectAssets(), scanPath);
        UnityCodeAssetReferenceExporter.ExportReferenceData(scanPath);
        UnityCompilationManifestExporter.ExportCompilationManifest();
        var afterFiles = ReadAssetHashes();
        if (beforeFiles.Count != afterFiles.Count || beforeFiles.Any(file => !afterFiles.TryGetValue(file.Key, out var hash) || hash != file.Value))
            throw new InvalidOperationException("Reference export modified fixture assets.");
        Debug.Log("EXTENDED_CODE_ASSET_FIXTURE_PASSED: " + scanPath);
    }

    public static void RefreshConfiguredReferences()
    {
        var resource = AssetDatabase.LoadAssetAtPath<GameObject>(DataPath + "/Resources/ExtendedLinks/Resource.prefab");
        var primary = AssetDatabase.LoadAssetAtPath<GameObject>(DataPath + "/Primary.prefab");
        var secondary = AssetDatabase.LoadAssetAtPath<GameObject>(DataPath + "/Secondary.prefab");
        if (resource == null || primary == null || secondary == null) throw new InvalidOperationException("Create the disposable fixture first.");
        ConfigureAddressables(primary, secondary);
        CreateConfiguredOwner(resource, primary);
        AssetDatabase.SaveAssets();
        ExportAndVerify();
    }

    private static GameObject CreatePrefab(string path)
    {
        var instance = new GameObject(Path.GetFileNameWithoutExtension(path));
        if (path.EndsWith("/Primary.prefab", StringComparison.Ordinal)) instance.AddComponent<ExtendedAddressableComponent>();
        try { return PrefabUtility.SaveAsPrefabAsset(instance, path); }
        finally { Object.DestroyImmediate(instance); }
    }

    private static void ConfigureAddressables(GameObject primaryPrefab, GameObject secondaryPrefab)
    {
        var settings = AddressableAssetSettingsDefaultObject.GetSettings(true);
        settings.AddLabel("actors");
        settings.AddLabel("leaders");
        var primary = settings.CreateOrMoveEntry(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(primaryPrefab)), settings.DefaultGroup);
        primary.address = "actors/primary";
        primary.SetLabel("actors", true, true);
        primary.SetLabel("leaders", true, true);
        var secondary = settings.CreateOrMoveEntry(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(secondaryPrefab)), settings.DefaultGroup);
        secondary.address = "actors/secondary";
        secondary.SetLabel("actors", true, true);
        var sprite = settings.CreateOrMoveEntry(AssetDatabase.AssetPathToGUID(DataPath + "/Icon.png"), settings.DefaultGroup);
        sprite.address = "icons/sprite";
        var dataPath = DataPath + "/Resources/ExtendedLinks/TypedData.asset";
        if (!File.Exists(dataPath)) AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<ExtendedGameObjectData>(), dataPath);
        var data = settings.CreateOrMoveEntry(AssetDatabase.AssetPathToGUID(dataPath), settings.DefaultGroup);
        data.address = "data/typed";
    }

    private static void CreateSpriteAsset()
    {
        var texture = new Texture2D(2, 2);
        try { File.WriteAllBytes(DataPath + "/Icon.png", texture.EncodeToPNG()); }
        finally { Object.DestroyImmediate(texture); }
        AssetDatabase.ImportAsset(DataPath + "/Icon.png", ImportAssetOptions.ForceSynchronousImport);
        var importer = (TextureImporter)AssetImporter.GetAtPath(DataPath + "/Icon.png");
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.SaveAndReimport();
    }

    private static void CreateConfiguredOwner(GameObject resourcePrefab, GameObject primaryPrefab)
    {
        var instance = new GameObject("Owner");
        try
        {
            var component = instance.AddComponent<ExtendedAssetLinkFixture>();
            component.addressablePrefab = new AssetReferenceGameObject(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(primaryPrefab)));
            component.selectedLabel = new AssetLabelReference { labelString = "actors" };
            component.requiredLabels = new[] { new AssetLabelReference { labelString = "actors" }, new AssetLabelReference { labelString = "leaders" } };
            component.nullableLabels = new[] { new AssetLabelReference { labelString = "actors" }, null };
            component.ConfigureHiddenReference(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(primaryPrefab)));
            component.lazyPrefab = new LazyLoadReference<GameObject>(primaryPrefab);
            component.action = new ExtendedAssetAction { prefab = primaryPrefab };
            component.action.next = component.action;
            component.alias = component.action;
            component.genericSlot = new ExtendedGenericSlot<GameObject> { prefab = primaryPrefab };
            component.primary = new ExtendedAssetSettings { resourceKey = "ExtendedLinks/Resource" };
            component.secondary = new ExtendedAssetSettings { resourceKey = "MustNotBeLoaded" };
            component.ResourceKey = "ExtendedLinks/Resource";
            PrefabUtility.SaveAsPrefabAsset(instance, DataPath + "/Owner.prefab");
        }
        finally { Object.DestroyImmediate(instance); }
    }

    private static Dictionary<string, string> ReadAssetHashes()
    {
        using var algorithm = SHA256.Create();
        return Directory.EnumerateFiles(Application.dataPath, "*", SearchOption.AllDirectories)
            .ToDictionary(path => path, path => Convert.ToBase64String(algorithm.ComputeHash(File.ReadAllBytes(path))));
    }
}
