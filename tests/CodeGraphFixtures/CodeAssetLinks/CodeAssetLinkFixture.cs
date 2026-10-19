using UnityEngine;

public class CodeAssetLinkFixtureBase : MonoBehaviour
{
    public Texture2D icon;
}

public class CodeAssetLinkFixture : CodeAssetLinkFixtureBase
{
    public GameObject projectile;
    public GameObject[] variants;
    public GameObject LoadBullet() => Resources.Load<GameObject>("CodeAssetLinks/Bullet");
    public ResourceRequest LoadBulletAsync() => Resources.LoadAsync<GameObject>("CodeAssetLinks/Bullet");
    public Object LoadDynamic(string resourceKey) => Resources.Load(resourceKey);
}
