using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace GameCodeAssetDependencies.Editor
{
    public static class UnityCompilationManifestExporter
    {
        private const string DefaultManifestRelativePath =
            "Library/CodeGraphExtractor/unity-compilation-manifest.unity-code-graph.json";

        [MenuItem("Tools/Code Graph/Export Unity Compilation Manifest")]
        public static void ExportCompilationManifest()
        {
            var unityProjectRootPath = Directory.GetParent(Application.dataPath).FullName;
            var manifestOutputPath = GetManifestOutputPath(unityProjectRootPath);
            Directory.CreateDirectory(Path.GetDirectoryName(manifestOutputPath));

            var unityAssemblies = CompilationPipeline.GetAssemblies(AssembliesType.Editor)
                .OrderBy(unityAssembly => unityAssembly.name, StringComparer.Ordinal)
                .ToArray();
            var manifest = new UnityCompilationManifest
            {
                schemaVersion = 1,
                format = "unity-code-graph-compilation",
                projectRoot = unityProjectRootPath,
                unityEditorVersion = Application.unityVersion,
                assembliesType = "Editor",
                assemblies = unityAssemblies
                    .Select(unityAssembly => CreateAssemblyManifest(unityAssembly, unityProjectRootPath))
                    .ToArray()
            };

            File.WriteAllText(manifestOutputPath, JsonUtility.ToJson(manifest, true));
            Debug.Log("Unity code graph manifest exported to " + manifestOutputPath);
            var commandLineArguments = Environment.GetCommandLineArgs();
            var assetGraphArgumentIndex = Array.IndexOf(commandLineArguments, "-codeAssetGraphInput");
            if (assetGraphArgumentIndex >= 0)
            {
                if (assetGraphArgumentIndex + 1 >= commandLineArguments.Length)
                    throw new ArgumentException("-codeAssetGraphInput requires an asset scan JSON path.");
                UnityCodeAssetReferenceExporter.ExportReferenceData(commandLineArguments[assetGraphArgumentIndex + 1]);
            }
            if (!Application.isBatchMode)
            {
                EditorUtility.DisplayDialog(
                    "Code Graph Manifest",
                    "Unity compilation inputs exported to:\n" + manifestOutputPath,
                    "OK");
            }
        }

        private static UnityCompilationAssembly CreateAssemblyManifest(
            Assembly unityAssembly, string unityProjectRootPath)
        {
            return new UnityCompilationAssembly
            {
                name = unityAssembly.name,
                languageVersion = unityAssembly.compilerOptions.LanguageVersion ?? string.Empty,
                allowUnsafeCode = unityAssembly.compilerOptions.AllowUnsafeCode,
                defines = unityAssembly.defines.OrderBy(value => value, StringComparer.Ordinal).ToArray(),
                sourceFiles = unityAssembly.sourceFiles
                    .Select(path => MakeProjectRelativePathWhenPossible(unityProjectRootPath, path))
                    .OrderBy(path => path, StringComparer.Ordinal).ToArray(),
                assemblyReferences = unityAssembly.assemblyReferences
                    .Select(reference => reference.name)
                    .OrderBy(name => name, StringComparer.Ordinal).ToArray(),
                compiledAssemblyReferences = unityAssembly.compiledAssemblyReferences
                    .Select(Path.GetFullPath)
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray(),
                responseFiles = unityAssembly.compilerOptions.ResponseFiles ?? Array.Empty<string>(),
                additionalCompilerArguments = unityAssembly.compilerOptions.AdditionalCompilerArguments
                    ?? Array.Empty<string>(),
                roslynAnalyzerDllPaths = unityAssembly.compilerOptions.RoslynAnalyzerDllPaths ?? Array.Empty<string>(),
                roslynAdditionalFilePaths = (unityAssembly.compilerOptions.RoslynAdditionalFilePaths
                    ?? Array.Empty<string>())
                    .Select(path => MakeProjectRelativePathWhenPossible(unityProjectRootPath, path)).ToArray(),
                analyzerConfigPath = string.IsNullOrWhiteSpace(unityAssembly.compilerOptions.AnalyzerConfigPath)
                    ? string.Empty
                    : MakeProjectRelativePathWhenPossible(
                        unityProjectRootPath, unityAssembly.compilerOptions.AnalyzerConfigPath)
            };
        }

        private static string GetManifestOutputPath(string unityProjectRootPath)
        {
            var commandLineArguments = Environment.GetCommandLineArgs();
            for (var index = 0; index < commandLineArguments.Length - 1; index++)
            {
                if (commandLineArguments[index] == "-codeGraphManifestOutput")
                {
                    var requestedManifestOutputPath = commandLineArguments[index + 1];
                    return Path.IsPathRooted(requestedManifestOutputPath)
                        ? Path.GetFullPath(requestedManifestOutputPath)
                        : Path.GetFullPath(Path.Combine(unityProjectRootPath, requestedManifestOutputPath));
                }
            }

            return Path.GetFullPath(Path.Combine(unityProjectRootPath, DefaultManifestRelativePath));
        }

        private static string MakeProjectRelativePathWhenPossible(string unityProjectRootPath, string sourceFilePath)
        {
            if (string.IsNullOrWhiteSpace(sourceFilePath))
            {
                return string.Empty;
            }

            var fullSourceFilePath = Path.GetFullPath(sourceFilePath);
            var projectRelativePath = Path.GetRelativePath(unityProjectRootPath, fullSourceFilePath);
            var parentPrefix = ".." + Path.DirectorySeparatorChar;
            if (projectRelativePath == ".." || projectRelativePath.StartsWith(parentPrefix, StringComparison.Ordinal))
            {
                return fullSourceFilePath;
            }

            return projectRelativePath.Replace(Path.DirectorySeparatorChar, '/');
        }
    }

    [Serializable]
    internal sealed class UnityCompilationManifest
    {
        public int schemaVersion;
        public string format;
        public string projectRoot;
        public string unityEditorVersion;
        public string assembliesType;
        public UnityCompilationAssembly[] assemblies;
    }

    [Serializable]
    internal sealed class UnityCompilationAssembly
    {
        public string name;
        public string languageVersion;
        public bool allowUnsafeCode;
        public string[] defines;
        public string[] sourceFiles;
        public string[] assemblyReferences;
        public string[] compiledAssemblyReferences;
        public string[] responseFiles;
        public string[] additionalCompilerArguments;
        public string[] roslynAnalyzerDllPaths;
        public string[] roslynAdditionalFilePaths;
        public string analyzerConfigPath;
    }
}
