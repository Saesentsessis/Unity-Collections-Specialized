/*
┌────────────────────────────────────────────────────────────────────────────┐
│  Unity Collections Specialized                                             │
│  Custom-made third-party package — not affiliated with or endorsed by      │
│  Unity Technologies.                                                       │
│  Repository: https://github.com/Saesentsessis/Unity-Collections-Specialized│
└────────────────────────────────────────────────────────────────────────────┘
*/
#nullable enable
using UnityEngine;
using UnityEditor;
using System;
using System.IO;
using System.Linq;

namespace Saesentsessis.Collections.Installer
{
    public static class PackageExporter
    {
        const string PackagePath = "Assets/Unity Collections Specialized Installer";

        public static void ExportPackage()
        {
            var outputPath = "build/Unity-Collections-Specialized-Installer.unitypackage";

            // Ensure build directory exists
            var buildDir = Path.GetDirectoryName(outputPath);
            if (!Directory.Exists(buildDir))
            {
                Directory.CreateDirectory(buildDir);
            }

            // Export the package
            AssetDatabase.ExportPackage(GetExportedPaths(), outputPath, ExportPackageOptions.Default);

            Debug.Log($"Package exported to: {outputPath}");
        }

        /// <summary>
        /// Everything but the tests. Without the Unity Test Framework they don't compile, and then Unity doesn't run the installer.
        /// </summary>
        internal static string[] GetExportedPaths()
        {
            const string testsPath = PackagePath + "/Tests";

            return AssetDatabase.FindAssets(string.Empty, new[] { PackagePath })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => path != testsPath && !path.StartsWith(testsPath + "/", StringComparison.Ordinal))
                .Distinct()
                .ToArray();
        }
    }
}