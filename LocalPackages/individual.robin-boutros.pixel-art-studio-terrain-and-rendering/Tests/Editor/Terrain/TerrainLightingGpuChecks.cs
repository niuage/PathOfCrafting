using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
namespace TerrainAuthoring.Editor
{
    public static class TerrainLightingGpuChecks
    {
        public static void Run()
        {
            using(var reader=new BinaryReader(TerrainPackageFiles.OpenRead("Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Tests/Editor/Terrain/Fixtures/NativeLighting.bytes")))
            {
                int count=reader.ReadInt32(),columns=reader.ReadInt32(),rows=reader.ReadInt32();
                var expected=new Color[count];var inputs=new Color[count];var positions=new List<Vector3>();var colors=new List<Color>();var indices=new List<int>();
                for(int index=0;index<count;index++)
                {
                    var input=new Color(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                    inputs[index]=input;
                    expected[index]=new Color(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                    float w=2f/columns,h=2f/rows;var origin=new Vector3((float)(index%columns)/columns*2-1,(float)(index/columns)/rows*2-1,0);
                    foreach(var corner in new[]{Vector3.zero,new Vector3(w,0,0),new Vector3(0,h,0),new Vector3(w,0,0),new Vector3(w,h,0),new Vector3(0,h,0)})
                    {indices.Add(positions.Count);positions.Add(origin+corner);colors.Add(input);}
                }
                var mesh=new Mesh();Material material=null;Texture2D image=null;RenderTexture rt=null;CommandBuffer command=null;var previous=RenderTexture.active;
                try
                {
                    mesh.SetVertices(positions);mesh.SetColors(colors);mesh.SetTriangles(indices,0);
                    material=new Material(Shader.Find("Hidden/Terrain Authoring/Lighting Parity"));
                    rt=RenderTexture.GetTemporary(columns*8,rows*8,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
                    command=new CommandBuffer();image=new Texture2D(columns*8,rows*8,TextureFormat.RGBAFloat,false,true);
                    foreach(float strength in new[]{.3f,0f,1f,2f})
                    {
                        material.SetFloat("_ToonLightStrength",strength);command.Clear();command.SetRenderTarget(rt);command.ClearRenderTarget(false,true,Color.clear);command.DrawMesh(mesh,Matrix4x4.identity,material);Graphics.ExecuteCommandBuffer(command);
                        RenderTexture.active=rt;image.ReadPixels(new Rect(0,0,image.width,image.height),0,0);image.Apply();
                        for(int index=0;index<count;index++)
                        {
                            var input=inputs[index];float bands=input.a*10,stepped=Mathf.Ceil(Mathf.Clamp01(input.r)*bands)/bands;
                            var b=strength==.3f?expected[index]:Color.LerpUnclamped(new Color(.1f,.2f,.3f),new Color(.8f,.6f,.4f),Mathf.LerpUnclamped(input.b,strength,stepped)*input.g);b.a=1;
                            var a=image.GetPixel(index%columns*8+2,index/columns*8+2);
                            TerrainValidation.Require(Mathf.Abs(a.r-b.r)<=2f/255&&Mathf.Abs(a.g-b.g)<=2f/255&&Mathf.Abs(a.b-b.b)<=2f/255&&Mathf.Abs(a.a-b.a)<=2f/255,$"Light strength {strength}, sample {index}: {a} != {b}");
                        }
                    }
                }
                finally{RenderTexture.active=previous;command?.Dispose();if(rt)RenderTexture.ReleaseTemporary(rt);if(material)UnityEngine.Object.DestroyImmediate(material);if(image)UnityEngine.Object.DestroyImmediate(image);UnityEngine.Object.DestroyImmediate(mesh);}
            }
        }
    }
}
