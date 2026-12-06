using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
namespace TerrainAuthoring.Editor
{
    public static class TerrainGrassVisualChecks
    {
        sealed class Batch
        {
            readonly List<Vector3> positions=new List<Vector3>();readonly List<Color> colors=new List<Color>();readonly List<Vector4> uv=new List<Vector4>();readonly List<int> indices=new List<int>();
            public void Add(int index,int columns,int rows,Color data,Vector4 extra)
            {
                float w=2f/columns,h=2f/rows;var origin=new Vector3((float)(index%columns)/columns*2-1,(float)(index/columns)/rows*2-1,0);
                foreach(var corner in new[]{Vector3.zero,new Vector3(w,0,0),new Vector3(0,h,0),new Vector3(w,0,0),new Vector3(w,h,0),new Vector3(0,h,0)}){indices.Add(positions.Count);positions.Add(origin+corner);colors.Add(data);uv.Add(extra);}
            }
            public Mesh Build(){var mesh=new Mesh();mesh.SetVertices(positions);mesh.SetColors(colors);mesh.SetUVs(0,uv);mesh.SetTriangles(indices,0);return mesh;}
        }
        public static void Run()
        {
            CheckGpu(false);CheckGpu(true);CheckColors();
        }
        static Color ReadColor(BinaryReader reader)=>new Color(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
        static void CheckGpu(bool animation)
        {
            string prefix=animation?"NativeGrassAnimation":"NativeGrassAppearance";var batches=new Batch[animation?8:32];for(int i=0;i<batches.Length;i++)batches[i]=new Batch();
            int count,columns,rows,forceProof=0;Color[] expected;
            using(var reader=new BinaryReader(TerrainPackageFiles.OpenRead("Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Tests/Editor/Terrain/Fixtures/"+prefix+".bytes")))
            {
                count=reader.ReadInt32();columns=reader.ReadInt32();rows=reader.ReadInt32();expected=new Color[count];
                TerrainValidation.Require(count==(animation?1536:2304),prefix+" fixture count");
                for(int index=0;index<count;index++)
                {
                    var v=new float[animation?10:8];for(int j=0;j<v.Length;j++)v[j]=reader.ReadSingle();
                    if(animation)
                    {
                        int fps=v[0]==0?0:v[0]==3?1:v[0]==12?2:3;int group=fps*2+(int)v[1];batches[group].Add(index,columns,rows,new Color(v[2],v[3],v[4],v[5]),new Vector4(v[6],v[7],v[8],v[9]));expected[index]=ReadColor(reader);
                    }
                    else
                    {
                        int group=(int)v[7]*8+(int)v[1]*4+(int)v[2]*2+(v[6]>0?1:0);batches[group].Add(index,columns,rows,new Color(v[0],v[5],v[3],v[4]),Vector4.zero);
                        var original=ReadColor(reader);expected[index]=ReadColor(reader);if(original.a<.1f&&expected[index].a>.9f)forceProof++;
                    }
                }
            }
            TerrainValidation.Require(animation||forceProof>0,"Native fragment must reproduce Forced suppression and its labeled correction");
            var meshes=new List<Mesh>();var arrays=new List<Texture2DArray>();Material material=null;Texture2D image=null;RenderTexture rt=null;CommandBuffer command=null;var old=RenderTexture.active;
            try
            {
                material=new Material(Shader.Find(animation?"Hidden/Terrain Authoring/Grass Animation Parity":"Hidden/Terrain Authoring/Grass Appearance Parity"));
                TerrainValidation.Require(material.shader.isSupported&&!ShaderUtil.GetShaderMessages(material.shader).Any(m=>m.severity.ToString()=="Error"),string.Join(";",ShaderUtil.GetShaderMessages(material.shader).Select(m=>m.message)));
                rt=RenderTexture.GetTemporary(columns*8,rows*8,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);command=new CommandBuffer();command.SetRenderTarget(rt);command.ClearRenderTarget(false,true,Color.clear);
                for(int group=0;group<batches.Length;group++)
                {
                    var properties=new MaterialPropertyBlock();
                    if(animation)
                    {
                        properties.SetFloat("_AnimationFps",new[]{0,3,12,30}[group/2]);properties.SetFloat("_AnimateGrass",group%2);properties.SetFloat("_WindSpeed",1);properties.SetFloat("_WindScale",.1f);properties.SetVector("_WindDirection",Vector2.one);properties.SetTexture("_WindTexture",Resources.Load<Texture2D>("TerrainAuthoring/Wind"));
                    }
                    else
                    {
                        int alpha=group/8,baseColor=group%8/4,enabled=group%4/2;var texture=new Texture2DArray(1,1,6,TextureFormat.RGBA32,false,false){filterMode=FilterMode.Point};
                        for(int layer=0;layer<6;layer++)texture.SetPixels(new[]{new Color(1,0,0,new[]{0,.4f,.8f,1}[alpha])},layer);texture.Apply();arrays.Add(texture);properties.SetTexture("_GrassTextures",texture);
                        properties.SetFloat("_Cutoff",.5f);properties.SetFloat("_WallThreshold",group%2==0?0:.2f);
                        for(int tint=1;tint<=6;tint++)properties.SetVector("_GrassTint"+tint,new Vector4(.7f,.5f,.3f,1));
                        properties.SetVector("_GrassBase0",Vector4.one*baseColor);properties.SetVector("_GrassBase1",Vector4.one*baseColor);properties.SetVector("_GrassEnabled0",Vector4.one*enabled);properties.SetVector("_GrassEnabled1",Vector4.one*enabled);
                    }
                    var mesh=batches[group].Build();meshes.Add(mesh);command.DrawMesh(mesh,Matrix4x4.identity,material,0,0,properties);
                }
                Graphics.ExecuteCommandBuffer(command);RenderTexture.active=rt;image=new Texture2D(columns*8,rows*8,TextureFormat.RGBAFloat,false,true);image.ReadPixels(new Rect(0,0,image.width,image.height),0,0);image.Apply();
                for(int index=0;index<count;index++)
                {
                    var a=image.GetPixel(index%columns*8+2,index/columns*8+2);var b=expected[index];
                    TerrainValidation.Require(Mathf.Abs(a.r-b.r)<=2f/255&&Mathf.Abs(a.g-b.g)<=2f/255&&Mathf.Abs(a.b-b.b)<=2f/255&&Mathf.Abs(a.a-b.a)<=2f/255,$"{prefix} sample {index}: {a} != {b}");
                }
            }
            finally{RenderTexture.active=old;command?.Dispose();if(rt)RenderTexture.ReleaseTemporary(rt);if(material)UnityEngine.Object.DestroyImmediate(material);if(image)UnityEngine.Object.DestroyImmediate(image);foreach(var mesh in meshes)UnityEngine.Object.DestroyImmediate(mesh);foreach(var texture in arrays)UnityEngine.Object.DestroyImmediate(texture);}
        }
        static void CheckColors()
        {
            string folder="Assets/TerrainAuthoring/Editor/GrassAppearance-"+Guid.NewGuid().ToString("N");Directory.CreateDirectory(folder);AssetDatabase.Refresh();
            try
            {
                var palette=ScriptableObject.CreateInstance<TerrainPalette>();palette.resolution=32;var texture=AssetDatabase.LoadAssetAtPath<Texture2D>("Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Tests/Editor/Terrain/Fixtures/NativePatternTexture.png");
                for(int i=0;i<6;i++)palette.slots[i].texture=texture;AssetDatabase.CreateAsset(palette,folder+"/Palette.asset");TerrainPaletteBuilder.Build(palette);
                var t=new GameObject("Grass color fixture").AddComponent<MeshTerrain>();t.samplesX=t.samplesZ=3;t.cellSize=Vector2.one;t.palette=palette;t.EnsureAppearance();
                var other=new GameObject("Independent appearance").AddComponent<MeshTerrain>();other.palette=palette;other.EnsureAppearance();
                try
                {
                    using(var reader=new BinaryReader(TerrainPackageFiles.OpenRead("Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Tests/Editor/Terrain/Fixtures/NativeGrassColor.bytes")))
                    {
                        int count=reader.ReadInt32();TerrainValidation.Require(count==75,"Native texture-color sample count");
                        for(int i=0;i<count;i++)
                        {
                            int slot=(int)reader.ReadSingle();float scale=reader.ReadSingle();var position=new Vector3(reader.ReadSingle(),0,reader.ReadSingle());var expected=ReadColor(reader);t.appearance.scales[slot<15?slot:5]=scale;
                            // Extended slots now sample their own image; these fixture slots have no source assigned.
                            if(slot>=6&&slot<15)expected=Color.white;
                            var actual=TerrainGrass.SampleColor(t,position,slot);TerrainValidation.Require(Mathf.Abs(actual.r-expected.r)<=2f/255&&Mathf.Abs(actual.g-expected.g)<=2f/255&&Mathf.Abs(actual.b-expected.b)<=2f/255,$"Native CPU grass texture {i}: {actual} != {expected}");
                        }
                    }
                    string original=EditorJsonUtility.ToJson(palette);t.SetSurfaceTint(0,Color.red);TerrainValidation.Require(t.appearance.grassTints[0]==Color.red&&other.appearance.surfaceTints[0]==Color.white&&original==EditorJsonUtility.ToJson(palette),"Surface setter updates grass tint without mutating another terrain or palette");
                    var a=new MaterialPropertyBlock();var b=new MaterialPropertyBlock();t.ApplySurfaceProperties(a);other.ApplySurfaceProperties(b);TerrainValidation.Require(a.GetVector("_Tint1")!=b.GetVector("_Tint1"),"Independent surface shader settings");
                    t.appearance.grassTints[0]=Color.green;t.appearance.ApplyGrass(a);TerrainValidation.Require(a.GetVector("_GrassTint1")==new Vector4(0,1,0,1),"Independent grass shader color");
                    TerrainValidation.Require(t.grassAnimate&&t.grassAnimationFps==0&&t.grassWindDirection==Vector2.one&&t.grassWindScale==.1f&&t.grassWindSpeed==1,"Native wind defaults");
                }
                finally{UnityEngine.Object.DestroyImmediate(t.gameObject);UnityEngine.Object.DestroyImmediate(other.gameObject);}
            }
            finally{AssetDatabase.DeleteAsset(folder);}
        }
    }
}
