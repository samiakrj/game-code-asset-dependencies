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
            var manifestOutputPath = Path.GetFullPath(Path.Combine(unityProjectRootPath, DefaultManifestRelativePath));
            WriteCompilationManifest(manifestOutputPath);
            if (!Application.isBatchMode)
            {
                EditorUtility.DisplayDialog(
                    "Code Graph Manifest",
                    "Unity compilation inputs exported to:\n" + manifestOutputPath,
                    "OK");
            }
        }

        /// <summary>Writes the active Editor compilation inputs; batch callers use <see cref="UnityBatchExporter"/>.</summary>
        public static void WriteCompilationManifest(string manifestOutputPath)
        {
            var unityProjectRootPath = Directory.GetParent(Application.dataPath).FullName;
            Directory.CreateDirectory(Path.GetDirectoryName(manifestOutputPath));

            var unityAssemblies = CompilationPipeline.GetAssemblies(AssembliesType.Editor)
                .OrderBy(unityAssembly => unityAssembly.name, StringComparer.Ordinal)
                .ToArray();


            // foreach (var assembly in unityAssemblies)
            //     {
            //         foreach (var responseFile in assembly.compilerOptions.ResponseFiles)
            //         {
            //             Debug.Log($"Assembly: {assembly.name}");
            //             Debug.Log($"Response file: {responseFile}");
            //             Debug.Log($"File exists: {File.Exists(responseFile)}");
            //             Debug.Log($"GetFullPath: {Path.GetFullPath(responseFile)}");

            //         }
            //     }

            var manifest = new UnityCompilationManifest
            {
                schemaVersion = 1,
                format = "unity-code-graph-compilation",
                projectRoot = unityProjectRootPath,
                unityEditorVersion = Application.unityVersion,
                assembliesType = "Editor",
                activeBuildTarget = EditorUserBuildSettings.activeBuildTarget.ToString(),
                packages = UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages().Select(package => new UnityPackagePath
                {
                    assetPath = package.assetPath, resolvedPath = package.resolvedPath
                }).OrderBy(package => package.assetPath, StringComparer.Ordinal).ToArray(),
                assemblies = unityAssemblies
                    .Select(unityAssembly => CreateAssemblyManifest(unityAssembly, unityProjectRootPath))
                    .ToArray()
            };

            File.WriteAllText(manifestOutputPath, JsonUtility.ToJson(manifest, true));
            Debug.Log("Unity code graph manifest exported to " + manifestOutputPath);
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
                responseFiles = unityAssembly.compilerOptions.ResponseFiles?.Select((string path) => Path.GetFullPath(path)).ToArray()
                    ?? Array.Empty<string>(),
                additionalCompilerArguments = unityAssembly.compilerOptions.AdditionalCompilerArguments
                    ?? Array.Empty<string>(),
                roslynAnalyzerDllPaths = unityAssembly.compilerOptions.RoslynAnalyzerDllPaths?.Select((string path) => Path.GetFullPath(path)).ToArray()
                    ?? Array.Empty<string>(),
                roslynAdditionalFilePaths = (unityAssembly.compilerOptions.RoslynAdditionalFilePaths?.Select((string path) => Path.GetFullPath(path)).ToArray()
                    ?? Array.Empty<string>())
                    .Select(path => MakeProjectRelativePathWhenPossible(unityProjectRootPath, path)).ToArray(),
                analyzerConfigPath = string.IsNullOrWhiteSpace(unityAssembly.compilerOptions.AnalyzerConfigPath)
                    ? string.Empty
                    : MakeProjectRelativePathWhenPossible(
                        unityProjectRootPath, unityAssembly.compilerOptions.AnalyzerConfigPath)
            };
        }

        private static string MakeProjectRelativePathWhenPossible(string unityProjectRootPath, string sourceFilePath)
        {
            if (string.IsNullOrWhiteSpace(sourceFilePath))
            {
                return string.Empty;
            }

            var assetPath = UnityProjectFilePaths.GetAssetPath(sourceFilePath);
            if (assetPath.StartsWith("Assets/", StringComparison.Ordinal) || assetPath.StartsWith("Packages/", StringComparison.Ordinal)) return assetPath;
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
        public string activeBuildTarget;
        public UnityCompilationAssembly[] assemblies;
        public UnityPackagePath[] packages;
    }

    [Serializable] internal sealed class UnityPackagePath { public string assetPath; public string resolvedPath; }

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
