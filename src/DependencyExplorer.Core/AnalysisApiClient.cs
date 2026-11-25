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

    public Task<string> GetAssetGraphAsync(string path, CancellationToken token) => GetGraphAsync("asset-graph", path, token);
    public Task<string> GetCodeGraphAsync(string path, CancellationToken token) => GetGraphAsync("code-graph", path, token);
    public Task<string> GetCodeAssetEdgesAsync(string path, CancellationToken token) => GetGraphAsync("code-asset-edges", path, token);

    private async Task<string> GetGraphAsync(string kind, string path, CancellationToken token)
    {
        using var response = await http.GetAsync($"api/unity/{kind}?projectPath={Uri.EscapeDataString(path)}", token);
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
