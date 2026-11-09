using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

public class CodeAssetLinkFixtureBase : MonoBehaviour
{
    public Texture2D icon;
}

[Serializable]
public class CodeAssetLinkSlot
{
    public GameObject prefab;
}

public class CodeAssetLinkFixture : CodeAssetLinkFixtureBase
{
    public GameObject projectile;
    public GameObject[] variants;
    public CodeAssetLinkSlot primarySlot;
    public List<CodeAssetLinkSlot> extraSlots;
    [field: SerializeField] public GameObject Pickup { get; set; }
    public GameObject LoadBullet() => Resources.Load<GameObject>("CodeAssetLinks/Bullet");
    public ResourceRequest LoadBulletAsync() => Resources.LoadAsync<GameObject>("CodeAssetLinks/Bullet");
    public CodeAssetLinkFixture LoadResourcePlayer() => Resources.Load<CodeAssetLinkFixture>("CodeAssetLinks/ResourcePlayer");
    public GameObject[] LoadAllPrefabs() => Resources.LoadAll<GameObject>("CodeAssetLinks");
    public Func<GameObject> CreateBulletLoader() => () => Resources.Load<GameObject>("CodeAssetLinks/Bullet");
    public Object LoadDynamic(string resourceKey) => Resources.Load(resourceKey);
}
