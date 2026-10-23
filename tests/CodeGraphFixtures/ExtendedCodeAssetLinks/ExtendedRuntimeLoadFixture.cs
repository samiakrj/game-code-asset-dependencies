using System.Collections;
using UnityEngine;
using UnityEngine.AddressableAssets;

public class ExtendedRuntimeLoadFixture : MonoBehaviour
{
    private string CreateRuntimeKey() => string.Join("/", new[] { "ExtendedLinks", gameObject.name });

    private void Awake()
    {
        Resources.Load<GameObject>(CreateRuntimeKey());
        Resources.LoadAll<GameObject>(CreateRuntimeKey());
    }

    private IEnumerator Start()
    {
        var request = Resources.LoadAsync<GameObject>(CreateRuntimeKey());
        yield return request;
        if (request.asset == null) throw new System.InvalidOperationException("The runtime fixture failed to load its prefab.");
        var address = string.Join("/", new[] { "actors", "primary" });
        var handle = Addressables.LoadAssetAsync<GameObject>(address);
        yield return handle;
        GameCodeAssetDependencies.RuntimeAssetObservations.RecordLoadedAsset(handle.Result, address);
        Addressables.Release(handle);
    }
}
