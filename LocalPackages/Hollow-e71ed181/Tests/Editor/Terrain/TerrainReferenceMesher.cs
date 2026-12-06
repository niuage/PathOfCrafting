// Independent pre-optimization mesh oracle. Keep this implementation separate from the native pipeline.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
namespace TerrainAuthoring.Editor
{
    internal static class TerrainReferenceMesher
    {
        static readonly float[] thresholds={.6f,1.3f,2.1f,5,20};
        public static float Threshold(TerrainShape shape)=>thresholds[(int)shape];
        public static float ScaleThreshold(float threshold,int samplesX,int samplesZ,Vector2 cellSize)
        {
            // GDScript divides the integer sample dimensions by integer 33 before averaging.
            return threshold*Mathf.Clamp((cellSize.x+cellSize.y)/4,.3f,1)*Mathf.Clamp((samplesX/33+samplesZ/33)/2f,.5f,2);
        }
        public static void Build(MeshTerrain terrain,TerrainChunkData chunk,Mesh mesh)
        {
            using(var timing=TerrainPerformance.Measure(TerrainWorkPhase.Meshing))
            {
            var vertices=new List<Vector3>(); var edges=new List<Vector2>();
            var colors=new List<Color>();var uv2=new List<Vector2>();var color1=new List<Vector4>();var geometry=new List<Vector4>();var blends=new List<Vector4>();var masks=new List<Vector4>();
            var triangles=new List<int>(); var isFloor=new List<bool>();
            int sx=terrain.samplesX,sz=terrain.samplesZ;
            float threshold=terrain.EffectiveThreshold(chunk);
            for(int z=0;z<sz-1;z++) for(int x=0;x<sx-1;x++)
            {
                int a=z*sx+x,b=a+1,c=a+sx,d=c+1;
                var cell=new TerrainCell(chunk.heights[a],chunk.heights[b],chunk.heights[c],chunk.heights[d],threshold); cell.Generate();
                var materials=new TerrainMaterialAssignment(terrain,chunk,x,z);
                for(int i=0;i<cell.points.Count;i++)
                {
                    var p=cell.points[i];bool floor=cell.floors[i];var position=new Vector3((x+p.x)*terrain.cellSize.x,p.y,(z+p.z)*terrain.cellSize.y);
                    vertices.Add(position);edges.Add(cell.edges[i]);isFloor.Add(floor);
                    materials.Evaluate(p,cell.edges[i],floor,out var first,out var second,out var flags,out var blend);
                    colors.Add((Color)first);color1.Add(second);geometry.Add(flags);blends.Add(blend);
                    var rule=chunk.grass[a];masks.Add(new Vector4(rule==GrassRule.Disabled?0:1,rule==GrassRule.Forced?1:0,TerrainMaterialAssignment.Decode(first,second),0));
                    var global=position+new Vector3(chunk.coordinate.x*terrain.Stride.x*terrain.cellSize.x,0,chunk.coordinate.y*terrain.Stride.y*terrain.cellSize.y);
                    uv2.Add(floor?new Vector2(position.x/terrain.cellSize.x,position.z/terrain.cellSize.y):new Vector2(global.x+global.z,global.y*2));
                }
            }
            // Godot uses clockwise fronts; Unity normals require the reversed order in unchanged XYZ coordinates.
            for(int i=0;i<vertices.Count;i+=3)
            {
                // Native Metal uses the first provoking vertex (measured by the GPU oracle).
                // Repeat flat values before winding reversal for backend independence.
                for(int j=1;j<3;j++){var mask=masks[i+j];mask.z=masks[i].z;masks[i+j]=mask;var flags=geometry[i+j];flags.w=geometry[i].w;geometry[i+j]=flags;}
                triangles.Add(i);triangles.Add(i+2);triangles.Add(i+1);
            }
            mesh.Clear(); mesh.indexFormat=IndexFormat.UInt32;
            mesh.SetVertices(vertices);mesh.SetColors(colors);mesh.SetUVs(0,edges);mesh.SetUVs(1,uv2);mesh.SetUVs(2,color1);mesh.SetUVs(3,geometry);mesh.SetUVs(4,blends);mesh.SetUVs(5,masks);mesh.SetTriangles(triangles,0);
            using(var normalsTiming=TerrainPerformance.Measure(TerrainWorkPhase.Normals))
            {
            mesh.RecalculateNormals();
            // Smooth only floor vertices; keep cliff normals split.
            var normals=mesh.normals; var sums=new Dictionary<Vector3,Vector3>();
            for(int i=0;i<vertices.Count;i++) if(isFloor[i]) { sums.TryGetValue(vertices[i],out var sum); sums[vertices[i]]=sum+normals[i]; }
            for(int i=0;i<vertices.Count;i++) if(isFloor[i]) normals[i]=sums[vertices[i]].normalized;
            mesh.normals=normals;
            }
            mesh.RecalculateBounds();

            }
        }
    }
}
