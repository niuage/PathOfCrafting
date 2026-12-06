using System.IO;
using UnityEditor.PackageManager;

namespace TerrainAuthoring.Editor
{
    // AssetDatabase accepts virtual Packages paths. System.IO needs the resolved
    // location for Git, registry and local packages stored outside the project.
    public static class TerrainPackageFiles
    {
        public static string Resolve(string path)
        {
            const string root = "Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering";
            if (path != root && !path.StartsWith(root + "/", System.StringComparison.Ordinal)) return path;
            var info = PackageInfo.FindForAssetPath(root + "/package.json");
            if (info == null) throw new DirectoryNotFoundException("3D Pixel Art Studio - Terrain & Rendering is not registered with Package Manager.");
            return info.resolvedPath + path.Substring(root.Length);
        }
        public static byte[] ReadAllBytes(string path) => File.ReadAllBytes(Resolve(path));
        public static string ReadAllText(string path) => File.ReadAllText(Resolve(path));
        public static FileStream OpenRead(string path) => File.OpenRead(Resolve(path));
        public static bool Exists(string path) => File.Exists(Resolve(path));
        public static bool DirectoryExists(string path) => Directory.Exists(Resolve(path));
    }
}
