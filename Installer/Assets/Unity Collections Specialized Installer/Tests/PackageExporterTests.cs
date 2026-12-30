/*
┌────────────────────────────────────────────────────────────────────────────┐
│  Unity Collections Specialized                                             │
│  Custom-made third-party package — not affiliated with or endorsed by      │
│  Unity Technologies.                                                       │
│  Repository: https://github.com/Saesentsessis/Unity-Collections-Specialized│
└────────────────────────────────────────────────────────────────────────────┘
*/
using System.Linq;
using NUnit.Framework;

namespace Saesentsessis.Collections.Installer.Tests
{
    public class PackageExporterTests
    {
        const string PackagePath = "Assets/Unity Collections Specialized Installer/";

        [Test]
        public void ExportedPaths_AreTheInstallerWithoutItsTests()
        {
            var paths = PackageExporter.GetExportedPaths();

            CollectionAssert.IsSubsetOf(
                new[] { "Installer.cs", "Installer.Manifest.cs", "SimpleJSON.cs", "Saesentsessis.Collections.Installer.asmdef" }.Select(name => PackagePath + name), paths);
            Assert.IsEmpty(paths.Where(path => path.StartsWith(PackagePath + "Tests")));
        }
    }
}
