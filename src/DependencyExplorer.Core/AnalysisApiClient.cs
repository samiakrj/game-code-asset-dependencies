using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnalysisApi.Shared;
using AnalysisApi.Unity;

namespace DependencyExplorer.Core;

/// <summary>Sends HTTP analysis requests. AnalysisApi starts Unity and runs extraction.</summary>
public sealed class AnalysisApiClient(HttpClient http)
{
    /// <summary>Analyzes the project. Reuses graphs whose saved inputs did not change unless <paramref name="rebuild"/> is true.</summary>
    public async Task<ExtractionResult> AnalyzeAsync(string projectPath, CancellationToken cancellationToken, bool rebuild = false)
    {
        using var response = await http.PostAsJsonAsync("api/unity/analysis",
            new UnityProjectRequest(projectPath, Rebuild: rebuild), cancellationToken);
        await CheckAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<ExtractionResult>(cancellationToken)
            ?? throw new InvalidDataException("The API returned an empty analysis result.");
    }

    /// <summary>Reads the published graph set and whether saved project files changed since it was created.</summary>
    public async Task<UnityProjectInfo> GetProjectInfoAsync(string projectPath, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync($"api/unity/project?projectPath={Uri.EscapeDataString(projectPath)}", cancellationToken);
        await CheckAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<UnityProjectInfo>(cancellationToken)
            ?? throw new InvalidDataException("The API returned empty project information.");
    }

    /// <summary>Lists the files that a git source changed and the matching graph nodes.</summary>
    /// <param name="source"><c>uncommitted</c>, <c>commit:&lt;sha&gt;</c>, or <c>since:&lt;sha&gt;</c>.</param>
    /// <param name="snapshotId">The graph set to match. Null matches the published set.</param>
    public async Task<GitChangeSet> GetChangesAsync(string projectPath, string source, CancellationToken cancellationToken,
        string? snapshotId = null)
    {
        var snapshot = snapshotId is null ? "" : "&snapshotId=" + Uri.EscapeDataString(snapshotId);
        using var response = await http.GetAsync(
            $"api/unity/changes?projectPath={Uri.EscapeDataString(projectPath)}&source={Uri.EscapeDataString(source)}{snapshot}",
            cancellationToken);
        await CheckAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<GitChangeSet>(cancellationToken)
            ?? throw new InvalidDataException("The API returned empty git changes.");
    }

    /// <summary>Lists the newest 100 commits that changed files in the project folder, newest first.</summary>
    public async Task<IReadOnlyList<GitCommit>> GetCommitsAsync(string projectPath, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync($"api/unity/commits?projectPath={Uri.EscapeDataString(projectPath)}", cancellationToken);
        await CheckAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<GitCommit[]>(cancellationToken)
            ?? throw new InvalidDataException("The API returned an empty commit list.");
    }

    // A null snapshot ID downloads the published graph. Pass the ID to get the three graphs of one set.
    public Task<string> GetAssetGraphAsync(string path, CancellationToken token, string? snapshotId = null) =>
        GetGraphAsync("asset-graph", path, token, snapshotId);
    public Task<string> GetCodeGraphAsync(string path, CancellationToken token, string? snapshotId = null) =>
        GetGraphAsync("code-graph", path, token, snapshotId);
    public Task<string> GetCodeAssetEdgesAsync(string path, CancellationToken token, string? snapshotId = null) =>
        GetGraphAsync("code-asset-edges", path, token, snapshotId);

    private async Task<string> GetGraphAsync(string kind, string path, CancellationToken token, string? snapshotId)
    {
        var snapshot = snapshotId is null ? "" : "&snapshotId=" + Uri.EscapeDataString(snapshotId);
        using var response = await http.GetAsync($"api/unity/{kind}?projectPath={Uri.EscapeDataString(path)}{snapshot}", token);
        await CheckAsync(response, token);
        return await response.Content.ReadAsStringAsync(token);
    }

    /// <summary>
    /// Reads the nodes and edges that the published graph added or removed compared with the graph set it replaced.
    /// Returns null when the API has no replaced set to compare with, for example after the first analysis.
    /// </summary>
    public async Task<GraphDiff?> GetGraphDiffAsync(string projectPath, GraphFileKind kind, CancellationToken token)
    {
        using var response = await http.GetAsync($"api/unity/diff?projectPath={Uri.EscapeDataString(projectPath)}&kind={kind}", token);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await CheckAsync(response, token);
        return await response.Content.ReadFromJsonAsync<GraphDiff>(token)
            ?? throw new InvalidDataException("The API returned an empty graph comparison.");
    }

    /// <summary>Deletes <c>Library/CodeGraphExtractor/</c> and the Roslyn results that the API keeps for the project.</summary>
    public async Task DeleteProjectDataAsync(string projectPath, CancellationToken token)
    {
        using var response = await http.DeleteAsync($"api/unity/project/data?projectPath={Uri.EscapeDataString(projectPath)}", token);
        await CheckAsync(response, token);
    }

    /// <summary>Deletes the exporter folder that the API installed. Returns false when the project has no exporter.</summary>
    public async Task<bool> RemoveExporterAsync(string projectPath, CancellationToken token)
    {
        using var response = await http.DeleteAsync($"api/unity/exporter?projectPath={Uri.EscapeDataString(projectPath)}", token);
        if (response.StatusCode == HttpStatusCode.NotFound) return false;
        await CheckAsync(response, token);
        return true;
    }

    private static async Task CheckAsync(HttpResponseMessage response, CancellationToken token)
    {
        if (response.IsSuccessStatusCode) return;
        var body = await response.Content.ReadAsStringAsync(token);
        string? detail = null;
        try
        {
            using var problem = JsonDocument.Parse(body);
            if (problem.RootElement.TryGetProperty("detail", out var value)) detail = value.GetString();
            else if (problem.RootElement.TryGetProperty("title", out value)) detail = value.GetString();
        }
        catch (JsonException) { /* A proxy/server can return plain text instead of problem details. */ }
        throw new HttpRequestException($"Analysis API ({(int)response.StatusCode}): {detail ?? response.ReasonPhrase}",
            null, response.StatusCode);
    }
}
