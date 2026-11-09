using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

public class ExtendedProjectLoadFixture : MonoBehaviour
{
    public string sceneName;
    public int sceneIndex;
    public Object packageAsset;
    public Sprite builtinSprite;

    public void LoadSceneByName() => SceneManager.LoadScene("Menu");
    public void LoadSceneByIndex() => SceneManager.LoadScene(1);
    public void LoadSavedSceneName() => SceneManager.LoadSceneAsync(sceneName);
    public void LoadSavedSceneIndex() => SceneManager.LoadScene(sceneIndex);
    public void LoadComputedScene(string selectedScene) => SceneManager.LoadScene(selectedScene);

    public GameObject LoadBundledPrefab()
    {
        var bundle = AssetBundle.LoadFromFile(Path.Combine(Application.streamingAssetsPath, "actors"));
        return bundle.LoadAsset<GameObject>("Primary");
    }

    public GameObject[] LoadAllBundledPrefabs()
    {
        var bundle = AssetBundle.LoadFromFile("actors");
        return bundle.LoadAllAssets<GameObject>();
    }

    public IEnumerator LoadBundledSpriteAsync()
    {
        var request = AssetBundle.LoadFromFileAsync(Path.Combine(Application.streamingAssetsPath, "icons"));
        yield return request;
        yield return request.assetBundle.LoadAssetAsync<Sprite>("Icon");
    }

#if UNITY_EDITOR
    public Object LoadPackageAsset() => UnityEditor.AssetDatabase.LoadAssetAtPath<Object>(
        "Packages/com.gamedev.asset-dependency-visualizer/package.json");
#endif
}
