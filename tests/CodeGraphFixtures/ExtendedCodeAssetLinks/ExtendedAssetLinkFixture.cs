using System;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

[Serializable] public class ExtendedAssetAction
{
    public GameObject prefab;
    [SerializeReference] public ExtendedAssetAction next;
}

[Serializable] public class ExtendedGenericSlot<T> { public T prefab; }
[Serializable] public class ExtendedAssetSettings
{
    public string resourceKey;
    public string ResourceKey => resourceKey;
}

public class ExtendedAssetLinkFixture : MonoBehaviour
{
    public AssetReferenceGameObject addressablePrefab;
    public AssetLabelReference selectedLabel;
    public AssetLabelReference[] requiredLabels;
    [SerializeReference] public AssetLabelReference[] nullableLabels;
    [SerializeReference] private AssetReference hiddenAddressable;
    public LazyLoadReference<GameObject> lazyPrefab;
    [SerializeReference] public ExtendedAssetAction action;
    [SerializeReference] public ExtendedAssetAction alias;
    public ExtendedGenericSlot<GameObject> genericSlot;
    public ExtendedAssetSettings primary;
    public ExtendedAssetSettings secondary;
    [field: SerializeField] public string ResourceKey { get; set; }
    public void ConfigureHiddenReference(string guid) => hiddenAddressable = new AssetReference(guid);

    public GameObject LoadConfiguredResource() => Resources.Load<GameObject>(primary.resourceKey);
    public GameObject LoadComputedResource(string name) => Resources.Load<GameObject>("ExtendedLinks/" + name);
    public GameObject LoadNestedGetterResource() => Resources.Load<GameObject>(primary.ResourceKey);
    public GameObject LoadPropertyResource() => Resources.Load<GameObject>(ResourceKey);
    private static string FixedResourceKey => "ExtendedLinks/Resource";
    public GameObject LoadExpressionPropertyResource() => Resources.Load<GameObject>(FixedResourceKey);
    public ExtendedAssetData<GameObject> LoadGenericResource() => Resources.Load<ExtendedAssetData<GameObject>>("ExtendedLinks/TypedData");
    public ExtendedAssetData<Texture2D> LoadWrongGenericResource() => Resources.Load<ExtendedAssetData<Texture2D>>("ExtendedLinks/TypedData");
    public AsyncOperationHandle<GameObject> LoadConfiguredAddressable() => addressablePrefab.LoadAssetAsync();
    public AsyncOperationHandle<GameObject> LoadByAddress() => Addressables.LoadAssetAsync<GameObject>("actors/primary");
    public AsyncOperationHandle<object> LoadAddressableAsObject() => Addressables.LoadAssetAsync<object>("actors/primary");
    public AsyncOperationHandle<IExtendedAssetData> LoadAddressableAsInterface() => Addressables.LoadAssetAsync<IExtendedAssetData>("data/typed");
    public AsyncOperationHandle<System.Collections.Generic.IList<GameObject>> LoadByLabel() => Addressables.LoadAssetsAsync<GameObject>("actors", null);
    public AsyncOperationHandle<System.Collections.Generic.IList<GameObject>> LoadBySavedLabel() => Addressables.LoadAssetsAsync<GameObject>(selectedLabel, null);
    public AsyncOperationHandle<System.Collections.Generic.IList<GameObject>> LoadBySavedLabels() => Addressables.LoadAssetsAsync<GameObject>(requiredLabels, null, Addressables.MergeMode.Intersection);
    public AsyncOperationHandle<System.Collections.Generic.IList<GameObject>> LoadByNullableLabels() => Addressables.LoadAssetsAsync<GameObject>(nullableLabels, null, Addressables.MergeMode.Intersection);
    public AsyncOperationHandle<System.Collections.Generic.IList<GameObject>> LoadBySeveralAddresses()
    {
        var keys = new[] { "actors/primary", "actors/secondary" };
        return Addressables.LoadAssetsAsync<GameObject>(keys, null, Addressables.MergeMode.Union);
    }
    private static string CreateActorAddress(string role) => $"actors/{role}";
    public AsyncOperationHandle<GameObject> LoadFromKeyHelper() => Addressables.LoadAssetAsync<GameObject>(CreateActorAddress("primary"));
    public AsyncOperationHandle<GameObject> LoadAmbiguousLabel() => Addressables.LoadAssetAsync<GameObject>("actors");
    public AsyncOperationHandle<ExtendedAddressableComponent> LoadInvalidComponent() => Addressables.LoadAssetAsync<ExtendedAddressableComponent>("actors/primary");
    public AsyncOperationHandle<Sprite> LoadSprite() => Addressables.LoadAssetAsync<Sprite>("icons/sprite");
}
