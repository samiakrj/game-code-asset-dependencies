using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CodeGraphExtractor;

/// <summary>Extracts static dependencies from the Editor compilation inputs that Unity exported.</summary>
/// <remarks>Reads the saved manifest. Use the batch exporter or Analysis API to refresh Unity data first.</remarks>
public sealed class UnityEditorCodeGraphExtractor
{
    /// <summary>Builds C# type and file dependency graphs from the exported Editor compilation inputs.</summary>
    /// <param name="unityProjectPath">The Unity project folder containing the exported compilation manifest.</param>
    /// <param name="cancellationToken">Cancels compilation and extraction.</param>
    /// <returns>Source types and their statically bound type/file relationships.</returns>
    public CodeGraph ExtractCodeGraph(
        string unityProjectPath,
        CancellationToken cancellationToken = default)
    {
        var compilations = LoadProjectCompilations(unityProjectPath, cancellationToken);
        return RoslynCodeGraphBuilder.BuildCodeGraph(compilations, Path.GetFullPath(unityProjectPath), cancellationToken);
    }

    /// <summary>Builds the code graph and joins its fields and load calls to saved project assets.</summary>
    /// <param name="unityProjectPath">The Unity project folder containing the manifest and saved reference data.</param>
    /// <param name="assetGraphPath">The asset scan used to export the matching Unity reference data.</param>
    /// <param name="cancellationToken">Cancels compilation and extraction.</param>
    /// <returns>The code graph plus resolved/potential cross-graph edges and unresolved-reference diagnostics.</returns>
    public (CodeGraph CodeGraph, CodeAssetEdgeDocument CodeAssetEdges) ExtractCodeGraphWithAssetEdges(
        string unityProjectPath, string assetGraphPath, CancellationToken cancellationToken = default)
    {
        var compilations = LoadProjectCompilations(unityProjectPath, cancellationToken);
        var projectRootPath = Path.GetFullPath(unityProjectPath);
        var codeGraph = RoslynCodeGraphBuilder.BuildCodeGraph(compilations, projectRootPath, cancellationToken);
        var assetEdges = CodeAssetEdgeExtractor.ExtractEdges(compilations, projectRootPath, assetGraphPath, codeGraph, cancellationToken);
        return (codeGraph, assetEdges);
    }

    private static IReadOnlyList<CSharpCompilation> LoadProjectCompilations(
        string unityProjectPath, CancellationToken cancellationToken)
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
        var compilations = UnityCompilationManifestLoader.LoadUnityCompilationAssemblies(
            manifestPath, unityProjectRootPath, cancellationToken);
        ThrowIfCompilationHasErrors(compilations, cancellationToken);
        return compilations;
    }

    internal static void ThrowIfCompilationHasErrors(
        IReadOnlyList<CSharpCompilation> compilations, CancellationToken cancellationToken)
    {
        var compilationErrors = compilations.SelectMany(compilation => compilation.GetDiagnostics(cancellationToken))
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Take(10).ToArray();
        if (compilationErrors.Length > 0)
        {
            throw new InvalidOperationException("Roslyn could not fully resolve the Unity project (up to 10 errors):"
                + Environment.NewLine + string.Join(Environment.NewLine, compilationErrors.Select(error => error.ToString())));
        }
    }
}
