using System;
using UnityEngine;
using UnityEngine.Splines;

namespace TerrainAuthoring
{
    public enum TerrainScatterMode { Brush, Corridor, FilledLoop }

    /// <summary>Passive region source; curves use the same Unity Splines backend as paths and water.</summary>
    [DisallowMultipleComponent, AddComponentMenu("Terrain Authoring/Terrain Scatter Region")]
    public sealed class TerrainScatterRegion : MonoBehaviour
    {
        public TerrainScatterOwner Owner;
        public TerrainScatterProfile Profile;
        public TerrainScatterMode Mode;
        [HideInInspector] public string LayoutId = Guid.NewGuid().ToString("N");
        public int Seed = 1947;
        [Min(0)] public float DensityMultiplier = 1;
        [Min(.01f), Tooltip("Full corridor width in terrain-local units.")] public float Width = 4;
        [Min(0), Tooltip("Soft edge distance inside the corridor or filled loop.")] public float EdgeFalloff;
        [HideInInspector] public TerrainScatterMask Mask = new TerrainScatterMask();
        public SplineContainer Container => GetComponent<SplineContainer>();
    }
}
