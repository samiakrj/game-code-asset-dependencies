using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CodeGraphExtractor;

/// <summary>
/// Keeps Roslyn results for each Unity assembly in memory. A later extraction reuses the results of an assembly
/// whose sources, settings, and references did not change. Package assemblies usually do not change between runs.
/// The cache keeps the results of the most recently analyzed project only.
/// </summary>
/// <remarks>Results depend only on an assembly and the assemblies that it references, so the reuse keeps the output identical.</remarks>
public sealed class CodeGraphCache
{
    private readonly ConcurrentDictionary<(string Project, string Assembly), AssemblyResults> entries = new();

    /// <summary>Returns the results for each compilation. Results from an earlier run are kept only when the inputs match.</summary>
    internal IReadOnlyDictionary<CSharpCompilation, AssemblyResults> GetResults(
        IReadOnlyList<CSharpCompilation> compilations, string unityProjectRootPath)
    {
        var keys = new Dictionary<Compilation, string>();
        var results = new Dictionary<CSharpCompilation, AssemblyResults>();
        // Package paths map physical files to the paths in the results, so a different mapping invalidates every assembly.
        var packagePaths = UnityProjectPackagePaths.Describe(unityProjectRootPath);
        // Keep the results of one project only. A switch to another project releases the memory of the previous one.
        foreach (var other in entries.Keys)
            if (!UnityProjectPaths.ProjectPathComparer.Equals(other.Project, unityProjectRootPath)) entries.TryRemove(other, out _);
        foreach (var compilation in compilations)
        {
            var key = packagePaths + "\n" + GetKey(compilation, keys);
            var entryKey = (unityProjectRootPath, compilation.AssemblyName!);
            if (!entries.TryGetValue(entryKey, out var entry) || entry.Key != key)
                entries[entryKey] = entry = new AssemblyResults(key);
            results.Add(compilation, entry);
        }
        return results;
    }

    /// <summary>Removes the results of every assembly of one project. Results of other projects stay.</summary>
    public void Remove(string unityProjectRootPath)
    {
        var projectPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(unityProjectRootPath));
        foreach (var key in entries.Keys)
            if (UnityProjectPaths.ProjectPathComparer.Equals(Path.TrimEndingDirectorySeparator(key.Project), projectPath))
                entries.TryRemove(key, out _);
    }

    private static string GetKey(Compilation compilation, Dictionary<Compilation, string> keys)
    {
        if (keys.TryGetValue(compilation, out var known)) return known;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Append(string value) => hash.AppendData(Encoding.UTF8.GetBytes(value + "\n"));
        Append(compilation.AssemblyName!);
        // Options compare by value. The cache lives in one process, so the hash code is stable here.
        Append(compilation.Options.GetHashCode().ToString(System.Globalization.CultureInfo.InvariantCulture));
        foreach (var syntaxTree in compilation.SyntaxTrees)
        {
            Append(syntaxTree.FilePath);
            Append(string.Join(";", syntaxTree.Options.PreprocessorSymbolNames) + ";" + ((CSharpParseOptions)syntaxTree.Options).LanguageVersion);
            hash.AppendData(syntaxTree.GetText().GetContentHash().AsSpan());
        }
        foreach (var reference in compilation.References)
        {
            if (reference is CompilationReference compilationReference) Append(GetKey(compilationReference.Compilation, keys));
            else if (reference is PortableExecutableReference { FilePath: { } path } && new FileInfo(path) is { Exists: true } file)
                Append($"{path}|{file.Length}|{file.LastWriteTimeUtc.Ticks}|{string.Join(",", reference.Properties.Aliases)}");
            else Append(reference.Display ?? "");
        }
        return keys[compilation] = Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}

/// <summary>Holds the Roslyn results of one assembly. Each stage fills its value the first time it runs.</summary>
internal sealed class AssemblyResults(string key)
{
    public string Key { get; } = key;
    public bool CompilesWithoutErrors { get; set; }
    public IReadOnlyList<CodeNode>? Nodes { get; set; }
    public IReadOnlyList<(CodeEdge[] Edges, CodeFileEdge[] FileEdges)>? Dependencies { get; set; }
    public IReadOnlyList<(SerializedCodeField[] Fields, CodeAssetLoadReference[] References)>? AssetReferences { get; set; }
}
