using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

public static class ProjectCoverageFixtureSetup
{
    private const string DataPath = "Assets/ExtendedCodeAssetLinks/Data";

    public static void ConfigureAndVerify()
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(DataPath + "/Primary.prefab") == null)
            throw new InvalidOperationException("Create the disposable extended fixture first.");
        ConfigureBuildScenes();
        AssignAssetBundle(DataPath + "/Primary.prefab", "actors");
        AssignAssetBundle(DataPath + "/Icon.png", "icons");
        CreateConfiguredOwner();
        AssetDatabase.SaveAssets();
        ExtendedAssetLinkFixtureSetup.ExportAndVerify();
        Debug.Log("PROJECT_COVERAGE_FIXTURE_PASSED");
    }

    private static void ConfigureBuildScenes()
    {
        var originalSetup = EditorSceneManager.GetSceneManagerSetup();
        try
        {
            foreach (var sceneName in new[] { "Menu", "Disabled", "Game" })
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                EditorSceneManager.SaveScene(scene, DataPath + "/" + sceneName + ".unity");
            }
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(DataPath + "/Menu.unity", true),
                new EditorBuildSettingsScene(DataPath + "/Disabled.unity", false),
                new EditorBuildSettingsScene(DataPath + "/Game.unity", true)
            };
        }
        finally
        {
            if (originalSetup.Any(scene => scene.isLoaded && scene.isActive) && originalSetup.All(scene => !string.IsNullOrEmpty(scene.path)))
                EditorSceneManager.RestoreSceneManagerSetup(originalSetup);
            else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }
    }

    private static void AssignAssetBundle(string assetPath, string bundleName)
    {
        var importer = AssetImporter.GetAtPath(assetPath);
        importer.assetBundleName = bundleName;
        importer.SaveAndReimport();
    }

    private static void CreateConfiguredOwner()
    {
        var instance = new GameObject("ProjectLoadOwner");
        try
        {
            var component = instance.AddComponent<ExtendedProjectLoadFixture>();
            component.sceneName = "Game";
            component.sceneIndex = 1;
            component.packageAsset = AssetDatabase.LoadMainAssetAtPath("Packages/com.gamedev.asset-dependency-visualizer/package.json");
            component.builtinSprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
            if (component.builtinSprite == null) throw new InvalidOperationException("The fixture requires Unity's built-in UI sprite.");
            if (component.packageAsset == null) throw new InvalidOperationException("The fixture requires the local exporter package.");
            PrefabUtility.SaveAsPrefabAsset(instance, DataPath + "/ProjectLoadOwner.prefab");
        }
        finally { Object.DestroyImmediate(instance); }
    }
}
