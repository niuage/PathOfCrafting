// Independent pre-cache triangle picker used as a correctness oracle.
using UnityEngine;
namespace TerrainAuthoring.Editor
{
    internal static class TerrainReferencePicker
    {
        public static bool Raycast(MeshTerrain t,Ray world,out Vector3 point)
        {
            bool found=RaycastSurface(t,world,out var hit);point=hit.point;return found;
        }
        public static bool RaycastSurface(MeshTerrain t,Ray world,out TerrainSurfaceHit hit)
        {
            using(var timing=TerrainPerformance.Measure(TerrainWorkPhase.Picking))
            {
            hit=default;if(!t||!t.Cache)return false;float closest=float.PositiveInfinity;
            Vector3 origin=t.transform.InverseTransformPoint(world.origin),direction=t.transform.InverseTransformDirection(world.direction).normalized;
            foreach(var chunk in t.Cache.chunks)
            {
                if(!chunk.mesh || t.Find(chunk.coordinate)==null)continue;
                var offset=new Vector3(chunk.coordinate.x*t.Stride.x*t.cellSize.x,0,chunk.coordinate.y*t.Stride.y*t.cellSize.y);
                var ray=new Ray(origin-offset,direction);if(!chunk.mesh.bounds.IntersectRay(ray))continue;
                var vertices=chunk.mesh.vertices;var triangles=chunk.mesh.triangles;
                for(int i=0;i<triangles.Length;i+=3)
                {
                    Vector3 a=vertices[triangles[i]],edge1=vertices[triangles[i+1]]-a,edge2=vertices[triangles[i+2]]-a;
                    var p=Vector3.Cross(ray.direction,edge2);float det=Vector3.Dot(edge1,p);if(Mathf.Abs(det)<1e-8f)continue;
                    var delta=ray.origin-a;float u=Vector3.Dot(delta,p)/det;if(u<0||u>1)continue;
                    var q=Vector3.Cross(delta,edge1);float v=Vector3.Dot(ray.direction,q)/det;if(v<0||u+v>1)continue;
                    float distance=Vector3.Dot(edge2,q)/det;if(distance<0||distance>=closest)continue;
                    closest=distance;hit=new TerrainSurfaceHit{point=ray.GetPoint(distance)+offset,normal=Vector3.Cross(edge1,edge2).normalized,chunk=chunk.coordinate};
                }
            }
            return !float.IsPositiveInfinity(closest);

            }
        }
    }
}
