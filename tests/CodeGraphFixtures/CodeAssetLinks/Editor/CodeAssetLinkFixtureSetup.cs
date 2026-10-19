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

    public static void CreateAndVerify()
    {
        if (Directory.Exists(FixtureDataPath)) throw new InvalidOperationException("Use a fresh disposable fixture project.");
        EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), "Assets/FixtureStart.unity");
        var playerPrefab = CreateFixtureAssets();
        CreateFixtureScene(playerPrefab);
        AssetDatabase.SaveAssets();
        var assetGraphPath = WriteOriginalAssetScan();
        VerifySavedExportPreservesProject(assetGraphPath);
        VerifyDirtySceneRemainsUnsaved(assetGraphPath);
        UnityCodeAssetReferenceExporter.ExportReferenceData(assetGraphPath);
        UnityCompilationManifestExporter.ExportCompilationManifest();
        Debug.Log("CODE_ASSET_EDGE_FIXTURE_PASSED: " + assetGraphPath);
    }

    private static GameObject CreateFixtureAssets()
    {
        Directory.CreateDirectory(FixtureDataPath + "/Resources/CodeAssetLinks");
        AssetDatabase.Refresh();
        var iconTexture = new Texture2D(1, 1);
        try { File.WriteAllBytes(FixtureDataPath + "/Icon.png", iconTexture.EncodeToPNG()); }
        finally { Object.DestroyImmediate(iconTexture); }
        AssetDatabase.ImportAsset(FixtureDataPath + "/Icon.png", ImportAssetOptions.ForceSynchronousImport);
        var bulletObject = new GameObject("Bullet");
        var playerObject = new GameObject("Player");
        try
        {
            var bulletPrefab = PrefabUtility.SaveAsPrefabAsset(bulletObject, FixtureDataPath + "/Resources/CodeAssetLinks/Bullet.prefab");
            var component = playerObject.AddComponent<CodeAssetLinkFixture>();
            component.projectile = bulletPrefab;
            component.variants = new[] { bulletPrefab, bulletPrefab };
            component.icon = AssetDatabase.LoadAssetAtPath<Texture2D>(FixtureDataPath + "/Icon.png");
            AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<GUISkin>(), FixtureDataPath + "/BuiltinSkin.guiskin");
            return PrefabUtility.SaveAsPrefabAsset(playerObject, FixtureDataPath + "/Player.prefab");
        }
        finally { Object.DestroyImmediate(bulletObject); Object.DestroyImmediate(playerObject); }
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

    private static string WriteOriginalAssetScan()
    {
        var paths = AssetDatabase.FindAssets("", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath)
            .Where(path => !string.IsNullOrEmpty(Path.GetExtension(path)) && Path.GetExtension(path) != ".cs").ToArray();
        var assetGraph = new AssetInfoList
        {
            items = paths.Select(path => ScanDependencies.ExtractAssetInfo(AssetDatabase.AssetPathToGUID(path))).ToArray()
        };
        var outputPath = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Library/CodeGraphExtractor/fixture-assets.json");
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
        File.WriteAllText(outputPath, JsonUtility.ToJson(assetGraph, true));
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

    private static string SerializeSceneSetup() => string.Join("|", EditorSceneManager.GetSceneManagerSetup()
        .Select(scene => scene.path + ":" + scene.isLoaded + ":" + scene.isActive));

    private static string ComputeFileHash(string filePath)
    {
        using var hashAlgorithm = SHA256.Create();
        using var fileStream = File.OpenRead(filePath);
        return Convert.ToBase64String(hashAlgorithm.ComputeHash(fileStream));
    }
}
