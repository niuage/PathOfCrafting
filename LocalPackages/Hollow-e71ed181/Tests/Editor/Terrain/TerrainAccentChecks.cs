using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace TerrainAuthoring.Editor
{
    internal static class TerrainAccentChecks
    {
        public static void Run()
        {
            void Require(bool condition,string label)=>TerrainValidation.Require(condition,label);
            var mask=new Texture2D(4,4,TextureFormat.RGBA32,false,false){filterMode=FilterMode.Bilinear};
            var pixels=new Color[16];
            for(int y=1;y<3;y++)for(int x=1;x<3;x++)pixels[y*4+x]=Color.blue;
            mask.SetPixels(pixels);mask.Apply();
            var settings=new TerrainGrassAccents();
            using var cache=new TerrainGrassAccentCache();
            bool async=ShaderUtil.allowAsyncCompilation;ShaderUtil.allowAsyncCompilation=false;
            try
            {
                Require(cache.Update(settings,19)&&cache.Count==0&&!cache.Sprites,"Accents default to disabled");
                Require(!cache.Update(settings,19),"Unchanged settings reuse their compiled state");
                settings.enabled=true;
                settings.types.Add(new TerrainGrassAccent{texture=mask,tint=Color.red,frequency=.2f,scale=2,heightOffset=1});
                settings.types.Add(new TerrainGrassAccent{texture=mask,tint=Color.yellow,frequency=.3f});
                settings.types.Add(new TerrainGrassAccent{frequency=1});
                Require(cache.Update(settings,19)&&cache.Count==2&&cache.Sprites,"Missing sprites are skipped");
                Require(string.IsNullOrEmpty(cache.Error),"Sprite array builds without a fallback error: "+cache.Error);
                Require(mask.filterMode==FilterMode.Bilinear,"Packing restores the source texture filter");
                Require(cache.BoundsMultiplier>=4,"Bounds account for scale and offset");
                int[] counts=new int[3];var choices=new int[20000];
                for(int i=0;i<choices.Length;i++){choices[i]=cache.Select(new Vector2Int(-2,3),i);counts[choices[i]+1]++;}
                Require(Math.Abs(counts[1]-4000)<350&&Math.Abs(counts[2]-6000)<350&&Math.Abs(counts[0]-10000)<400,"Frequencies preserve their absolute shares");
                var atlas=cache.Sprites;
                settings.types[0].tint=Color.cyan;
                Require(cache.Update(settings,19)&&cache.Sprites==atlas,"Tint edits reuse sprite pixels");
                for(int i=0;i<choices.Length;i++)Require(cache.Select(new Vector2Int(-2,3),i)==choices[i],"Tint edits preserve deterministic placement");
                Require(!cache.Update(settings,19),"Steady-state updates neither repack nor rebuild");
                settings.seed=74;cache.Update(settings,19);
                Require(Enumerable.Range(0,choices.Length).Count(i=>cache.Select(new Vector2Int(-2,3),i)!=choices[i])>3000,"Seed changes accent placement");
                settings.types[0].frequency=settings.types[1].frequency=1;cache.Update(settings,19);
                Require(Enumerable.Range(0,10000).All(i=>cache.Select(Vector2Int.zero,i)>=0),"Totals above one normalize instead of starving later types");
                Require(Enumerable.Range(0,10000).Count(i=>cache.Select(Vector2Int.zero,i)==1)>4000,"Normalized later types remain represented");
                var roundTrip=JsonUtility.FromJson<TerrainGrassAccents>(JsonUtility.ToJson(settings));
                Require(roundTrip.types.Count==3&&roundTrip.seed==74&&roundTrip.types[0].texture==mask,"Settings and texture references serialize");
                settings.types[0].tint=Color.red;settings.types[0].frequency=.2f;settings.types[1].frequency=.3f;cache.Update(settings,19);
                Gpu(cache,settings,mask);
                settings.types.Clear();
                for(int i=0;i<33;i++)settings.types.Add(new TerrainGrassAccent{texture=mask,frequency=.01f});
                cache.Update(settings,19);Require(cache.Count==32&&cache.Sprites.depth==32,"List capacity matches the shader's 32 layers");
                settings.enabled=false;cache.Update(settings,19);
                Require(cache.Count==0&&!cache.Sprites&&cache.Select(Vector2Int.zero,1)==-1,"Disable restores regular grass and releases the sprite array");
                CameraBounds();
            }
            finally{ShaderUtil.allowAsyncCompilation=async;UnityEngine.Object.DestroyImmediate(mask);}
        }
        static void CameraBounds()
        {
            var originalSun=RenderSettings.sun;var scene=EditorSceneManager.NewPreviewScene();
            var palette=ScriptableObject.CreateInstance<TerrainPalette>();
            var material=new Material(Shader.Find("Terrain Authoring/Grass")){enableInstancing=true};
            var sprites=new Texture2DArray(1,1,6,TextureFormat.RGBA32,false,true);
            for(int i=0;i<6;i++)sprites.SetPixels(new[]{Color.white},i);sprites.Apply();material.SetTexture("_GrassTextures",sprites);palette.grassMaterial=material;
            var target=RenderTexture.GetTemporary(128,128,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            var previous=RenderTexture.active;var image=new Texture2D(128,128,TextureFormat.RGBA32,false,true);
            try
            {
                var root=new GameObject("Accent bounds fixture");SceneManager.MoveGameObjectToScene(root,scene);root.transform.position=new Vector3(5000,0,0);
                var terrain=root.AddComponent<MeshTerrain>();terrain.samplesX=terrain.samplesZ=3;terrain.palette=palette;terrain.grassAnimate=false;terrain.grassGroundInset=.5f;terrain.grassLighting.shadowColor=Color.white;terrain.grassLighting.lightStrength=0;terrain.runtimeAtlasEnabled=false;
                terrain.AddChunk(Vector2Int.zero);terrain.CreateWorkingCache("Accent bounds check");
                terrain.Cache.chunks.Add(new TerrainCachedChunk{coordinate=Vector2Int.zero,grass=new System.Collections.Generic.List<TerrainGrassInstance>{new TerrainGrassInstance{normal=Vector3.up,shadingNormal=Vector3.up,color=Color.white}}});
                terrain.decorativeAccents.enabled=true;
                terrain.decorativeAccents.types.Add(new TerrainGrassAccent{texture=Texture2D.whiteTexture,tint=Color.red,frequency=1,scale=12});
                var go=new GameObject("Accent bounds camera");SceneManager.MoveGameObjectToScene(go,scene);var camera=go.AddComponent<Camera>();camera.enabled=false;camera.scene=scene;
                camera.orthographic=true;camera.orthographicSize=1;camera.aspect=1;camera.nearClipPlane=.1f;camera.farClipPlane=50;camera.allowMSAA=camera.allowHDR=false;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;
                camera.transform.position=root.transform.position+new Vector3(5,6,-10);
                int RedPixels()
                {
                    RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});RenderTexture.active=target;
                    image.ReadPixels(new Rect(0,0,128,128),0,0);image.Apply();return image.GetPixels32().Count(c=>c.r>100&&c.g<10&&c.b<10);
                }
                var grass=root.GetComponent<TerrainGrassRenderer>();
                RedPixels();int red=RedPixels();
                TerrainValidation.Require(red>20,"Tall/wide accents remain visible with their roots outside the camera frustum: pixels="+red+"; instances="+grass.InstanceCount+"; batches="+grass.BatchCount+"; types="+grass.AccentTypeCount+"; error="+grass.AccentError);
                TerrainValidation.Require(grass.InstanceCount==1&&grass.BatchCount==1,"Accents retain the grass instance and batch count");
                terrain.decorativeAccents.enabled=false;
                TerrainValidation.Require(RedPixels()==0&&grass.InstanceCount==1&&grass.BatchCount==1,"Disabling restores the original blade without changing batches");
            }
            finally
            {
                RenderTexture.active=previous;RenderTexture.ReleaseTemporary(target);UnityEngine.Object.DestroyImmediate(image);
                EditorSceneManager.ClosePreviewScene(scene);RenderSettings.sun=originalSun;
                UnityEngine.Object.DestroyImmediate(palette);UnityEngine.Object.DestroyImmediate(material);UnityEngine.Object.DestroyImmediate(sprites);
            }
        }
        static void Gpu(TerrainGrassAccentCache cache,TerrainGrassAccents settings,Texture2D mask)
        {
            var material=new Material(Shader.Find("Hidden/Terrain Authoring/Accent Checks"));
            var grass=new Texture2DArray(1,1,6,TextureFormat.RGBA32,false,true);
            for(int i=0;i<6;i++)grass.SetPixels(new[]{Color.white},i);grass.Apply();
            var target=RenderTexture.GetTemporary(32,32,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
            var previous=RenderTexture.active;var image=new Texture2D(32,32,TextureFormat.RGBAFloat,false,true);
            using var command=new CommandBuffer();
            try
            {
                TerrainValidation.Require(!ShaderUtil.ShaderHasError(material.shader),"Accent surface shader compiles");
                Color[] Render(Vector4 style,bool enableStyle=true,float wall=0)
                {
                    var props=new MaterialPropertyBlock();props.SetVector("_BlitScaleBias",new Vector4(1,1,0,0));
                    props.SetTexture("_GrassTextures",grass);props.SetTexture("_AccentSprites",cache.Sprites);props.SetFloat("_AccentCount",cache.Count);props.SetVectorArray("_AccentGeometry",cache.geometry);
                    props.SetFloat("_Cutoff",.5f);props.SetFloat("_WallThreshold",wall);
                    props.SetVector("_GrassBase0",Vector4.one);props.SetVector("_GrassBase1",Vector4.one);
                    props.SetVector("_GrassEnabled0",enableStyle?Vector4.one:Vector4.zero);
                    for(int i=1;i<=6;i++)props.SetVector("_GrassTint"+i,Color.green);
                    props.SetVector("_TestStyle",style);props.SetVector("_TestColor",Color.red);
                    command.Clear();command.SetRenderTarget(target);command.ClearRenderTarget(false,true,Color.magenta);
                    command.DrawProcedural(Matrix4x4.identity,material,0,MeshTopology.Triangles,3,1,props);Graphics.ExecuteCommandBuffer(command);
                    RenderTexture.active=target;image.ReadPixels(new Rect(0,0,32,32),0,0);image.Apply();return image.GetPixels();
                }
                int Matches(Color[] data,Color color)=>data.Count(p=>Mathf.Abs(p.r-color.r)+Mathf.Abs(p.g-color.g)+Mathf.Abs(p.b-color.b)<.003f);
                var regular=Render(Vector4.zero);
                TerrainValidation.Require(Matches(regular,Color.green)==1024,"Unselected blades retain regular grass: "+regular[0]+"; green pixels="+Matches(regular,Color.green));
                var accent=new Vector4(0,0,0,2);
                TerrainValidation.Require(Matches(Render(accent),Color.red)==256,"GPU-uploaded alpha mask replaces the base sprite");
                TerrainValidation.Require(Matches(Render(accent),Color.magenta)==768,"Transparent accent pixels clip instead of exposing the base sprite");
                accent.x=1;
                TerrainValidation.Require(Matches(Render(accent,false),Color.magenta)==1024,"Accent type bits never bypass disabled grass eligibility");
                accent.w=3;
                TerrainValidation.Require(Matches(Render(accent,false),Color.red)==256,"The original Forced bit still bypasses texture eligibility");
                TerrainValidation.Require(Matches(Render(accent,false,1.1f),Color.magenta)==1024,"Forced accents still respect slope exclusion");
                settings.types[0].useTextureColor=true;cache.Update(settings,19);
                // Blue sprite RGB multiplied by red Tint yields black; mask remains unchanged.
                TerrainValidation.Require(Matches(Render(accent),Color.black)==256,"Optional sprite colors multiply the accent tint");
                mask.SetPixel(1,1,Color.white);mask.Apply();var previousArray=cache.Sprites;cache.Update(settings,19);
                TerrainValidation.Require(cache.Sprites!=previousArray&&Matches(Render(accent),Color.red)==64,"Texture updates invalidate and repack sprite pixels");
            }
            finally
            {
                RenderTexture.active=previous;RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.DestroyImmediate(image);UnityEngine.Object.DestroyImmediate(material);UnityEngine.Object.DestroyImmediate(grass);
            }
        }
    }
}
