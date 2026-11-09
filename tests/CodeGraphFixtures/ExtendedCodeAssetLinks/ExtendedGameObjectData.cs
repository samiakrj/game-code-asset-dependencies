using UnityEngine;

public interface IExtendedAssetData { }

public class ExtendedAssetData<T> : ScriptableObject { }

public class ExtendedGameObjectData : ExtendedAssetData<GameObject>, IExtendedAssetData { }
