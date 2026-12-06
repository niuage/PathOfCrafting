using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
namespace TerrainAuthoring.Editor
{
    internal static class TerrainRenderStateChecks
    {
        static Color Draw(Mesh mesh,Material material,MaterialPropertyBlock props,Matrix4x4 view,Matrix4x4 projection,int pass,Color clear)
        {
            var command=new CommandBuffer();var old=RenderTexture.active;RenderTexture target=null;Texture2D image=null;
            try
            {
                target=RenderTexture.GetTemporary(32,32,24,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);command.SetRenderTarget(target);command.ClearRenderTarget(true,true,clear);command.SetViewProjectionMatrices(view,projection);command.DrawMesh(mesh,Matrix4x4.identity,material,0,pass,props);Graphics.ExecuteCommandBuffer(command);
                RenderTexture.active=target;image=new Texture2D(32,32,TextureFormat.RGBAFloat,false,true);image.ReadPixels(new Rect(0,0,32,32),0,0);image.Apply();return image.GetPixel(16,16);
            }
            finally{RenderTexture.active=old;command.Dispose();if(target)RenderTexture.ReleaseTemporary(target);if(image)UnityEngine.Object.DestroyImmediate(image);}
        }
        public static void Run()
        {
            var root=new GameObject("Render-state fixture");var terrain=root.AddComponent<MeshTerrain>();terrain.samplesX=terrain.samplesZ=3;terrain.grassEnabled=false;terrain.collision=false;terrain.palette=TerrainPaletteBuilder.DefaultPalette();terrain.AddChunk(Vector2Int.zero);terrain.RebuildAll();
            var quad=new Mesh();Material editable=null,baked=null,lit=null,template=null;Texture2DArray white=null;
            try
            {
                white=new Texture2DArray(1,1,16,TextureFormat.RGBA32,false);for(int i=0;i<16;i++)white.SetPixels(new[]{Color.white},i);white.Apply();
                quad.vertices=new[]{new Vector3(-1,-1,0),new Vector3(1,-1,0),new Vector3(-1,1,0),new Vector3(1,1,0)};quad.normals=Enumerable.Repeat(Vector3.back,4).ToArray();quad.colors=Enumerable.Repeat(Color.red,4).ToArray();quad.uv=new[]{Vector2.zero,Vector2.right,Vector2.up,Vector2.one};
                editable=new Material(Shader.Find("Terrain Authoring/Terrain"));editable.SetTexture("_TerrainTextures",white);baked=TerrainBakedMaterial.Create(terrain,Texture2D.whiteTexture);
                template=new Material(Shader.Find("Universal Render Pipeline/Lit"));template.SetFloat("_Cull",0);int crc=template.ComputeCRC();lit=TerrainBakedMaterial.Create(terrain,Texture2D.whiteTexture,template);
                TerrainValidation.Require(lit.GetFloat("_Cull")==(float)CullMode.Back&&template.ComputeCRC()==crc,"URP Lit bake enables backface culling without changing its template");
                var props=new MaterialPropertyBlock();for(int i=1;i<=6;i++)props.SetVector("_Tint"+i,Vector4.one);props.SetVector("_Scales0",Vector4.one);props.SetVector("_Scales1",Vector4.one);props.SetVector("_Scales2",Vector4.one);props.SetVector("_Scales3",Vector4.one);props.SetFloat("_BlendMode",2);props.SetFloat("_Sharpness",5);props.SetVector("_CellSize",Vector4.one);props.SetVector("_ChunkDimensions",new Vector4(2,31,2,0));props.SetMatrix("_TerrainLocalToWorld",Matrix4x4.identity);
                // URP Lit writes device depth (0.5 here); toolkit depth passes write zero.
                foreach(var material in new[]{editable,baked,lit})
                {
                    var coverage=new float[2];
                    for(int winding=0;winding<2;winding++)
                    {
                        quad.triangles=winding==1?new[]{0,2,1,1,2,3}:new[]{0,1,2,1,3,2};coverage[winding]=Draw(quad,material,props,Matrix4x4.identity,Matrix4x4.identity,material.FindPass("DepthOnly"),Color.white).r;
                    }
                    TerrainValidation.Require((coverage[0]<.9f&&coverage[1]>.99f)||(coverage[1]<.9f&&coverage[0]>.99f),material.shader.name+" must draw one winding and cull the other: "+string.Join(", ",coverage));
                }
                // Grass winding is verified by TerrainCameraRegressionChecks through
                // actual URP camera submission. A manual command-buffer projection
                // does not reproduce URP's render-target culling inversion.

            }
            finally{UnityEngine.Object.DestroyImmediate(root);UnityEngine.Object.DestroyImmediate(quad);if(editable)UnityEngine.Object.DestroyImmediate(editable);if(baked)UnityEngine.Object.DestroyImmediate(baked);if(lit)UnityEngine.Object.DestroyImmediate(lit);if(template)UnityEngine.Object.DestroyImmediate(template);if(white)UnityEngine.Object.DestroyImmediate(white);}
        }
    }
}
