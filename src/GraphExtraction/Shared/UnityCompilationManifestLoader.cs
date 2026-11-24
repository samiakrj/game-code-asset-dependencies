using System.Collections.Concurrent;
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
    // Assemblies on one reference level build in parallel and share loaded metadata.
    private readonly ConcurrentDictionary<string, PortableExecutableReference> metadataReferences =
        new(UnityProjectPaths.ProjectPathComparer);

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
        var manifestLoader = new UnityCompilationManifestLoader(manifest, unityProjectRootPath, cancellationToken);
        return manifestLoader.BuildAllCompilations();
    }

    /// <summary>Builds each reference level in parallel. A level uses only compilations from lower levels.</summary>
    private IReadOnlyList<CSharpCompilation> BuildAllCompilations()
    {
        var assemblyNames = assembliesByName.Keys.Order(StringComparer.Ordinal).ToArray();
        var levels = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var assemblyName in assemblyNames) GetReferenceLevel(assemblyName, levels, new HashSet<string>(StringComparer.Ordinal));
        foreach (var level in assemblyNames.GroupBy(assemblyName => levels[assemblyName]).OrderBy(level => level.Key))
        {
            var levelNames = level.ToArray();
            var levelCompilations = ParallelWork.Map(levelNames, cancellationToken, BuildUnityAssemblyCompilation);
            for (var index = 0; index < levelNames.Length; index++) compilations.Add(levelNames[index], levelCompilations[index]);
        }
        return assemblyNames.Select(assemblyName => compilations[assemblyName]).ToArray();
    }

    private int GetReferenceLevel(string assemblyName, Dictionary<string, int> levels, HashSet<string> visiting)
    {
        if (levels.TryGetValue(assemblyName, out var level)) return level;
        if (!assembliesByName.TryGetValue(assemblyName, out var manifestAssembly))
            throw new InvalidDataException($"Missing Unity assembly reference: {assemblyName}");
        if (!visiting.Add(assemblyName))
            throw new InvalidDataException($"Unity assembly reference cycle: {assemblyName}");
        level = manifestAssembly.AssemblyReferences.Select(reference => GetReferenceLevel(reference, levels, visiting) + 1)
            .DefaultIfEmpty(0).Max();
        visiting.Remove(assemblyName);
        levels.Add(assemblyName, level);
        return level;
    }

    private static void ValidateUnityVersion(string manifestVersion, string unityProjectRootPath)
    {
        var projectVersion = UnityProjectPaths.ReadEditorVersion(unityProjectRootPath);
        if (!string.Equals(manifestVersion, projectVersion, StringComparison.Ordinal))
            throw new InvalidDataException($"Manifest Unity version '{manifestVersion}' does not match project version "
                + $"'{projectVersion}'. Export the manifest with the project's Unity Editor version.");
    }

    private CSharpCompilation BuildUnityAssemblyCompilation(string assemblyName)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var manifestAssembly = assembliesByName[assemblyName];
        var compilerArguments = ParseCompilerArguments(manifestAssembly);
        var references = manifestAssembly.AssemblyReferences.Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Select(name => (MetadataReference)compilations[name].ToMetadataReference())
            .Concat(LoadMetadataReferences(compilerArguments)).ToArray();
        var compilationOptions = compilerArguments.CompilationOptions
            .WithStrongNameProvider(new DesktopStrongNameProvider(compilerArguments.KeyFileSearchPaths));
        var compilation = CSharpCompilation.Create(
            assemblyName, LoadSourceTrees(compilerArguments), references, compilationOptions);
        compilation = UnitySourceGeneratorRunner.RunUnitySourceGenerators(
            compilation,
            compilerArguments.AnalyzerReferences.Select(reference => ResolveManifestPath(reference.FilePath))
                .Distinct(UnityProjectPaths.ProjectPathComparer).ToArray(),
            compilerArguments.AdditionalFiles.Select(file => ResolveManifestPath(file.Path))
                .Distinct(UnityProjectPaths.ProjectPathComparer).ToArray(),
            compilerArguments.AnalyzerConfigPaths.Select(ResolveManifestPath)
                .Distinct(UnityProjectPaths.ProjectPathComparer).ToArray(),
            cancellationToken);
        return IncludeGeneratedSourceFiles(compilation, compilerArguments);
    }

    private CSharpCompilation IncludeGeneratedSourceFiles(CSharpCompilation compilation, CSharpCommandLineArguments compilerArguments)
    {
        var originalPaths = compilerArguments.SourceFiles.Select(file => ResolveManifestPath(file.Path)).ToHashSet(UnityProjectPaths.ProjectPathComparer);
        foreach (var tree in compilation.SyntaxTrees.Where(tree => !originalPaths.Contains(tree.FilePath)).ToArray())
        {
            var relativePath = tree.FilePath.Replace('\\', '/');
            if (Path.IsPathRooted(relativePath) || relativePath.Split('/').Any(part => part is "." or ".." or ""))
                throw new InvalidDataException("A source generator returned an invalid source path.");
            var generatedRoot = Path.Combine(UnityProjectPaths.GetDataDirectory(unityProjectRootPath), "GeneratedSources");
            var outputPath = Path.GetFullPath(Path.Combine(generatedRoot, compilation.AssemblyName!, relativePath));
            if (!UnityProjectPackagePaths.IsContainedPath(Path.GetRelativePath(generatedRoot, outputPath)))
                throw new InvalidDataException("A generated source path escapes the generated-source directory.");
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
            File.WriteAllText(outputPath, tree.GetText(cancellationToken).ToString());
            compilation = compilation.ReplaceSyntaxTree(tree, tree.WithFilePath(outputPath));
        }
        return compilation;
    }

    private CSharpCommandLineArguments ParseCompilerArguments(ManifestAssembly manifestAssembly)
    {
        // Parse Unity's settings first, followed by response files and additional compiler arguments.
        var arguments = new List<string>
        {
            "/target:library",
            $"/out:{manifestAssembly.Name}.dll",
            "/nostdlib+",
            $"/langversion:{manifestAssembly.LanguageVersion}",
            manifestAssembly.AllowUnsafeCode ? "/unsafe+" : "/unsafe-"
        };
        if (manifestAssembly.Defines.Length != 0)
            arguments.Add($"/define:{string.Join(";", manifestAssembly.Defines)}");
        arguments.AddRange(manifestAssembly.SourceFiles.Select(path => $"\"{ResolveManifestPath(path)}\""));
        arguments.AddRange(manifestAssembly.CompiledAssemblyReferences
            .Select(path => $"/reference:\"{ResolveManifestPath(path)}\""));
        arguments.AddRange(manifestAssembly.RoslynAnalyzerDllPaths
            .Select(path => $"/analyzer:\"{ResolveManifestPath(path)}\""));
        arguments.AddRange(manifestAssembly.RoslynAdditionalFilePaths
            .Select(path => $"/additionalfile:\"{ResolveManifestPath(path)}\""));
        if (!string.IsNullOrWhiteSpace(manifestAssembly.AnalyzerConfigPath))
            arguments.Add($"/analyzerconfig:\"{ResolveManifestPath(manifestAssembly.AnalyzerConfigPath)}\"");
        arguments.AddRange(manifestAssembly.ResponseFiles.Select(path => $"@\"{ResolveManifestPath(path)}\""));
        arguments.AddRange(manifestAssembly.AdditionalCompilerArguments);

        var referenceDirectories = manifestAssembly.CompiledAssemblyReferences
            .Select(path => Path.GetDirectoryName(ResolveManifestPath(path)))
            .Distinct(UnityProjectPaths.ProjectPathComparer);
        var compilerArguments = CSharpCommandLineParser.Default.Parse(
            arguments, unityProjectRootPath, sdkDirectory: null,
            additionalReferenceDirectories: string.Join(";", referenceDirectories));
        var errors = compilerArguments.Errors.Where(error => error.Severity == DiagnosticSeverity.Error)
            .Take(10).ToArray();
        if (errors.Length != 0)
            throw new InvalidDataException($"Invalid compiler inputs for Unity assembly '{manifestAssembly.Name}':"
                + Environment.NewLine + string.Join(Environment.NewLine, errors.Select(error => error.ToString())));
        return compilerArguments;
    }

    private IEnumerable<MetadataReference> LoadMetadataReferences(CSharpCommandLineArguments compilerArguments)
    {
        foreach (var reference in compilerArguments.MetadataReferences.Distinct())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var metadataReferencePath = ResolveManifestPath(reference.Reference);
            if (!File.Exists(metadataReferencePath))
                metadataReferencePath = compilerArguments.ReferencePaths
                    .Select(directory => Path.GetFullPath(reference.Reference, directory))
                    .FirstOrDefault(File.Exists)
                    ?? throw new FileNotFoundException(
                        "Unity metadata reference is missing. Export the manifest again.", reference.Reference);
            var metadataReference = metadataReferences.GetOrAdd(metadataReferencePath, path => MetadataReference.CreateFromFile(path));
            yield return metadataReference.WithProperties(reference.Properties);
        }
    }

    private SyntaxTree[] LoadSourceTrees(CSharpCommandLineArguments compilerArguments)
    {
        var sourceFilePaths = compilerArguments.SourceFiles.Select(file => ResolveManifestPath(file.Path))
            .Distinct(UnityProjectPaths.ProjectPathComparer)
            .Order(UnityProjectPaths.ProjectPathComparer).ToArray();
        return ParallelWork.Map(sourceFilePaths, cancellationToken, sourceFilePath => CSharpSyntaxTree.ParseText(
            File.ReadAllText(sourceFilePath, compilerArguments.Encoding ?? System.Text.Encoding.UTF8),
            compilerArguments.ParseOptions, sourceFilePath, cancellationToken: cancellationToken));
    }

    private string ResolveManifestPath(string manifestPathValue) =>
        UnityProjectPaths.ResolveProjectFilePath(unityProjectRootPath, manifestPathValue);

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
