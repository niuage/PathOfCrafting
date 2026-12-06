using System;
using System.IO;
using System.Linq;
using UnityEditor;
namespace TerrainAuthoring.Editor
{
    public static class TerrainPackageChecks
    {
        public static void Run()
        {
            const string root = "Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering";
            var roots = new[] { root + "/Runtime", root + "/Editor" };
            var assets = AssetDatabase.FindAssets("", roots).Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => !AssetDatabase.IsValidFolder(path)).ToArray();
            var external = AssetDatabase.GetDependencies(assets, true)
                .Where(path => path.StartsWith("Assets/", StringComparison.Ordinal)).Distinct().ToArray();
            TerrainValidation.Require(external.Length == 0, "UPM core depends on project assets: " + string.Join(", ", external));
            TerrainValidation.Require(TerrainPackageFiles.Exists(root + "/package.json"), "UPM manifest included");
            TerrainValidation.Require(TerrainPackageFiles.Exists(root + "/Runtime/Terrain/Resources/TerrainAuthoring/SourceLicense.txt") &&
                TerrainPackageFiles.Exists(root + "/Runtime/Terrain/ThirdParty/LICENSE.txt") && TerrainPackageFiles.Exists(root + "/Third Party Notices.md"), "Bundled licenses included");
            TerrainValidation.Require(TerrainPackageFiles.DirectoryExists(root + "/Samples~/Showcases"), "Optional sample templates included");
            TerrainValidation.Require(!EditorApplication.isPlaying, "Package validation requires stopped Play Mode");
            Directory.CreateDirectory("Temp");
            File.WriteAllText("Temp/TerrainPackage.txt", "PASS; UPM core is independent of Assets; manifest, samples and licenses included; Play Mode stopped: True");
        }
    }
}
