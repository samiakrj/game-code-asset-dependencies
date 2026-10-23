using System;
using System.IO;
using System.Linq;
using GameCodeAssetDependencies.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class RuntimeCaptureFixtureSetup
{
    private const string TestKey = "CodeAssetRuntimeFixture.Running";
    private const string PlayedKey = "CodeAssetRuntimeFixture.Played";
    private const string StartedKey = "CodeAssetRuntimeFixture.Started";
    private const string DataPath = "Assets/ExtendedCodeAssetLinks/Data";

    public static void RunPlaySession()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        new GameObject("Resource").AddComponent<ExtendedRuntimeLoadFixture>();
        EditorSceneManager.SaveScene(scene, DataPath + "/RuntimeCapture.unity");
        AssetDatabase.SaveAssets();
        ExtendedAssetLinkFixtureSetup.ExportAndVerify();
        if (File.Exists(GetCapturePath())) File.Delete(GetCapturePath());
        UnityRuntimeAssetReferenceCapture.ArmCaptureForNextPlaySession(GetScanPath());
        SessionState.SetBool(TestKey, true);
        SessionState.SetBool(PlayedKey, false);
        SessionState.SetFloat(StartedKey, (float)EditorApplication.timeSinceStartup);
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    private static void ResumeFixtureAfterReload()
    {
        if (SessionState.GetBool(TestKey, false)) EditorApplication.update += MonitorPlaySession;
    }

    private static void MonitorPlaySession()
    {
        var elapsed = EditorApplication.timeSinceStartup - SessionState.GetFloat(StartedKey, 0);
        if (elapsed > 45) FinishWithError(new TimeoutException("The runtime capture fixture did not complete."));
        if (EditorApplication.isPlaying && elapsed > 5)
        {
            SessionState.SetBool(PlayedKey, true);
            EditorApplication.ExitPlaymode();
            return;
        }
        if (EditorApplication.isPlayingOrWillChangePlaymode || !SessionState.GetBool(PlayedKey, false)) return;
        try
        {
            VerifyCapturedLoads();
            VerifyOverrideOwnership();
            SessionState.SetBool(TestKey, false);
            Debug.Log("RUNTIME_CODE_ASSET_FIXTURE_PASSED");
            EditorApplication.Exit(0);
        }
        catch (Exception exception) { FinishWithError(exception); }
    }

    private static void VerifyCapturedLoads()
    {
        var capturePath = GetCapturePath();
        var data = JsonUtility.FromJson<CapturedData>(File.ReadAllText(capturePath));
        if (data.schemaVersion != 3 || data.compilationManifestSha256?.Length != 64
            || data.compilationInputHashes == null || !data.compilationInputHashes.Any(input => input.filePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Runtime capture has no compilation-context fingerprint.");
        foreach (var api in new[] { "Resources.Load", "Resources.LoadAsync", "Resources.LoadAll" })
        {
            if (!data.references.Any(reference => reference.api == api && reference.lookupKey == "ExtendedLinks/Resource"
                && reference.codeFilePath.EndsWith("/ExtendedRuntimeLoadFixture.cs", StringComparison.Ordinal)))
                throw new InvalidOperationException("No attributed observation for " + api);
        }
        if (!data.references.Any(reference => reference.api == "Addressables.LoadAssetAsync" && reference.lookupKey == "actors/primary"))
            throw new InvalidOperationException("The explicit Addressables observation was not captured.");
        if (data.references.Count(reference => reference.api == "Resources.Load" && reference.lookupKey == "ExtendedLinks/Resource") != 1)
            throw new InvalidOperationException("Async result reads were incorrectly captured as new Load calls.");
    }

    private static void VerifyOverrideOwnership()
    {
        var previousCapture = File.ReadAllBytes(GetCapturePath());
        var otherOverride = new OtherResourceApi();
        UnityRuntimeAssetReferenceCapture.ArmCaptureForNextPlaySession(GetScanPath());
        UnityRuntimeAssetReferenceCapture.StopCapture();
        if (!string.IsNullOrEmpty(SessionState.GetString("GameCodeAssetDependencies.RuntimeCaptureScan", "")))
            throw new InvalidOperationException("Stopping capture left the next session armed.");
        ResourcesAPI.overrideAPI = otherOverride;
        try
        {
            try { UnityRuntimeAssetReferenceCapture.StartCapture(GetScanPath()); }
            catch (InvalidOperationException) { return; }
            throw new InvalidOperationException("Capture replaced an existing Resources override.");
        }
        finally
        {
            ResourcesAPI.overrideAPI = null;
            UnityRuntimeAssetReferenceCapture.StartCapture(GetScanPath());
            ResourcesAPI.overrideAPI = otherOverride;
            UnityRuntimeAssetReferenceCapture.StopCapture();
            if (!ReferenceEquals(ResourcesAPI.overrideAPI, otherOverride)) throw new InvalidOperationException("Capture removed another override.");
            ResourcesAPI.overrideAPI = null;
            File.WriteAllBytes(GetCapturePath(), previousCapture);
        }
    }

    private static void FinishWithError(Exception exception)
    {
        SessionState.SetBool(TestKey, false);
        Debug.LogException(exception);
        EditorApplication.Exit(1);
    }

    private static string GetScanPath() => Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Library/CodeGraphExtractor/extended-fixture-assets.json");
    private static string GetCapturePath() => Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Library/CodeGraphExtractor/runtime-code-asset-references.json");
    private sealed class OtherResourceApi : ResourcesAPI { }
    [Serializable] private sealed class CapturedData
    {
        public int schemaVersion;
        public string compilationManifestSha256;
        public CompilationInputHash[] compilationInputHashes;
        public CapturedReference[] references;
    }
    [Serializable] private sealed class CompilationInputHash { public string filePath; }
    [Serializable] private sealed class CapturedReference { public string api; public string lookupKey; public string codeFilePath; }
}
