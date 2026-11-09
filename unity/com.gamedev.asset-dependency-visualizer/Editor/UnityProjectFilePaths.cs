using System;
using System.IO;
using System.Linq;
using UnityEditor.PackageManager;
using UnityEngine;

namespace GameCodeAssetDependencies.Editor
{
    internal static class UnityProjectFilePaths
    {
        internal static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName;

        internal static string GetAssetPath(string filePath)
        {
            var physicalPath = Path.GetFullPath(filePath);
            var relative = Path.GetRelativePath(ProjectRoot, physicalPath).Replace('\\', '/');
            if (relative.StartsWith("Assets/", StringComparison.Ordinal) || relative.StartsWith("Packages/", StringComparison.Ordinal)) return relative;
            foreach (var package in PackageInfo.GetAllRegisteredPackages().OrderByDescending(package => package.resolvedPath.Length))
            {
                var packageRelative = Path.GetRelativePath(package.resolvedPath, physicalPath);
                if (IsContainedPath(packageRelative)) return package.assetPath + "/" + packageRelative.Replace('\\', '/');
            }
            return relative;
        }

        internal static string GetPhysicalPath(string assetPath)
        {
            if (!assetPath.StartsWith("Packages/", StringComparison.Ordinal)) return Path.GetFullPath(assetPath, ProjectRoot);
            var package = PackageInfo.FindForAssetPath(assetPath);
            return package == null ? Path.GetFullPath(assetPath, ProjectRoot)
                : Path.GetFullPath(assetPath[(package.assetPath.Length + 1)..], package.resolvedPath);
        }

        private static bool IsContainedPath(string path) => !Path.IsPathRooted(path) && path != ".."
            && !path.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && !path.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
    }
}
