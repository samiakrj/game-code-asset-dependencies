using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace GameCodeAssetDependencies
{
    /// <summary>Optional observations of completed custom or Addressables loads; calls are omitted from player builds.</summary>
    public static class RuntimeAssetObservations
    {
#if UNITY_EDITOR
        public static event Action<UnityEngine.Object, string, string, string, int> AssetLoaded;
#endif

        [Conditional("UNITY_EDITOR")]
        public static void RecordLoadedAsset(UnityEngine.Object loadedAsset, string key, string api = "Addressables.LoadAssetAsync",
            [CallerFilePath] string sourcePath = "", [CallerLineNumber] int line = 0)
        {
#if UNITY_EDITOR
            AssetLoaded?.Invoke(loadedAsset, key, api, sourcePath, line);
#endif
        }
    }
}
