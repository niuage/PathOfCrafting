using UnityEngine;
namespace TerrainAuthoring.Editor
{
    public struct TerrainSurfaceHit { public Vector3 point,normal;public Vector2Int chunk; }
    public static class TerrainSurfacePicker
    {
        public static bool Raycast(MeshTerrain t,Ray world,out Vector3 point)
        {
            bool found=RaycastSurface(t,world,out var hit);point=hit.point;return found;
        }
        public static bool RaycastSurface(MeshTerrain t,Ray world,out TerrainSurfaceHit hit)
        {
            using(var lookup=t?t.UseChunkLookup():default)
            using(var timing=TerrainPerformance.Measure(TerrainWorkPhase.Picking))
            {
            hit=default;if(!t||!t.Cache)return false;float closest=float.PositiveInfinity;
            Vector3 origin=t.transform.InverseTransformPoint(world.origin),direction=t.transform.InverseTransformDirection(world.direction).normalized;
            foreach(var chunk in t.Cache.chunks)
            {
                if(!chunk.mesh || t.Find(chunk.coordinate)==null)continue;
                var offset=new Vector3(chunk.coordinate.x*t.Stride.x*t.cellSize.x,0,chunk.coordinate.y*t.Stride.y*t.cellSize.y);
                var ray=new Ray(origin-offset,direction);if(!chunk.mesh.bounds.IntersectRay(ray))continue;
                if(chunk.picking==null||!chunk.picking.IsCurrent(chunk.mesh))
                {chunk.ReleasePicking();chunk.picking=new TerrainPickingCache(chunk.mesh);}
                if(chunk.picking.Raycast(ray,closest,out var point,out var normal,out float distance))
                {closest=distance;hit=new TerrainSurfaceHit{point=point+offset,normal=normal,chunk=chunk.coordinate};}
            }
            return !float.IsPositiveInfinity(closest);

            }
        }
    }
}
