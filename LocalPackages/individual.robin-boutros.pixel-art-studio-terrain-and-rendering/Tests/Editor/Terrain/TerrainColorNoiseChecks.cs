using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
namespace TerrainAuthoring.Editor
{
    internal static class TerrainColorNoiseChecks
    {
        public static void Run()
        {
            bool async=ShaderUtil.allowAsyncCompilation;ShaderUtil.allowAsyncCompilation=false;
            var mesh=new Mesh();var material=new Material(Shader.Find("Hidden/Terrain Authoring/Color Noise Checks"));var command=new CommandBuffer();
            var target=RenderTexture.GetTemporary(16,16,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);var previous=RenderTexture.active;
            var image=new Texture2D(16,16,TextureFormat.RGBAFloat,false,true);var gray=new Texture2D(1,1,TextureFormat.RGBAFloat,false,true);
            try
            {
                TerrainValidation.Require(!ShaderUtil.ShaderHasError(material.shader),"Color noise shader compiles");
                mesh.vertices=new[]{new Vector3(-1,-1,0),new Vector3(1,-1,0),new Vector3(-1,1,0),new Vector3(1,1,0)};mesh.triangles=new[]{0,1,2,1,3,2};
                gray.SetPixel(0,0,new Color(.5f,.5f,.5f,1));gray.Apply();var settings=new TerrainColorNoise();
                Color[] Render(Vector2 source=default,Vector2 chunk=default)
                {
                    var properties=new MaterialPropertyBlock();settings.Apply(properties);properties.SetVector("_TestSourceOrigin",source);properties.SetVector("_TestChunkOffset",chunk);
                    command.Clear();command.SetRenderTarget(target);command.ClearRenderTarget(false,true,Color.clear);command.DrawMesh(mesh,Matrix4x4.identity,material,0,0,properties);Graphics.ExecuteCommandBuffer(command);
                    RenderTexture.active=target;image.ReadPixels(new Rect(0,0,16,16),0,0);image.Apply();return image.GetPixels();
                }
                void Constant(Color expected,string label)
                {foreach(var actual in Render())TerrainValidation.Require(Mathf.Abs(actual.r-expected.r)<.002f&&Mathf.Abs(actual.g-expected.g)<.002f&&Mathf.Abs(actual.b-expected.b)<.002f&&Mathf.Abs(actual.a-.37f)<.002f,label+": "+actual);}
                Constant(new Color(.2f,.4f,.6f),"Default disabled layers preserve color and alpha");
                settings.layer1.texture=Texture2D.whiteTexture;settings.layer1.gain=new Color(.5f,1.5f,2);settings.layer1.strength=.5f;
                Constant(new Color(.15f,.5f,.9f),"Linear RGB gain and partial strength");
                settings.layer2.texture=Texture2D.whiteTexture;settings.layer2.gain=new Color(1.2f,.8f,.5f);settings.layer2.strength=1;
                Constant(new Color(.18f,.4f,.45f),"Two overlapping layers multiply painted color");
                settings.layer1.strength=0;Constant(new Color(.24f,.32f,.3f),"Layer two operates independently");
                settings.layer2.strength=0;settings.layer1.strength=1;settings.layer1.gain=Color.white;Constant(new Color(.2f,.4f,.6f),"Neutral gain is identity");
                settings.layer1.gain=Color.black;settings.layer1.threshold=1;settings.layer1.edgeSoftness=0;Constant(new Color(.2f,.4f,.6f),"Crisp threshold excludes values at threshold");
                settings.layer1.threshold=.5f;settings.layer1.texture=gray;Constant(new Color(.2f,.4f,.6f),"Hard midpoint is excluded");
                settings.layer1.gain=new Color(.5f,.5f,.5f);settings.layer1.edgeSoftness=.2f;Constant(new Color(.15f,.3f,.45f),"Soft midpoint blends half the gain");
                settings.layer1.texture=Texture2D.whiteTexture;settings.layer1.gain=new Color(10,10,10);Constant(Color.white,"Albedo clamps consistently with export atlases");
                settings.layer1.texture=null;settings.layer1.gain=new Color(.5f,.7f,.8f);settings.layer1.patchSize=1;
                var first=Render(Vector2.zero,new Vector2(16,0));var second=Render(new Vector2(16,0));
                TerrainValidation.Require(first.Distinct().Count()>10,"Built-in noise produces actual color variation");
                TerrainValidation.Require(first.SequenceEqual(second),"Equivalent terrain coordinates match across chunk origins");
                settings.layer1.seed=73;TerrainValidation.Require(!first.SequenceEqual(Render(new Vector2(16,0))),"Seed changes built-in pattern");
                var roundTrip=JsonUtility.FromJson<TerrainColorNoise>(JsonUtility.ToJson(settings));TerrainValidation.Require(roundTrip.layer1.seed==73&&roundTrip.layer1.strength==1,"Noise settings survive serialization");
            }
            finally{ShaderUtil.allowAsyncCompilation=async;RenderTexture.active=previous;command.Dispose();RenderTexture.ReleaseTemporary(target);UnityEngine.Object.DestroyImmediate(mesh);UnityEngine.Object.DestroyImmediate(material);UnityEngine.Object.DestroyImmediate(image);UnityEngine.Object.DestroyImmediate(gray);}
            SurfaceScope();
        }
        static void SurfaceScope()
        {
            var mesh=new Mesh();var material=new Material(Shader.Find("Hidden/Terrain Authoring/Atlas"));
            var textures=new Texture2DArray(1,1,16,TextureFormat.RGBA32,false,true);
            var target=RenderTexture.GetTemporary(16,16,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
            var previous=RenderTexture.active;var image=new Texture2D(16,16,TextureFormat.RGBAFloat,false,true);
            bool async=ShaderUtil.allowAsyncCompilation;ShaderUtil.allowAsyncCompilation=false;
            using var command=new CommandBuffer();
            try
            {
                for(int i=0;i<16;i++)textures.SetPixels(new[]{Color.white},i);textures.Apply();
                mesh.vertices=new[]{new Vector3(-1,-1,0),new Vector3(1,-1,0),new Vector3(-1,1,0),new Vector3(1,1,0)};mesh.triangles=new[]{0,1,2,1,3,2};
                mesh.colors=Enumerable.Repeat(new Color(1,0,0,0),4).ToArray();
                for(int channel=0;channel<6;channel++)mesh.SetUVs(channel,Enumerable.Repeat(Vector4.zero,4).ToList());
                mesh.SetUVs(2,Enumerable.Repeat(new Vector4(1,0,0,0),4).ToList());
                mesh.SetUVs(6,Enumerable.Repeat(new Vector3(2,1,3),4).ToList());
                var settings=new TerrainColorNoise();
                TerrainValidation.Require(!settings.affectWalls,"Color variation excludes walls by default");
                settings.layer1.texture=Texture2D.whiteTexture;settings.layer1.strength=1;settings.layer1.gain=new Color(.5f,.75f,1.25f);
                foreach(int mode in new[]{0,1,2,3})foreach(bool affectWalls in new[]{false,true})
                foreach(float normalY in new[]{0f,.2f,.35f,.5f,1f})foreach(bool ridge in new[]{false,true})
                {
                    const float threshold=.35f;
                    mesh.normals=Enumerable.Repeat(new Vector3(Mathf.Sqrt(1-normalY*normalY),normalY,0),4).ToArray();
                    mesh.SetUVs(0,Enumerable.Repeat(new Vector2(1,1),4).ToList());
                    mesh.SetUVs(3,Enumerable.Repeat(new Vector4(1,ridge?1:0,0,0),4).ToList());
                    settings.affectWalls=affectWalls;var properties=new MaterialPropertyBlock();settings.Apply(properties);
                    properties.SetTexture("_TerrainTextures",textures);
                    properties.SetVector("_Scales0",Vector4.one);properties.SetVector("_Scales1",Vector4.one);properties.SetVector("_Scales2",Vector4.one);properties.SetVector("_Scales3",Vector4.one);
                    properties.SetVector("_Tint1",new Vector4(.2f,.4f,.6f,1));
                    properties.SetVector("_CellSize",new Vector4(2,2,0,0));properties.SetVector("_ChunkDimensions",new Vector4(2,8,2,0));
                    properties.SetMatrix("_TerrainLocalToWorld",Matrix4x4.identity);properties.SetFloat("_WallThreshold",threshold);properties.SetFloat("_BlendMode",mode);
                    properties.SetFloat("_UseRidge",ridge?1:0);
                    properties.SetFloat("_UseLedge",0);properties.SetFloat("_RidgeNoiseStrength",0);properties.SetFloat("_RidgeThreshold",.5f);
                    command.Clear();command.SetRenderTarget(target);command.ClearRenderTarget(false,true,Color.clear);command.DrawMesh(mesh,Matrix4x4.identity,material,0,0,properties);Graphics.ExecuteCommandBuffer(command);
                    RenderTexture.active=target;image.ReadPixels(new Rect(0,0,16,16),0,0);image.Apply();
                    bool varied=(normalY>threshold&&!ridge)||affectWalls;var expected=varied?new Color(.1f,.3f,.75f):new Color(.2f,.4f,.6f);
                    foreach(var color in image.GetPixels())TerrainValidation.Require(Mathf.Abs(color.r-expected.r)+Mathf.Abs(color.g-expected.g)+Mathf.Abs(color.b-expected.b)<.004f&&color.a>.99f,
                        $"Floor/wall scope shared by editable and atlas rendering: mode {mode}, normal Y {normalY}, wall-colored ridge {ridge}, affect walls {affectWalls}, actual {color}");
                }
                TerrainValidation.Require(!ShaderUtil.ShaderHasError(material.shader),"Scoped surface/atlas shader compiles");
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation=async;RenderTexture.active=previous;RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.DestroyImmediate(mesh);UnityEngine.Object.DestroyImmediate(material);UnityEngine.Object.DestroyImmediate(textures);UnityEngine.Object.DestroyImmediate(image);
            }
        }
    }
}
