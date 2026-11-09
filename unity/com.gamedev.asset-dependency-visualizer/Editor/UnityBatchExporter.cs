using System;
using System.IO;
using UnityEngine;

namespace GameCodeAssetDependencies.Editor
{
    /// <summary>
    /// Command-line entry point used by the .NET CLI and Analysis API to export project data without the Editor UI:
    /// <c>Unity -batchmode -quit -projectPath PROJECT -executeMethod GameCodeAssetDependencies.Editor.UnityBatchExporter.Export</c>
    /// followed by any of <c>-assetGraphOutput PATH</c>, <c>-codeGraphManifestOutput PATH</c>, and <c>-codeAssetGraphInput PATH</c>.
    /// The asset graph is written first, so one Editor launch can export a scan and the reference data linked to it.
    /// </summary>
    public static class UnityBatchExporter
    {
        public static void Export()
        {
            var assetGraphOutputPath = GetCommandLinePath("-assetGraphOutput");
            var compilationManifestOutputPath = GetCommandLinePath("-codeGraphManifestOutput");
            var codeAssetGraphInputPath = GetCommandLinePath("-codeAssetGraphInput");
            if (assetGraphOutputPath == null && compilationManifestOutputPath == null && codeAssetGraphInputPath == null)
                throw new ArgumentException("Pass at least one of -assetGraphOutput, -codeGraphManifestOutput, or -codeAssetGraphInput.");
            ExportProjectData(assetGraphOutputPath, compilationManifestOutputPath, codeAssetGraphInputPath);
        }

        public static void ExportProjectData(string assetGraphOutputPath, string compilationManifestOutputPath, string codeAssetGraphInputPath)
        {
            if (assetGraphOutputPath != null)
                ScanDependencies.WriteAssetGraph(ScanDependencies.ScanProjectAssets(), assetGraphOutputPath);
            if (compilationManifestOutputPath != null)
                UnityCompilationManifestExporter.WriteCompilationManifest(compilationManifestOutputPath);
            if (codeAssetGraphInputPath != null)
                UnityCodeAssetReferenceExporter.ExportReferenceData(codeAssetGraphInputPath);
        }

        private static string GetCommandLinePath(string argumentName)
        {
            var commandLineArguments = Environment.GetCommandLineArgs();
            var argumentIndex = Array.IndexOf(commandLineArguments, argumentName);
            if (argumentIndex < 0) return null;
            if (argumentIndex + 1 >= commandLineArguments.Length) throw new ArgumentException(argumentName + " requires a path.");
            var projectRootPath = Directory.GetParent(Application.dataPath).FullName;
            return Path.GetFullPath(Path.Combine(projectRootPath, commandLineArguments[argumentIndex + 1]));
        }
    }
}
