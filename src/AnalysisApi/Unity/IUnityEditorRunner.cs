using CodeGraphExtractor;

namespace AnalysisApi.Unity;

/// <summary>Runs selected exports through an open or batch Editor. Tests can use a fake runner.</summary>
public interface IUnityEditorRunner
{
    Task RunBatchExportAsync(string unityProjectPath, string unityEditorPath, UnityBatchExports exports,
        string? assetGraphPath, CancellationToken cancellationToken);

    UnityEditorStatus ReadEditorStatus(string unityProjectPath);

}

internal sealed class UnityEditorRunner(UnityEditorCommandClient editorClient) : IUnityEditorRunner
{
    public async Task RunBatchExportAsync(string unityProjectPath, string unityEditorPath, UnityBatchExports exports,
        string? assetGraphPath, CancellationToken cancellationToken)
    {
        if (editorClient.ReadStatus(unityProjectPath).IsConnected)
        {
            await editorClient.SendExportAsync(unityProjectPath, exports, assetGraphPath, cancellationToken);
            return;
        }
        UnityEditorCommandClient.ThrowIfProjectIsOpen(unityProjectPath);
        await UnityEditorBatchRunner.RunBatchExportAsync(unityProjectPath, unityEditorPath, exports, assetGraphPath, cancellationToken);
    }

    public UnityEditorStatus ReadEditorStatus(string unityProjectPath) => editorClient.ReadStatus(unityProjectPath);

}
