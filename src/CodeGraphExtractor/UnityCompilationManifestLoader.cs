using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CodeGraphExtractor;

internal sealed class UnityCompilationManifestLoader
{
    private readonly string unityProjectRootPath;
    private readonly CancellationToken cancellationToken;
    private readonly Dictionary<string, ManifestAssembly> assembliesByName;
    private readonly Dictionary<string, CSharpCompilation> compilations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PortableExecutableReference> metadataReferences =
        new(UnityProjectPaths.ProjectPathComparer);
    private readonly HashSet<string> visiting = new(StringComparer.Ordinal);

    private UnityCompilationManifestLoader(
        Manifest manifest, string unityProjectRootPath, CancellationToken cancellationToken)
    {
        this.unityProjectRootPath = unityProjectRootPath;
        this.cancellationToken = cancellationToken;
        assembliesByName = new(StringComparer.Ordinal);
        foreach (var manifestAssembly in manifest.Assemblies)
        {
            if (string.IsNullOrWhiteSpace(manifestAssembly.Name)
                || !assembliesByName.TryAdd(manifestAssembly.Name, manifestAssembly))
                throw new InvalidDataException("Manifest assembly names must be nonempty and unique.");
        }
    }

    internal static IReadOnlyList<CSharpCompilation> LoadUnityCompilationAssemblies(
        string manifestFilePath, string unityProjectRootPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(manifestFilePath),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("Unity compilation manifest is empty.");
        if (manifest.SchemaVersion != 1 || manifest.Format != "unity-code-graph-compilation"
            || manifest.AssembliesType != "Editor" || manifest.Assemblies.Length == 0)
            throw new InvalidDataException(
                "Expected an Editor Unity compilation manifest, schema version 1, with assemblies. Export it again.");
        if (!string.Equals(Path.GetFullPath(manifest.ProjectRoot), unityProjectRootPath,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidDataException("Manifest belongs to a different Unity project. Export it again.");

        ValidateUnityVersion(manifest.UnityEditorVersion, unityProjectRootPath);
        foreach (var manifestAssembly in manifest.Assemblies)
        {
            var unsupportedArguments = manifestAssembly.AdditionalCompilerArguments
                .Where(argument => !argument.StartsWith("/nowarn:", StringComparison.OrdinalIgnoreCase)
                    && !argument.StartsWith("-nowarn:", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (manifestAssembly.ResponseFiles.Length != 0 || unsupportedArguments.Length != 0)
                throw new NotSupportedException(
                    $"Unity assembly '{manifestAssembly.Name}' uses unsupported compiler inputs "
                    + $"(response files: {manifestAssembly.ResponseFiles.Length}; "
                    + $"arguments: {string.Join(", ", unsupportedArguments)}).");
        }

        var manifestLoader = new UnityCompilationManifestLoader(manifest, unityProjectRootPath, cancellationToken);
        return manifestLoader.assembliesByName.Keys.Order(StringComparer.Ordinal)
            .Select(manifestLoader.BuildUnityAssemblyCompilation).ToArray();
    }

    private static void ValidateUnityVersion(string manifestVersion, string unityProjectRootPath)
    {
        var projectVersion = ReadProjectEditorVersion(unityProjectRootPath);
        if (!string.Equals(manifestVersion, projectVersion, StringComparison.Ordinal))
            throw new InvalidDataException($"Manifest Unity version '{manifestVersion}' does not match project version "
                + $"'{projectVersion}'. Export the manifest with the project's Unity Editor version.");
    }

    internal static string ReadProjectEditorVersion(string unityProjectRootPath)
    {
        const string key = "m_EditorVersion:";
        var projectVersion = File.ReadLines(Path.Combine(unityProjectRootPath, "ProjectSettings", "ProjectVersion.txt"))
            .Select(line => line.Trim())
            .FirstOrDefault(line => line.StartsWith(key, StringComparison.Ordinal))?[key.Length..].Trim();
        if (string.IsNullOrWhiteSpace(projectVersion))
            throw new InvalidDataException("ProjectVersion.txt does not specify a Unity Editor version.");
        return projectVersion;
    }

    private CSharpCompilation BuildUnityAssemblyCompilation(string assemblyName)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (compilations.TryGetValue(assemblyName, out var existing)) return existing;
        if (!assembliesByName.TryGetValue(assemblyName, out var manifestAssembly))
            throw new InvalidDataException($"Missing Unity assembly reference: {assemblyName}");
        if (!visiting.Add(assemblyName))
            throw new InvalidDataException($"Unity assembly reference cycle: {assemblyName}");

        var references = manifestAssembly.AssemblyReferences.Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Select(name => (MetadataReference)BuildUnityAssemblyCompilation(name).ToMetadataReference())
            .Concat(LoadMetadataReferences(manifestAssembly)).ToArray();
        var compilation = CSharpCompilation.Create(
            assemblyName, LoadSourceTrees(manifestAssembly), references,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary, allowUnsafe: manifestAssembly.AllowUnsafeCode));
        compilation = UnitySourceGeneratorRunner.RunUnitySourceGenerators(
            compilation,
            manifestAssembly.RoslynAnalyzerDllPaths.Select(ResolveManifestPath).ToArray(),
            manifestAssembly.RoslynAdditionalFilePaths.Select(ResolveManifestPath).ToArray(),
            string.IsNullOrWhiteSpace(manifestAssembly.AnalyzerConfigPath)
                ? null : ResolveManifestPath(manifestAssembly.AnalyzerConfigPath),
            cancellationToken);
        compilations.Add(assemblyName, compilation);
        visiting.Remove(assemblyName);
        return compilation;
    }

    private IEnumerable<MetadataReference> LoadMetadataReferences(ManifestAssembly manifestAssembly)
    {
        var metadataReferencePaths = manifestAssembly.CompiledAssemblyReferences
            .Select(ResolveManifestPath)
            .Distinct(UnityProjectPaths.ProjectPathComparer)
            .Order(UnityProjectPaths.ProjectPathComparer);
        foreach (var metadataReferencePath in metadataReferencePaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(metadataReferencePath))
                throw new FileNotFoundException(
                    "Unity metadata reference is missing. Export the manifest again.", metadataReferencePath);
            if (!metadataReferences.TryGetValue(metadataReferencePath, out var metadataReference))
            {
                metadataReference = MetadataReference.CreateFromFile(metadataReferencePath);
                metadataReferences.Add(metadataReferencePath, metadataReference);
            }

            yield return metadataReference;
        }
    }

    private IEnumerable<SyntaxTree> LoadSourceTrees(ManifestAssembly manifestAssembly)
    {
        if (!LanguageVersionFacts.TryParse(manifestAssembly.LanguageVersion, out var languageVersion))
            throw new InvalidDataException($"Unsupported Unity language version: {manifestAssembly.LanguageVersion}");
        var parseOptions = new CSharpParseOptions(languageVersion).WithPreprocessorSymbols(manifestAssembly.Defines);
        var sourceFilePaths = manifestAssembly.SourceFiles
            .Select(ResolveManifestPath)
            .Distinct(UnityProjectPaths.ProjectPathComparer)
            .Order(UnityProjectPaths.ProjectPathComparer);
        foreach (var sourceFilePath in sourceFilePaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return CSharpSyntaxTree.ParseText(File.ReadAllText(sourceFilePath), parseOptions, sourceFilePath,
                cancellationToken: cancellationToken);
        }
    }

    private string ResolveManifestPath(string manifestPathValue) =>
        Path.GetFullPath(manifestPathValue, unityProjectRootPath);

    private sealed class Manifest
    {
        public int SchemaVersion { get; set; }
        public string Format { get; set; } = "";
        public string ProjectRoot { get; set; } = "";
        public string UnityEditorVersion { get; set; } = "";
        public string AssembliesType { get; set; } = "";
        public ManifestAssembly[] Assemblies { get; set; } = [];
    }

    private sealed class ManifestAssembly
    {
        public string Name { get; set; } = "";
        public string LanguageVersion { get; set; } = "";
        public bool AllowUnsafeCode { get; set; }
        public string[] Defines { get; set; } = [];
        public string[] SourceFiles { get; set; } = [];
        public string[] AssemblyReferences { get; set; } = [];
        public string[] CompiledAssemblyReferences { get; set; } = [];
        [System.Text.Json.Serialization.JsonRequired]
        public string[] ResponseFiles { get; set; } = [];
        [System.Text.Json.Serialization.JsonRequired]
        public string[] AdditionalCompilerArguments { get; set; } = [];
        [System.Text.Json.Serialization.JsonRequired]
        public string[] RoslynAnalyzerDllPaths { get; set; } = [];
        [System.Text.Json.Serialization.JsonRequired]
        public string[] RoslynAdditionalFilePaths { get; set; } = [];
        [System.Text.Json.Serialization.JsonRequired]
        public string AnalyzerConfigPath { get; set; } = "";
    }
}
