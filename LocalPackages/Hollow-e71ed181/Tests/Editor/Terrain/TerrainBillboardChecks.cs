using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
namespace TerrainAuthoring.Editor
{
    public static class TerrainBillboardChecks
    {
        public static void Run()
        {
            var positions=new List<Vector3>();var points=new List<Color>();var indices=new List<int>();
            for(int point=0;point<4;point++)foreach(var corner in new[]{Vector2.zero,new Vector2(.5f,0),new Vector2(0,2),new Vector2(.5f,0),new Vector2(.5f,2),new Vector2(0,2)})
            {indices.Add(positions.Count);positions.Add(new Vector3(-1+point*.5f+corner.x,-1+corner.y,0));points.Add(new Color(point%2==0?-.5f:.5f,point<2?0:1,0,1));}
            var mesh=new Mesh();mesh.SetVertices(positions);mesh.SetColors(points);mesh.SetTriangles(indices,0);
            Material material=null;Texture2D image=null;RenderTexture rt=null;CommandBuffer command=null;var old=RenderTexture.active;
            try
            {
                material=new Material(Shader.Find("Hidden/Terrain Authoring/Billboard Parity"));TerrainValidation.Require(material.shader.isSupported&&!ShaderUtil.GetShaderMessages(material.shader).Any(m=>m.severity.ToString()=="Error"),string.Join(";",ShaderUtil.GetShaderMessages(material.shader).Select(m=>m.message)));rt=RenderTexture.GetTemporary(32,8,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);image=new Texture2D(32,8,TextureFormat.RGBAFloat,false,true);command=new CommandBuffer();
                using(var reader=new BinaryReader(TerrainPackageFiles.OpenRead("Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Tests/Editor/Terrain/Fixtures/NativeBillboard.bytes")))
                {
                    int cases=reader.ReadInt32();TerrainValidation.Require(cases==18,"Native billboard orbit/projection fixtures");
                    for(int fixture=0;fixture<cases;fixture++)
                    {
                        int orthogonal=reader.ReadInt32(),angle=reader.ReadInt32();var back=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());var right=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                        var expected=new Vector3[4];for(int point=0;point<4;point++)expected[point]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                        for(int transform=0;transform<2;transform++)
                        {
                            float scale=transform==0?1:2;var origin=transform==0?Vector3.zero:new Vector3(1,-2,3);
                            var props=new MaterialPropertyBlock();props.SetVector("_CameraBack",back);props.SetVector("_CameraRight",right);props.SetVector("_Size",Vector2.one*scale);props.SetVector("_Origin",origin);
                            command.Clear();command.SetRenderTarget(rt);command.ClearRenderTarget(false,true,Color.clear);command.DrawMesh(mesh,Matrix4x4.identity,material,0,0,props);Graphics.ExecuteCommandBuffer(command);
                            RenderTexture.active=rt;image.ReadPixels(new Rect(0,0,32,8),0,0);image.Apply();
                            for(int point=0;point<4;point++)
                            {
                                var want=expected[point];
                                if(angle==8)want=new Vector3((point%2==0?-.5f:.5f)*right.x*.1f+.5f,(point<2?0:1)*.1f+.5f,(point%2==0?-.5f:.5f)*right.z*.1f+.5f);
                                want=(want-Vector3.one*.5f)*scale+Vector3.one*.5f+origin*.1f;
                                var pixel=image.GetPixel(point*8+2,2);var actual=new Vector3(pixel.r,pixel.g,pixel.b);
                                TerrainValidation.Require(Vector3.Distance(actual,want)<2f/255,$"Billboard orbit {angle}, ortho {orthogonal}, root scale {scale}, alpha {pixel.a}, back {back}, size {props.GetVector("_Size")}: {actual} != {want}");
                            }
                            if(angle==8&&transform==0)TerrainValidation.Require(Mathf.Abs(image.GetPixel(2,2).r-image.GetPixel(10,2).r)>.09f,"Top-down fallback retains blade width");
                        }
                    }
                }
            }
            finally{RenderTexture.active=old;command?.Dispose();if(rt)RenderTexture.ReleaseTemporary(rt);if(material)Object.DestroyImmediate(material);if(image)Object.DestroyImmediate(image);Object.DestroyImmediate(mesh);}
        }
    }
}
