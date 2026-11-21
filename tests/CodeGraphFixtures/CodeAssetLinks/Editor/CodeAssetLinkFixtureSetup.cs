using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using GameCodeAssetDependencies.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class CodeAssetLinkFixtureSetup
{
    private const string FixtureDataPath = "Assets/CodeAssetLinks/Data";
    private const string FixtureScenePath = FixtureDataPath + "/Main.unity";
    private const string ResourcesFolderPath = FixtureDataPath + "/Resources/CodeAssetLinks";

    public static void CreateAndVerify()
    {
        if (Directory.Exists(FixtureDataPath)) throw new InvalidOperationException("Use a fresh disposable fixture project.");
        EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), "Assets/FixtureStart.unity");
        var playerPrefab = CreateFixtureAssets();
        CreateFixtureScene(playerPrefab);
        AssetDatabase.SaveAssets();
        VerifyUnityLoadSemantics();
        var assetGraphPath = WriteOriginalAssetScan();
        VerifySavedExportPreservesProject(assetGraphPath);
        VerifyDirtySceneRemainsUnsaved(assetGraphPath);
        UnityCodeAssetReferenceExporter.ExportReferenceData(assetGraphPath);
        UnityCompilationManifestExporter.ExportCompilationManifest();
        VerifyScanWindowState();
        Debug.Log("CODE_ASSET_EDGE_FIXTURE_PASSED: " + assetGraphPath);
    }

    private static GameObject CreateFixtureAssets()
    {
        Directory.CreateDirectory(ResourcesFolderPath);
        AssetDatabase.Refresh();
        // A folder name with a dot must not be scanned as an asset.
        AssetDatabase.CreateFolder(FixtureDataPath, "Dotted.Folder");
        var iconTexture = new Texture2D(1, 1);
        try { File.WriteAllBytes(FixtureDataPath + "/Icon.png", iconTexture.EncodeToPNG()); }
        finally { Object.DestroyImmediate(iconTexture); }
        AssetDatabase.ImportAsset(FixtureDataPath + "/Icon.png", ImportAssetOptions.ForceSynchronousImport);
        var bulletObject = new GameObject("Bullet");
        var resourcePlayerObject = new GameObject("ResourcePlayer");
        var playerObject = new GameObject("Player");
        try
        {
            var bulletPrefab = PrefabUtility.SaveAsPrefabAsset(bulletObject, ResourcesFolderPath + "/Bullet.prefab");
            // Loaded with Resources.Load<CodeAssetLinkFixture>: Unity returns the root component.
            resourcePlayerObject.AddComponent<CodeAssetLinkFixture>();
            PrefabUtility.SaveAsPrefabAsset(resourcePlayerObject, ResourcesFolderPath + "/ResourcePlayer.prefab");
            var component = playerObject.AddComponent<CodeAssetLinkFixture>();
            component.projectile = bulletPrefab;
            component.variants = new[] { bulletPrefab, bulletPrefab };
            component.primarySlot = new CodeAssetLinkSlot { prefab = bulletPrefab };
            component.extraSlots = new List<CodeAssetLinkSlot> { new CodeAssetLinkSlot { prefab = bulletPrefab } };
            component.Pickup = bulletPrefab;
            component.icon = AssetDatabase.LoadAssetAtPath<Texture2D>(FixtureDataPath + "/Icon.png");
            var config = ScriptableObject.CreateInstance<CodeAssetLinkConfig>();
            config.spawnPrefab = bulletPrefab;
            AssetDatabase.CreateAsset(config, FixtureDataPath + "/Config.asset");
            var sameFileTexture = new Texture2D(1, 1) { name = "SameFileTexture" };
            AssetDatabase.AddObjectToAsset(sameFileTexture, config);
            config.sameFileTexture = sameFileTexture;
            config.self = config;
            EditorUtility.SetDirty(config);
            AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<GUISkin>(), FixtureDataPath + "/BuiltinSkin.guiskin");
            var playerPrefab = PrefabUtility.SaveAsPrefabAsset(playerObject, FixtureDataPath + "/Player.prefab");
            CreateNestedPrefab(playerPrefab);
            return playerPrefab;
        }
        finally { Object.DestroyImmediate(bulletObject); Object.DestroyImmediate(resourcePlayerObject); Object.DestroyImmediate(playerObject); }
    }

    private static void CreateNestedPrefab(GameObject playerPrefab)
    {
        var squadObject = new GameObject("Squad");
        try
        {
            var squadMember = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab);
            squadMember.transform.SetParent(squadObject.transform);
            PrefabUtility.SaveAsPrefabAsset(squadObject, FixtureDataPath + "/Squad.prefab");
        }
        finally { Object.DestroyImmediate(squadObject); }
    }

    private static void CreateFixtureScene(GameObject playerPrefab)
    {
        var activeScene = SceneManager.GetActiveScene();
        var fixtureScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        try
        {
            var firstPlayer = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab, fixtureScene);
            firstPlayer.name = "PlayerOne";
            var secondPlayer = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab, fixtureScene);
            secondPlayer.name = "PlayerTwo";
            var secondComponent = secondPlayer.GetComponent<CodeAssetLinkFixture>();
            secondComponent.projectile = null;
            PrefabUtility.RecordPrefabInstancePropertyModifications(secondComponent);
            if (!EditorSceneManager.SaveScene(fixtureScene, FixtureScenePath)) throw new InvalidOperationException("Could not save fixture scene.");
        }
        finally
        {
            EditorSceneManager.CloseScene(fixtureScene, true);
            if (activeScene.IsValid() && activeScene.isLoaded) SceneManager.SetActiveScene(activeScene);
        }
    }

    // The expected edges assume these Unity behaviors; fail early if an Editor version changes them.
    private static void VerifyUnityLoadSemantics()
    {
        if (Resources.Load<CodeAssetLinkFixture>("CodeAssetLinks/ResourcePlayer") == null)
            throw new InvalidOperationException("Resources.Load<Component> did not return the prefab's root component.");
        var loadedPrefabNames = Resources.LoadAll<GameObject>("CodeAssetLinks").Select(prefab => prefab.name).OrderBy(name => name).ToArray();
        if (!loadedPrefabNames.SequenceEqual(new[] { "Bullet", "ResourcePlayer" }))
            throw new InvalidOperationException("Resources.LoadAll returned " + string.Join(", ", loadedPrefabNames));
    }

    private static string WriteOriginalAssetScan()
    {
        var outputPath = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Library/CodeGraphExtractor/fixture-assets.json");
        var assetGraph = ScanDependencies.ScanProjectAssets();
        if (assetGraph.items.Any(asset => asset._path.EndsWith("Dotted.Folder", StringComparison.Ordinal)))
            throw new InvalidOperationException("A folder was scanned as an asset.");
        ScanDependencies.WriteAssetGraph(assetGraph, outputPath);
        return outputPath;
    }

    private static void VerifySavedExportPreservesProject(string assetGraphPath)
    {
        var assetHashes = Directory.GetFiles("Assets", "*", SearchOption.AllDirectories).ToDictionary(path => path, ComputeFileHash);
        var sceneSetup = SerializeSceneSetup();
        var originalScanHash = ComputeFileHash(assetGraphPath);
        UnityCodeAssetReferenceExporter.ExportReferenceData(assetGraphPath);
        if (SerializeSceneSetup() != sceneSetup || ComputeFileHash(assetGraphPath) != originalScanHash)
            throw new InvalidOperationException("Reference export changed the scene setup or original asset scan.");
        foreach (var assetHash in assetHashes)
            if (ComputeFileHash(assetHash.Key) != assetHash.Value) throw new InvalidOperationException("Reference export changed " + assetHash.Key);
    }

    private static void VerifyDirtySceneRemainsUnsaved(string assetGraphPath)
    {
        var originalSceneHash = ComputeFileHash(FixtureScenePath);
        var activeScene = SceneManager.GetActiveScene();
        var fixtureScene = EditorSceneManager.OpenScene(FixtureScenePath, OpenSceneMode.Additive);
        try
        {
            EditorSceneManager.MarkSceneDirty(fixtureScene);
            UnityCodeAssetReferenceExporter.ExportReferenceData(assetGraphPath);
            var referencePath = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Library/CodeGraphExtractor/unity-code-asset-references.json");
            if (!fixtureScene.isDirty || ComputeFileHash(FixtureScenePath) != originalSceneHash
                || !File.ReadAllText(referencePath).Contains("DirtySceneSkipped"))
                throw new InvalidOperationException("The dirty scene was changed or not diagnosed.");
        }
        finally
        {
            EditorSceneManager.CloseScene(fixtureScene, true);
            if (activeScene.IsValid() && activeScene.isLoaded) SceneManager.SetActiveScene(activeScene);
        }
    }

    private static void VerifyScanWindowState()
    {
        var window = ScriptableObject.CreateInstance<ScanDependenciesMenu>();
        var directory = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Library/CodeGraphExtractor/scan-window-check");
        Directory.CreateDirectory(directory);
        var output = Path.Combine(directory, "scan_output.json");
        File.WriteAllText(output, "previous scan");
        var fields = typeof(ScanDependenciesMenu).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        void Set(string name, object value) => fields.Single(field => field.Name == name).SetValue(window, value);
        void RejectSave()
        {
            var previous = File.ReadAllText(output);
            try { window.SaveScan(); throw new Exception("An incomplete scan was saved."); }
            catch (InvalidOperationException) { }
            if (File.ReadAllText(output) != previous) throw new Exception("Rejected save changed the previous scan.");
        }
        try
        {
            Set("_savePath", directory);
            window.CountAssets();
            RejectSave();
            Set("_filteredGuids", Array.Empty<string>());
            window.ScanAssets();
            window.SaveScan();
            if (JsonUtility.FromJson<AssetInfoList>(File.ReadAllText(output)).items.Length != 0)
                throw new Exception("An empty completed scan was not saved.");
            window.CountAssets();
            RejectSave();
            window.ScanAssets();
            window.SaveScan();
            Set("_filteredGuids", null);
            try { window.ScanAssets(); throw new Exception("Invalid scan input was accepted."); }
            catch (InvalidOperationException) { }
            RejectSave();
        }
        finally { Object.DestroyImmediate(window); }
    }

    private static string SerializeSceneSetup() => string.Join("|", EditorSceneManager.GetSceneManagerSetup()
        .Select(scene => scene.path + ":" + scene.isLoaded + ":" + scene.isActive));

    private static string ComputeFileHash(string filePath)
    {
        using var hashAlgorithm = SHA256.Create();
        using var fileStream = File.OpenRead(filePath);
        return Convert.ToBase64String(hashAlgorithm.ComputeHash(fileStream));
    }
}
