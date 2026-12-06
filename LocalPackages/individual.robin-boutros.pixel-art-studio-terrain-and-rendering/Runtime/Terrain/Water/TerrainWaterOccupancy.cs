using System.Collections.Generic;
using UnityEngine;

namespace TerrainAuthoring
{
    /// <summary>Derived visibility only. Authored grass rules and baked placements are retained.</summary>
    public static class TerrainWaterOccupancy
    {
        // A root must be at least one millimetre below the configured grass depth.
        public const float SubmergenceTolerance = .001f;

        public static int Signature(MeshTerrain terrain)=>Signature(terrain,null);
        internal static int Signature(MeshTerrain terrain,Rect? rootBounds)
        {
            unchecked
            {
                int hash=17;
                foreach(var body in WaterSurface.ActiveSurfaces)
                {
                    if(!body||!body.SharesWorld(terrain)||!body.TryGetOccupancyBounds(out var bounds))continue;
                    if(rootBounds.HasValue)
                    {
                        var roots=rootBounds.Value;const float tolerance=.00001f;
                        if(bounds.xMax<roots.xMin-tolerance||bounds.xMin>roots.xMax+tolerance||bounds.yMax<roots.yMin-tolerance||bounds.yMin>roots.yMax+tolerance)continue;
                    }
                    hash=hash*31+body.GetEntityId().GetHashCode();hash=hash*31+(int)body.OccupancyRevision;
                    hash=hash*31+body.GrassCutoffLevel.GetHashCode();
                }
                return hash;
            }
        }

        // A synchronous batch owns this short-lived list. Resolve Unity object ownership once,
        // then keep the exact public point-query semantics for each root.
        internal static void CollectBodies(MeshTerrain terrain,List<WaterSurface> bodies)
        {
            bodies.Clear();
            foreach(var body in WaterSurface.ActiveSurfaces)
                if(body&&body.SharesWorld(terrain)&&body.TryGetOccupancyBounds(out _))bodies.Add(body);
        }
        internal static bool IsSubmerged(List<WaterSurface> bodies,Vector3 worldRoot)
        {
            for(int i=0;i<bodies.Count;i++)
                if(worldRoot.y<bodies[i].GrassCutoffLevel&&bodies[i].Contains(worldRoot))return true;
            return false;
        }

        public static bool IsSubmerged(MeshTerrain terrain, Vector3 worldRoot)
        {
            foreach (var body in WaterSurface.ActiveSurfaces)
                if (body && body.SharesWorld(terrain) && body.isActiveAndEnabled &&
                    worldRoot.y < body.GrassCutoffLevel && body.Contains(worldRoot)) return true;
            return false;
        }
    }
}
