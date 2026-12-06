using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace TerrainAuthoring.Editor
{
    public static class TerrainMaterialGpuChecks
    {
        sealed class Batch
        {
            public readonly List<Vector3> positions=new List<Vector3>(),normals=new List<Vector3>(),sources=new List<Vector3>();
            public readonly List<Color> colors=new List<Color>();
            public readonly List<Vector4>[] uv=new List<Vector4>[6];
            public readonly List<int> indices=new List<int>();
            public Batch(){for(int i=0;i<6;i++)uv[i]=new List<Vector4>();}
            public void Add(Vector2 position,float[] v)
            {
                indices.Add(positions.Count);positions.Add(new Vector3(position.x,position.y,0));normals.Add(new Vector3(v[3],v[4],v[5]));sources.Add(new Vector3(v[0],v[1],v[2]));
                colors.Add(new Color(v[10],v[11],v[12],v[13]));uv[0].Add(new Vector4(v[6],v[7],0,0));uv[1].Add(new Vector4(v[8],v[9],0,0));
                uv[2].Add(new Vector4(v[14],v[15],v[16],v[17]));uv[3].Add(new Vector4(v[4]>0?1:0,v[19],v[20],v[21]));
                uv[4].Add(new Vector4(v[22],v[23],v[24],v[25]));uv[5].Add(new Vector4(v[18],0,v[26],0));
            }
            public Mesh Build()
            {
                var mesh=new Mesh{indexFormat=IndexFormat.UInt32};mesh.SetVertices(positions);mesh.SetNormals(normals);mesh.SetColors(colors);
                for(int i=0;i<6;i++)mesh.SetUVs(i,uv[i]);mesh.SetUVs(6,sources);mesh.SetTriangles(indices,0);return mesh;
            }
        }
        public static void Run(int variant=0)
        {
            string prefix=new[]{"NativeMaterialGPU","NativeUVGPU","NativeUVRectGPU","NativeTransitions","NativeTransitionsNoise","NativeTransitionsLedge","NativeTransitionsCustom","NativeMaterialControls"}[variant];int textureSize=variant>0?4:1;
            var batches=new[]{new Batch(),new Batch(),new Batch()};Color[] expected;int columns,rows,count;
            using(var reader=new BinaryReader(TerrainPackageFiles.OpenRead("Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Tests/Editor/Terrain/Fixtures/"+prefix+".bytes")))
            {
                count=reader.ReadInt32();columns=reader.ReadInt32();rows=reader.ReadInt32();expected=new Color[count];
                for(int index=0;index<count;index++)
                {
                    int mode=reader.ReadInt32();var values=new float[27];for(int i=0;i<27;i++)values[i]=reader.ReadSingle();
                    expected[index]=new Color(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                    var origin=new Vector2((float)(index%columns)/columns*2-1,(float)(index/columns)/rows*2-1);
                    float w=2f/columns,h=2f/rows;
                    foreach(var corner in new[]{Vector2.zero,new Vector2(w,0),new Vector2(0,h),new Vector2(w,0),new Vector2(w,h),new Vector2(0,h)})batches[mode].Add(origin+corner,values);
                }
            }
            TerrainValidation.Require(expected.Any(c=>c.a>.9f)&&expected.Any(c=>c.a<.1f)&&expected.Distinct().Count()>20,"Native GPU oracle must contain rendered colors and void, not an empty framebuffer");
            var meshes=new List<Mesh>();Material material=null;Texture2DArray textures=null;Texture2D image=null;RenderTexture rt=null;CommandBuffer command=null;var previous=RenderTexture.active;
            try
            {
                textures=new Texture2DArray(textureSize,textureSize,16,TextureFormat.RGBA32,false,false){filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Repeat};
                for(int id=0;id<16;id++)
                {
                    var pixels=new Color[textureSize*textureSize];
                    for(int py=0;py<textureSize;py++)for(int px=0;px<textureSize;px++)
                        pixels[py*textureSize+px]=id==15?Color.clear:(Color)new Color32((byte)((id*37+px*41+py*17+31)%240+8),(byte)((id*67+px*29+py*47+19)%240+8),(byte)((id*13+px*7+py*61+97)%240+8),255);
                    textures.SetPixels(pixels,id);
                }
                textures.Apply();material=new Material(Shader.Find("Hidden/Terrain Authoring/Atlas"));material.SetTexture("_TerrainTextures",textures);
                TerrainValidation.Require(material.shader.isSupported&&!ShaderUtil.GetShaderMessages(material.shader).Any(m=>m.severity.ToString()=="Error"),"Material shader compilation failed");
                rt=RenderTexture.GetTemporary(columns*8,rows*8,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
                command=new CommandBuffer();command.SetRenderTarget(rt);command.ClearRenderTarget(false,true,Color.clear);
                for(int mode=0;mode<3;mode++)
                {
                    var mesh=batches[mode].Build();meshes.Add(mesh);var properties=new MaterialPropertyBlock();
                    for(int tint=1;tint<=6;tint++)properties.SetVector("_Tint"+tint,Vector4.one);
                    properties.SetVector("_Scales0",Vector4.one);properties.SetVector("_Scales1",Vector4.one);properties.SetVector("_Scales2",Vector4.one);properties.SetVector("_Scales3",Vector4.one);
                    properties.SetFloat("_BlendMode",mode);properties.SetFloat("_Sharpness",5);properties.SetFloat("_BlendNoise",0);properties.SetVector("_CellSize",variant==2?new Vector4(1.5f,2.5f,0,0):Vector4.one);properties.SetVector("_ChunkDimensions",variant==2?new Vector4(5,17,4,0):new Vector4(2,31,2,0));properties.SetMatrix("_TerrainLocalToWorld",Matrix4x4.identity);
                    if(variant>=3&&variant<=6)
                    {
                        properties.SetFloat("_UseRidge",1);properties.SetFloat("_UseLedge",1);
                        properties.SetFloat("_RidgeThreshold",.65f);properties.SetFloat("_LedgeThreshold",variant==5?.25f:.8f);
                        properties.SetFloat("_RidgeNoiseStrength",variant==4||variant==6?2:0);properties.SetFloat("_RidgeNoiseTileSize",variant==6?.5f:.075f);
                        properties.SetTexture("_RidgeNoise",variant==6?AssetDatabase.LoadAssetAtPath<Texture2D>("Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Tests/Editor/Terrain/Fixtures/NativeDirectionalNoise.png"):Resources.Load<Texture2D>("TerrainAuthoring/RidgeNoise"));
                    }
                    if(variant==7)
                    {
                        properties.SetFloat("_Sharpness",1.7f);properties.SetFloat("_BlendNoise",.65f);properties.SetFloat("_BlendNoiseScale",10.25f);properties.SetFloat("_WallThreshold",.35f);
                        for(int tint=1;tint<=6;tint++)properties.SetVector("_Tint"+tint,(Vector4)new Color(.2f+.07f*tint,.9f-.08f*tint,.35f+.05f*tint,1).linear);
                        for(int pack=0;pack<4;pack++){var scales=Vector4.one;for(int slot=0;slot<4;slot++)if(pack*4+slot<15)scales[slot]=1+.25f*(pack*4+slot+1);properties.SetVector("_Scales"+pack,scales);}
                    }
                    command.DrawMesh(mesh,Matrix4x4.identity,material,0,0,properties);
                }
                Graphics.ExecuteCommandBuffer(command);RenderTexture.active=rt;image=new Texture2D(columns*8,rows*8,TextureFormat.RGBAFloat,false,true);image.ReadPixels(new Rect(0,0,image.width,image.height),0,0);image.Apply();
                var preview=new Texture2D(image.width,image.height,TextureFormat.RGBA32,false,true);
                try{preview.SetPixels(image.GetPixels());preview.Apply();File.WriteAllBytes("Temp/Unity-"+prefix+".png",preview.EncodeToPNG());}
                finally{UnityEngine.Object.DestroyImmediate(preview);}
                for(int index=0;index<count;index++)
                {
                    Color actual=image.GetPixel(index%columns*8+2,index/columns*8+2);Color a=actual,b=expected[index];
                    TerrainValidation.Require(Mathf.Abs(a.r-b.r)<=2f/255&&Mathf.Abs(a.g-b.g)<=2f/255&&Mathf.Abs(a.b-b.b)<=2f/255&&Mathf.Abs(a.a-b.a)<=2f/255,$"{prefix} native GPU material sample {index}: {actual} != {expected[index]}; linear {a} != {b}");
                }
            }
            finally
            {
                RenderTexture.active=previous;command?.Dispose();if(rt)RenderTexture.ReleaseTemporary(rt);if(material)UnityEngine.Object.DestroyImmediate(material);if(textures)UnityEngine.Object.DestroyImmediate(textures);if(image)UnityEngine.Object.DestroyImmediate(image);foreach(var mesh in meshes)UnityEngine.Object.DestroyImmediate(mesh);
            }
        }
    }
}
