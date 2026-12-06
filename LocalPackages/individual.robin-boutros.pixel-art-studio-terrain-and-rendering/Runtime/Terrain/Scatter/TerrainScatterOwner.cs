using System;
using System.Collections.Generic;
using UnityEngine;

namespace TerrainAuthoring
{
    public enum TerrainScatterStatus { Stale, Current, Error }

    /// <summary>Persistent authored intent and the last complete ordinary-prefab population. No runtime solver.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(MeshTerrain))]
    [AddComponentMenu("Terrain Authoring/Terrain Scatter Owner")]
    public sealed class TerrainScatterOwner : MonoBehaviour
    {
        public const int GeneratorVersion = 1;
        [HideInInspector] public string OwnershipId = Guid.NewGuid().ToString("N");
        [HideInInspector] public List<TerrainScatterRegion> Regions = new List<TerrainScatterRegion>();
        [HideInInspector] public Transform PropsRoot, DetachedRoot;
        [HideInInspector] public TerrainScatterMask ExclusionMask = new TerrainScatterMask();
        [Tooltip("Only objects in this terrain's scene and on these layers block scattering.")]
        public LayerMask ObstacleLayers = -1;
        [Min(1)] public int CandidateBudget = 250000;
        [Min(1)] public int InstanceBudget = 5000;
        [Min(1)] public int ComparisonBudget = 5000000;
        [HideInInspector] public TerrainScatterStatus Status = TerrainScatterStatus.Stale;
        [HideInInspector] public string StatusMessage = "Regenerate to place this terrain's props.";
        [HideInInspector] public string CompletedSignature;
        [HideInInspector] public int CandidateCount, PlacementCount, SurfaceRejected, FilterRejected, ObstacleRejected, SpacingRejected;
        public MeshTerrain Terrain => GetComponent<MeshTerrain>();

        public bool HasSupportedTransform(out string error)
        {
            var m = transform.localToWorldMatrix;
            var x = (Vector3)m.GetColumn(0); var y = (Vector3)m.GetColumn(1); var z = (Vector3)m.GetColumn(2);
            float scale = x.magnitude;
            bool valid = Finite(scale) && scale > 0 && Finite(y.magnitude) && Finite(z.magnitude) &&
                Mathf.Abs(y.magnitude-scale) <= scale*.0001f && Mathf.Abs(z.magnitude-scale) <= scale*.0001f &&
                Mathf.Abs(Vector3.Dot(x,y)) <= scale*scale*.0001f && Mathf.Abs(Vector3.Dot(x,z)) <= scale*scale*.0001f &&
                Mathf.Abs(Vector3.Dot(y,z)) <= scale*scale*.0001f && m.determinant > 0;
            for (int i=0;i<16;i++) valid &= Finite(m[i]);
            error = valid ? null : "Scatter requires a positive uniform terrain scale without shear. Check the terrain and its parents.";
            return valid;
        }
        static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
    }
}
