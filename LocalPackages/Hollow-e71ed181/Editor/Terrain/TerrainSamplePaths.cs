using System;
using UnityEditor;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace TerrainAuthoring.Editor
{
    public static class TerrainSamplePaths
    {
        const string PackageRoot = "Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering";
        const string MarkerGuid = "b5221880a6320415e83c23c053c73a39";
        const string MarkerSuffix = "/TerrainReference/README.md";

        public static string Root
        {
            get
            {
                string marker = AssetDatabase.GUIDToAssetPath(MarkerGuid);
                if (marker.StartsWith("Assets/", StringComparison.Ordinal) && marker.EndsWith(MarkerSuffix, StringComparison.Ordinal))
                    return marker.Substring(0, marker.Length - MarkerSuffix.Length);

                var package = PackageInfo.FindForAssetPath(PackageRoot + "/package.json");
                if (package == null) throw new InvalidOperationException("3D Pixel Art Studio - Terrain & Rendering is not registered with Package Manager.");
                return "Assets/Samples/" + package.displayName + "/" + package.version + "/Showcases";
            }
        }
    }
}
