using UnityEditor;
using UnityEngine;
namespace TerrainAuthoring.Editor
{
    internal static class TerrainBrushPreview
    {
        public static void Basis(Vector3 normal,out Vector3 tangent,out Vector3 bitangent)
        {
            normal=normal.normalized;tangent=Vector3.Cross(Vector3.up,normal);if(tangent.sqrMagnitude<.001f)tangent=Vector3.Cross(Vector3.right,normal);tangent.Normalize();bitangent=Vector3.Cross(normal,tangent);
        }
        public static Vector3 WorldNormal(MeshTerrain terrain,Vector3 normal)=>terrain.transform.localToWorldMatrix.inverse.transpose.MultiplyVector(normal).normalized;
        public static string Describe(MeshTerrain terrain,TerrainSurfaceHit hit)
        {
            var world=terrain.transform.TransformPoint(hit.point);var normal=WorldNormal(terrain,hit.normal);int gx=Mathf.RoundToInt(hit.point.x/terrain.cellSize.x),gz=Mathf.RoundToInt(hit.point.z/terrain.cellSize.y);
            string sample=terrain.TrySample(gx,gz,out var c,out int i)?$"\nGrid ({gx}, {gz})  Height {c.heights[i]:0.###}  Ground {c.ground[i]+1}  Wall {c.walls[i]+1}  Grass {c.grass[i]}":"";
            return $"World position {world.ToString("F3")}\nWorld normal {normal.ToString("F3")}  Chunk {hit.chunk}"+sample;
        }
        public static void Draw(MeshTerrain terrain,TerrainSurfaceHit hit,TerrainBrushSettings settings)
        {
            if(Event.current.type!=EventType.Repaint)return;
            var normal=settings.mode==TerrainBrushMode.WallPaint||settings.mode==TerrainBrushMode.Debug?hit.normal:Vector3.up;var center=hit.point+normal*.015f;
            if(settings.mode!=TerrainBrushMode.Debug)using(new Handles.DrawingScope(new Color(.3f,1,.7f,.9f),terrain.transform.localToWorldMatrix))
            {
                if(settings.square){Basis(normal,out var tangent,out var bitangent);tangent*=settings.radius;bitangent*=settings.radius;Handles.DrawAAPolyLine(center-tangent-bitangent,center+tangent-bitangent,center+tangent+bitangent,center-tangent+bitangent,center-tangent-bitangent);}
                else Handles.DrawWireDisc(center,normal,settings.radius);
            }
            if(settings.mode==TerrainBrushMode.Debug)
            {
                var world=terrain.transform.TransformPoint(hit.point);var worldNormal=WorldNormal(terrain,hit.normal);using(new Handles.DrawingScope(new Color(.3f,1,.7f,.9f)))
                {Handles.ArrowHandleCap(0,world,Quaternion.LookRotation(worldNormal),HandleUtility.GetHandleSize(world)*.5f,EventType.Repaint);Handles.Label(world,Describe(terrain,hit),EditorStyles.helpBox);}
            }
        }
    }
}
