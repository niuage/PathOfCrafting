using UnityEngine;

namespace PixelDemo.Atmosphere
{
    [CreateAssetMenu(menuName = "Pixel Demo/Foliage Surface Bake", fileName = "Foliage Surface Bake")]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
    public sealed class PixelTreeBake : ScriptableObject
    {
        public Mesh canopySurface;
        public Material leafMaterial;
        [Min(1)] public int targetCount = 2400;
        [Min(.01f)] public float minimumSpacing = .1f;
        public int seed = 1947;
        [Min(.01f)] public float cardSize = .52f;
        [Range(0, .5f)] public float maximumWind = .12f;
        [HideInInspector] public Mesh bakedLeaves;
        [HideInInspector] public int achievedCount;
    }
}
