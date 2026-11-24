using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CodeGraphExtractor;

/// <summary>Extracts static dependencies from the Editor compilation inputs that Unity exported.</summary>
/// <remarks>Reads the saved manifest. Use the batch exporter or Analysis API to refresh Unity data first.</remarks>
public sealed class UnityEditorCodeGraphExtractor
{
    /// <summary>Reuses Roslyn results of unchanged assemblies from earlier extractions when supplied.</summary>
    public CodeGraphCache? Cache { get; init; }

    /// <summary>Builds C# type and file dependency graphs from the exported Editor compilation inputs.</summary>
    /// <param name="unityProjectPath">The Unity project folder containing the exported compilation manifest.</param>
    /// <param name="cancellationToken">Cancels compilation and extraction.</param>
    /// <param name="stageTimer">Receives the duration of each Roslyn stage when supplied.</param>
    /// <returns>Source types and their statically bound type/file relationships.</returns>
    public CodeGraph ExtractCodeGraph(
        string unityProjectPath,
        CancellationToken cancellationToken = default,
        StageTimer? stageTimer = null)
    {
        stageTimer ??= new StageTimer();
        var (compilations, storedResults) = LoadProjectCompilations(unityProjectPath, stageTimer, cancellationToken);
        return stageTimer.Measure("roslyn.codeGraph", () =>
            RoslynCodeGraphBuilder.BuildCodeGraph(compilations, Path.GetFullPath(unityProjectPath), cancellationToken, storedResults));
    }

    /// <summary>Builds the code graph and joins its fields and load calls to saved project assets.</summary>
    /// <param name="unityProjectPath">The Unity project folder containing the manifest and saved reference data.</param>
    /// <param name="assetGraphPath">The asset scan used to export the matching Unity reference data.</param>
    /// <param name="cancellationToken">Cancels compilation and extraction.</param>
    /// <param name="stageTimer">Receives the duration of each Roslyn stage when supplied.</param>
    /// <returns>The code graph plus resolved/potential cross-graph edges and unresolved-reference diagnostics.</returns>
    public (CodeGraph CodeGraph, CodeAssetEdgeDocument CodeAssetEdges) ExtractCodeGraphWithAssetEdges(
        string unityProjectPath, string assetGraphPath, CancellationToken cancellationToken = default, StageTimer? stageTimer = null)
    {
        stageTimer ??= new StageTimer();
        var (compilations, storedResults) = LoadProjectCompilations(unityProjectPath, stageTimer, cancellationToken);
        var projectRootPath = Path.GetFullPath(unityProjectPath);
        var codeGraph = stageTimer.Measure("roslyn.codeGraph", () =>
            RoslynCodeGraphBuilder.BuildCodeGraph(compilations, projectRootPath, cancellationToken, storedResults));
        var assetEdges = stageTimer.Measure("roslyn.codeAssetEdges", () =>
            CodeAssetEdgeExtractor.ExtractEdges(compilations, projectRootPath, assetGraphPath, codeGraph, cancellationToken, storedResults));
        return (codeGraph, assetEdges);
    }

    private (IReadOnlyList<CSharpCompilation> Compilations, IReadOnlyDictionary<CSharpCompilation, AssemblyResults>? StoredResults)
        LoadProjectCompilations(
        string unityProjectPath, StageTimer stageTimer, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unityProjectPath);
        var unityProjectRootPath = Path.GetFullPath(unityProjectPath);
        if (!UnityProjectPaths.IsUnityProject(unityProjectRootPath))
        {
            throw new ArgumentException("The path must name a Unity project directory.", nameof(unityProjectPath));
        }

        var manifestPath = UnityProjectPaths.GetCompilationManifestPath(unityProjectRootPath);
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException("Export the Unity Editor compilation manifest from Tools > Code Graph first, or pass --unity-editor to refresh it.", manifestPath);
        var compilations = stageTimer.Measure("roslyn.load", () => UnityCompilationManifestLoader.LoadUnityCompilationAssemblies(
            manifestPath, unityProjectRootPath, cancellationToken));
        var storedResults = Cache?.GetResults(compilations, unityProjectRootPath);
        stageTimer.Measure("roslyn.compileCheck", () => ThrowIfCompilationHasErrors(compilations, cancellationToken, storedResults));
        return (compilations, storedResults);
    }

    internal static void ThrowIfCompilationHasErrors(
        IReadOnlyList<CSharpCompilation> compilations, CancellationToken cancellationToken,
        IReadOnlyDictionary<CSharpCompilation, AssemblyResults>? storedResults = null)
    {
        // Each compilation binds independently. Errors keep compilation order, so the message is stable.
        var compilationErrors = ParallelWork.Map(compilations, cancellationToken, compilation =>
                storedResults?[compilation].CompilesWithoutErrors == true ? [] : compilation.GetDiagnostics(cancellationToken)
                    .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Take(10).ToArray())
            .SelectMany(errors => errors).Take(10).ToArray();
        if (compilationErrors.Length == 0 && storedResults is not null)
            foreach (var results in storedResults.Values) results.CompilesWithoutErrors = true;
        if (compilationErrors.Length > 0)
        {
            throw new InvalidOperationException("Roslyn could not fully resolve the Unity project (up to 10 errors):"
                + Environment.NewLine + string.Join(Environment.NewLine, compilationErrors.Select(error => error.ToString())));
        }
    }
}
