using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
namespace TerrainAuthoring.Editor
{
    [InitializeOnLoad]
    internal static class TerrainCameraRegressionChecks
    {
        static IEnumerator running;
        internal static bool IsRunning=>running!=null;
        static TerrainCameraRegressionChecks(){EditorApplication.update+=Poll;}
        static void Poll()
        {
            if(EditorApplication.isCompiling||EditorApplication.isUpdating||EditorApplication.isPlayingOrWillChangePlaymode)return;
            if(running==null&&File.Exists("Temp/TerrainCameraRegression.request")){string action=TerrainPackageFiles.ReadAllText("Temp/TerrainCameraRegression.request").Trim();File.Delete("Temp/TerrainCameraRegression.request");running=action=="patches"?Surface(false,true):action=="clouds"?Clouds():action=="isolation"?GrassIsolation():action=="surface"||action=="noise"?Surface(action=="noise"):Grass(action=="probe");}
            if(running==null)return;
            try{if(!running.MoveNext()){(running as IDisposable)?.Dispose();running=null;}}
            catch(Exception error){(running as IDisposable)?.Dispose();running=null;File.WriteAllText("Temp/TerrainCameraRegression.txt","FAIL "+error);Debug.LogException(error);}
        }
        static Texture2D Capture(Camera camera)
        {
            var target=RenderTexture.GetTemporary(192,192,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);var previous=RenderTexture.active;
            try{RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});RenderTexture.active=target;var image=new Texture2D(192,192,TextureFormat.RGBA32,false,true);image.ReadPixels(new Rect(0,0,192,192),0,0);image.Apply();return image;}
            finally{RenderTexture.active=previous;RenderTexture.ReleaseTemporary(target);}
        }
        static Color32[] Pixels(Camera camera,string path)
        {var image=Capture(camera);try{File.WriteAllBytes(path,image.EncodeToPNG());return image.GetPixels32();}finally{UnityEngine.Object.DestroyImmediate(image);}}
        static int Difference(Color32[] actual,Color32[] baseline)=>actual.Where((pixel,i)=>Math.Abs(pixel.r-baseline[i].r)+Math.Abs(pixel.g-baseline[i].g)+Math.Abs(pixel.b-baseline[i].b)>6).Count();
        static int UnmatchedPatchPixels(Color32[] actual,Color32[] baseline)
        {
            int unmatched=0;
            for(int i=0;i<actual.Length;i++)
            {
                int x=i%192,y=i/192;bool found=false;var a=actual[i];
                for(int dz=-1;dz<=1;dz++)for(int dx=-1;dx<=1;dx++)
                {
                    var b=baseline[Mathf.Clamp(y+dz,0,191)*192+Mathf.Clamp(x+dx,0,191)];
                    if(Math.Abs(a.r-b.r)+Math.Abs(a.g-b.g)+Math.Abs(a.b-b.b)<=6)found=true;
                }
                if(!found)unmatched++;
            }
            return unmatched;
        }
        static void SuspendRendererFeatures(System.Collections.Generic.List<UnityEngine.Object> active)
        {
            var pipeline=new SerializedObject(GraphicsSettings.currentRenderPipeline);var renderers=pipeline.FindProperty("m_RendererDataList");
            for(int i=0;renderers!=null&&i<renderers.arraySize;i++)
            {
                var data=renderers.GetArrayElementAtIndex(i).objectReferenceValue;if(!data)continue;
                var features=new SerializedObject(data).FindProperty("m_RendererFeatures");
                for(int j=0;features!=null&&j<features.arraySize;j++)
                {
                    var feature=features.GetArrayElementAtIndex(j).objectReferenceValue;
                    if(!feature||active.Contains(feature)||!(bool)feature.GetType().GetProperty("isActive").GetValue(feature))continue;
                    active.Add(feature);feature.GetType().GetMethod("SetActive").Invoke(feature,new object[]{false});
                }
            }
        }
        static IEnumerator Clouds()
        {
            // The standalone terrain toolkit does not require the optional pixel renderer.
            var environmentType=Type.GetType("CloudShadowManager, PixelWorld.Rendering");
            TerrainValidation.Require(environmentType!=null,"Cloud integration checks require the pixel rendering module");
            var original=SceneManager.GetActiveScene();var originalSun=RenderSettings.sun;var fixture=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            var originalLights=UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Where(l=>l.enabled).ToArray();
            Texture2D noise=null;TerrainAtlasResult atlas=null;Material baked=null;
            try
            {
                foreach(var existing in originalLights)existing.enabled=false;
                var light=new GameObject("Cloud test sun").AddComponent<Light>();light.type=LightType.Directional;light.transform.rotation=Quaternion.Euler(90,0,0);light.intensity=1;RenderSettings.sun=light;
                var environment=(Behaviour)new GameObject("Cloud test environment").AddComponent(environmentType);environmentType.GetField("directionalLight").SetValue(environment,light);
                Action<string,object> set=(name,value)=>environmentType.GetProperty(name).SetValue(environment,value);
                Func<float> phase=()=>(float)environmentType.GetProperty("CloudTime").GetValue(environment);
                noise=new Texture2D(8,8,TextureFormat.RGBA32,false,true){filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Repeat};
                noise.SetPixels(Enumerable.Range(0,64).Select(i=>i%8<4?Color.black:Color.white).ToArray());noise.Apply();
                set("cloudNoise",noise);set("cloudScale",4f);set("cloudWorldY",1f);set("cloudSpeed",.02f);set("cloudDirection",Vector2.right);
                set("ambientColor",new Color(.1f,.1f,.1f));set("cloudContrast",1f);set("cloudThreshold",0f);set("cloudShadowMin",.1f);set("cloudDivergeAngle",0f);set("cloudPower",1f);
                var root=new GameObject("Cloud terrain fixture");root.transform.position=Vector3.one*5000;
                var t=root.AddComponent<MeshTerrain>();t.samplesX=t.samplesZ=3;t.cellSize=new Vector2(2,2);t.grassSize=Vector2.one*2;t.grassSubdivisions=3;t.grassAnimate=false;t.collision=false;t.runtimeAtlasEnabled=false;t.terrainLayer=31;t.palette=TerrainPaletteBuilder.DefaultPalette();t.AddChunk(Vector2Int.zero);t.SetSurfaceTint(0,Color.white);
                t.surfaceLighting.lightStrength=t.grassLighting.lightStrength=1;t.surfaceLighting.ambientStrength=t.grassLighting.ambientStrength=1;TerrainPersistence.Reconcile(t);
                t.surfaceLighting.bandSoftness=t.grassLighting.bandSoftness=1;
                var camera=new GameObject("Cloud regression camera").AddComponent<Camera>();camera.enabled=false;camera.cullingMask=1<<31;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.magenta;camera.allowMSAA=false;camera.allowHDR=false;camera.orthographic=true;camera.orthographicSize=3;camera.aspect=1;camera.nearClipPlane=.1f;camera.farClipPlane=20;
                camera.transform.position=root.transform.position+new Vector3(2,4,6);camera.transform.LookAt(root.transform.position+new Vector3(2,0,2));
                var grass=t.GetComponent<TerrainGrassRenderer>();var view=t.GetComponentInChildren<TerrainChunkView>();var surface=view.GetComponent<MeshRenderer>();
                double ready=EditorApplication.timeSinceStartup+.3;while(EditorApplication.timeSinceStartup<ready){EditorApplication.QueuePlayerLoopUpdate();yield return null;}
                var advance=environmentType.GetMethod("AdvancePhase",BindingFlags.NonPublic|BindingFlags.Instance);var report=new System.Text.StringBuilder();
                foreach(string mode in new[]{"Editable","Baked","Grass"})
                {
                    if(mode=="Baked")
                    {
                        atlas=TerrainAtlasGpu.Bake(t,t.Cache.chunks[0],16);t.cloudShadows=true;baked=TerrainBakedMaterial.Create(t,atlas.texture);
                        TerrainValidation.Require(baked.GetFloat("_UseCloudShadows")==1,"Exported baked material must retain cloud reception");
                        view.GetComponent<MeshFilter>().sharedMesh=atlas.mesh;surface.sharedMaterial=baked;
                    }
                    grass.enabled=mode=="Grass";surface.enabled=mode!="Grass";
                    Action<bool> receive=value=>{t.cloudShadows=value;var props=new MaterialPropertyBlock();t.ApplySurfaceProperties(props);surface.SetPropertyBlock(props);};
                    receive(false);var clear=Pixels(camera,"Temp/Cloud-"+mode+"-Clear.png");
                    receive(true);var first=Pixels(camera,"Temp/Cloud-"+mode+"-Phase1.png");int shaded=Difference(first,clear);
                    float oldPhase=phase();advance.Invoke(environment,new object[]{25f});
                    TerrainValidation.Require(phase()>oldPhase,"Cloud clock must advance");
                    var moved=Pixels(camera,"Temp/Cloud-"+mode+"-Phase2.png");int moving=Difference(moved,first);
                    TerrainValidation.Require(shaded>20&&moving>20,mode+" must receive moving cloud shadows: "+shaded+" / "+moving);
                    environment.enabled=false;var neutral=Pixels(camera,"Temp/Cloud-"+mode+"-NoProvider.png");receive(false);
                    TerrainValidation.Require(Difference(neutral,Pixels(camera,"Temp/Cloud-"+mode+"-Disabled.png"))==0,mode+" must have neutral clouds without a scene provider");environment.enabled=true;
                    report.AppendLine(mode+": shadowed pixels "+shaded+"; moving pixels "+moving+"; neutral without provider");
                }
                File.WriteAllText("Temp/TerrainCloudRegression.txt","PASS "+DateTime.UtcNow.ToString("O")+"; actual URP editable/baked/grass cloud reception and time-driven movement; Play Mode stopped: "+!EditorApplication.isPlaying+"\n"+report);
            }
            finally
            {
                if(baked)UnityEngine.Object.DestroyImmediate(baked);atlas?.Dispose();EditorSceneManager.CloseScene(fixture,true);if(noise)UnityEngine.Object.DestroyImmediate(noise);if(original.IsValid())SceneManager.SetActiveScene(original);foreach(var existing in originalLights)if(existing)existing.enabled=true;RenderSettings.sun=originalSun;
            }
        }
        static IEnumerator GrassIsolation()
        {
            var original=SceneManager.GetActiveScene();var originalSun=RenderSettings.sun;var fixture=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);var preview=EditorSceneManager.NewPreviewScene();
            try
            {
                SceneManager.SetActiveScene(fixture);
                var root=new GameObject("Sculpt grass isolation fixture");root.transform.position=Vector3.one*5000;
                var t=root.AddComponent<MeshTerrain>();t.samplesX=t.samplesZ=3;t.cellSize=Vector2.one;t.grassSubdivisions=3;t.grassSize=Vector2.one*2;t.grassAnimate=false;t.collision=false;t.runtimeAtlasEnabled=false;t.terrainLayer=31;t.palette=TerrainPaletteBuilder.DefaultPalette();t.AddChunk(Vector2Int.zero);TerrainPersistence.Reconcile(t);
                var copy=UnityEngine.Object.Instantiate(root);SceneManager.MoveGameObjectToScene(copy,preview);var previewTerrain=copy.GetComponent<MeshTerrain>();TerrainPersistence.Reconcile(previewTerrain);
                foreach(var terrain in new[]{t,previewTerrain})foreach(var surface in terrain.GetComponentsInChildren<MeshRenderer>())surface.enabled=false;
                var grass=t.GetComponent<TerrainGrassRenderer>();var previewGrass=copy.GetComponent<TerrainGrassRenderer>();
                var camera=new GameObject("Grass isolation camera").AddComponent<Camera>();camera.enabled=false;camera.cullingMask=1<<31;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.magenta;camera.allowMSAA=false;camera.allowHDR=false;camera.orthographicSize=1.7f;camera.aspect=1;camera.nearClipPlane=.1f;camera.farClipPlane=20;
                camera.transform.position=root.transform.position+new Vector3(1,2,4);camera.transform.LookAt(root.transform.position+new Vector3(1,.3f,1));
                double ready=EditorApplication.timeSinceStartup+.3;while(EditorApplication.timeSinceStartup<ready){EditorApplication.QueuePlayerLoopUpdate();yield return null;}
                foreach(bool ortho in new[]{true,false})
                {
                    camera.orthographic=ortho;grass.enabled=false;previewGrass.enabled=false;var empty=Pixels(camera,"Temp/GrassIsolation-Empty.png");
                    previewGrass.enabled=true;var hidden=Pixels(camera,"Temp/GrassIsolation-Preview.png");
                    TerrainValidation.Require(Difference(hidden,empty)==0,"Hidden preview terrain must not draw floating grass into a main-scene camera (orthographic: "+ortho+")");
                    grass.enabled=true;var before=Pixels(camera,"Temp/GrassIsolation-Before.png");TerrainValidation.Require(Difference(before,empty)>20,"Main-scene grass must remain visible");
                    var selection=new System.Collections.Generic.Dictionary<Vector2Int,float>();for(int z=0;z<3;z++)for(int x=0;x<3;x++)selection[new Vector2Int(x,z)]=1;
                    using(var stroke=new TerrainStroke(t,"Lower grass isolation fixture")){TerrainBrush.ApplyHeight(t,selection,new TerrainBrushSettings{flatten=false},-8,0);stroke.Finish();}
                    TerrainValidation.Require(t.Cache.chunks[0].grass.All(g=>g.position.y< -7.9f)&&previewTerrain.Cache.chunks[0].grass.All(g=>Mathf.Abs(g.position.y)<.0001f),"Sculpt lowers only the edited terrain's grass roots");
                    TerrainValidation.Require(Difference(Pixels(camera,"Temp/GrassIsolation-Lowered.png"),empty)==0,"Lowering terrain must leave no grass floating at its former height");
                    Undo.PerformUndo();TerrainPersistence.Reconcile(t);TerrainValidation.Require(Difference(Pixels(camera,"Temp/GrassIsolation-Undo.png"),before)==0,"Undo restores original grass rendering");
                    Undo.PerformRedo();TerrainPersistence.Reconcile(t);TerrainValidation.Require(Difference(Pixels(camera,"Temp/GrassIsolation-Redo.png"),empty)==0,"Redo lowers grass without preview ghosts");
                    Undo.PerformUndo();TerrainPersistence.Reconcile(t);
                    foreach(var surface in t.GetComponentsInChildren<MeshRenderer>())surface.enabled=false;
                }
                File.WriteAllText("Temp/TerrainCameraRegression.txt","PASS "+DateTime.UtcNow.ToString("O")+"; preview-scene grass isolation; main-scene grass visibility; lower sculpt; Undo/Redo; orthographic and perspective URP cameras; Play Mode stopped: "+!EditorApplication.isPlaying);
            }
            finally{EditorSceneManager.ClosePreviewScene(preview);EditorSceneManager.CloseScene(fixture,true);if(original.IsValid())SceneManager.SetActiveScene(original);RenderSettings.sun=originalSun;}
        }
        static IEnumerator Surface(bool noise=false,bool crisp=false)
        {
            var original=SceneManager.GetActiveScene();var originalSun=RenderSettings.sun;var fixture=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);TerrainAtlasResult atlas=null;Material baked=null;
            System.Collections.Generic.List<UnityEngine.Object> suspended=null;
            try
            {
                var root=new GameObject("Surface parity fixture");root.transform.position=Vector3.one*5000;var t=root.AddComponent<MeshTerrain>();t.samplesX=t.samplesZ=3;t.cellSize=new Vector2(2,2);t.grassEnabled=false;t.collision=false;t.runtimeAtlasEnabled=false;t.terrainLayer=31;t.palette=TerrainPaletteBuilder.DefaultPalette();t.AddChunk(Vector2Int.zero);TerrainPersistence.Reconcile(t);
                if(noise){t.colorNoise.layer1.texture=Texture2D.whiteTexture;t.colorNoise.layer1.strength=.7f;t.colorNoise.layer1.gain=new Color(.8f,.9f,1.2f);t.colorNoise.layer2.texture=Texture2D.whiteTexture;t.colorNoise.layer2.strength=.4f;t.colorNoise.layer2.gain=new Color(.7f,1.1f,.5f);}
                if(crisp)
                {
                    t.blendMode=TerrainBlend.CrispPatches;t.blendNoiseStrength=.35f;t.blendNoiseScale=.8f;
                    t.chunks[0].ground=new byte[]{0,0,1,0,2,1,3,3,1};
                    for(int i=0;i<4;i++)t.SetSurfaceTint(i,new[]{Color.red,Color.green,Color.blue,Color.yellow}[i]);
                    TerrainPersistence.Reconcile(t);
                }
                var camera=new GameObject("Surface camera").AddComponent<Camera>();camera.enabled=false;camera.cullingMask=1<<31;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.magenta;camera.allowMSAA=false;camera.allowHDR=false;camera.orthographic=true;camera.orthographicSize=3;camera.aspect=1;camera.nearClipPlane=.1f;camera.farClipPlane=20;camera.transform.position=root.transform.position+new Vector3(2,5,-3);camera.transform.LookAt(root.transform.position+new Vector3(2,0,2));
                double ready=EditorApplication.timeSinceStartup+.3;while(EditorApplication.timeSinceStartup<ready){EditorApplication.QueuePlayerLoopUpdate();yield return null;}
                // Isolate material edges from outline/upscale filtering. Feature
                // states are restored in this same iterator step, including failures.
                if(crisp){suspended=new System.Collections.Generic.List<UnityEngine.Object>();SuspendRendererFeatures(suspended);}
                atlas=TerrainAtlasGpu.Bake(t,t.Cache.chunks[0],crisp?128:16);var view=t.GetComponentInChildren<TerrainChunkView>();var report=new System.Text.StringBuilder();long defaultBrightness=0,directBrightness=0;
                foreach(var settings in new[]{new Vector2(.3f,0),new Vector2(1,0),new Vector2(1,1)})
                {
                    float strength=settings.x;t.surfaceLighting.lightStrength=strength;t.surfaceLighting.ambientStrength=settings.y;t.ApplySourceRendering(view,t.Cache.chunks[0]);
                    var before=Pixels(camera,"Temp/TerrainSurface-Editable.png");
                    baked=TerrainBakedMaterial.Create(t,atlas.texture);view.GetComponent<MeshFilter>().sharedMesh=atlas.mesh;view.GetComponent<MeshRenderer>().sharedMaterial=baked;var properties=new MaterialPropertyBlock();t.surfaceLighting.Apply(properties);view.GetComponent<MeshRenderer>().SetPropertyBlock(properties);
                    var after=Pixels(camera,"Temp/TerrainSurface-Baked.png");int changed=Difference(after,before);
                    // The magenta camera background is identical in both captures.
                    long brightness=before.Sum(pixel=>(long)pixel.r+pixel.g+pixel.b);
                    if(strength==.3f)defaultBrightness=brightness;else TerrainValidation.Require(brightness>defaultBrightness+1000,"Increasing lit strength visibly brightens the rendered terrain");
                    if(settings.y==0&&strength==1)directBrightness=brightness;
                    if(settings.y>0)TerrainValidation.Require(brightness>directBrightness+1000,"Environment ambient must visibly lift editable and baked surfaces");
                    report.AppendLine($"Lit strength {strength}; ambient strength {settings.y}; editable/baked changed pixels {changed}; center editable {before[192*96+96]}; baked {after[192*96+96]}");
                    if(crisp)
                    {
                        int unmatched=UnmatchedPatchPixels(after,before);report.AppendLine("Crisp atlas pixels unmatched within one-pixel border tolerance: "+unmatched);
                        TerrainValidation.Require(changed<384&&unmatched==0,"Crisp atlas may move a sharp boundary by one pixel, but must retain exact surface colors and unchanged interiors: "+report);
                    }
                    else TerrainValidation.Require(changed<100,"Editable and runtime baked surface must keep the same appearance under the same Unity camera: "+report);
                    UnityEngine.Object.DestroyImmediate(baked);baked=null;
                }
                foreach(SceneView sceneView in SceneView.sceneViews)report.AppendLine($"Scene View sceneLighting {sceneView.sceneLighting}; image effects {sceneView.sceneViewState.showImageEffects}; camera {sceneView.camera.transform.position}");
                report.AppendLine($"Main light {RenderSettings.sun?.name}; color {RenderSettings.sun?.color}; intensity {RenderSettings.sun?.intensity}");
                string resultPath=crisp?"Temp/TerrainCrispSurfaceRegression.txt":noise?"Temp/TerrainNoiseSurfaceRegression.txt":"Temp/TerrainSurfaceRegression.txt";
                File.WriteAllText(resultPath,"PASS "+DateTime.UtcNow.ToString("O")+"; same-camera editable/baked consistency; Play Mode stopped: "+!EditorApplication.isPlaying+"\n"+report);
            }
            finally{if(suspended!=null)foreach(var feature in suspended)if(feature)feature.GetType().GetMethod("SetActive").Invoke(feature,new object[]{true});if(baked)UnityEngine.Object.DestroyImmediate(baked);atlas?.Dispose();EditorSceneManager.CloseScene(fixture,true);if(original.IsValid())SceneManager.SetActiveScene(original);RenderSettings.sun=originalSun;}
        }
        static IEnumerator Grass(bool probe)
        {
            var original=SceneManager.GetActiveScene();var originalSun=RenderSettings.sun;var fixture=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);var output=new System.Text.StringBuilder();
            try
            {
                var root=new GameObject("Camera grass fixture");root.transform.position=Vector3.one*5000;var t=root.AddComponent<MeshTerrain>();t.samplesX=t.samplesZ=3;t.cellSize=Vector2.one;t.grassSubdivisions=2;t.grassSize=Vector2.one*2;t.grassAnimate=false;t.collision=false;t.runtimeAtlasEnabled=false;t.terrainLayer=31;t.palette=TerrainPaletteBuilder.DefaultPalette();t.AddChunk(Vector2Int.zero);TerrainPersistence.Reconcile(t);
                foreach(var surface in t.GetComponentsInChildren<MeshRenderer>())surface.enabled=false;
                var camera=new GameObject("Actual URP camera").AddComponent<Camera>();camera.enabled=false;camera.cullingMask=1<<31;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.magenta;camera.allowMSAA=false;camera.allowHDR=false;camera.orthographicSize=1.7f;camera.aspect=1;camera.nearClipPlane=.1f;camera.farClipPlane=20;
                var grass=t.GetComponent<TerrainGrassRenderer>();double ready=EditorApplication.timeSinceStartup+.3;while(EditorApplication.timeSinceStartup<ready){EditorApplication.QueuePlayerLoopUpdate();yield return null;}
                for(int heading=0;heading<4;heading++)foreach(bool ortho in new[]{true,false})
                {
                    float angle=heading*Mathf.PI/2;camera.orthographic=ortho;camera.transform.position=root.transform.position+new Vector3(1,1,1)+new Vector3(Mathf.Sin(angle)*3,1,Mathf.Cos(angle)*3);camera.transform.LookAt(root.transform.position+new Vector3(1,.3f,1));
                    grass.enabled=false;var baseline=Pixels(camera,"Temp/GrassCamera-Empty.png");grass.enabled=true;var frontPixels=Pixels(camera,"Temp/GrassCamera-Front.png");int front=Difference(frontPixels,baseline);
                    if(heading==0&&ortho)
                    {
                        t.grassLighting.lightStrength=1;var brighter=Pixels(camera,"Temp/GrassCamera-Brighter.png");
                        TerrainValidation.Require(brighter.Sum(pixel=>(long)pixel.r+pixel.g+pixel.b)>frontPixels.Sum(pixel=>(long)pixel.r+pixel.g+pixel.b)+1000,"Grass lit strength visibly brightens the actual instanced draw");
                        t.grassLighting.lightStrength=.3f;output.AppendLine("Grass lit strength 0.3 -> 1 visibly brightens blades");
                        t.grassLighting.ambientStrength=1;var ambient=Pixels(camera,"Temp/GrassCamera-Ambient.png");
                        TerrainValidation.Require(ambient.Sum(pixel=>(long)pixel.r+pixel.g+pixel.b)>frontPixels.Sum(pixel=>(long)pixel.r+pixel.g+pixel.b)+1000,"Environment ambient must visibly lift actual grass, including shadowed blades");
                        t.grassLighting.ambientStrength=0;TerrainValidation.Require(Difference(Pixels(camera,"Temp/GrassCamera-NoAmbient.png"),frontPixels)==0,"Ambient strength zero must preserve the native grass appearance");
                        output.AppendLine("Ambient strength lifts grass; zero restores native lighting");
                        var roots=t.Cache.chunks[0].grass.Select(g=>g.position).ToArray();
                        t.grassGroundInset=.5f;var inset=Pixels(camera,"Temp/GrassCamera-GroundInset.png");
                        Func<Color32[],double> center=pixels=>pixels.Select((p,i)=>new{p,y=i/192}).Where(v=>v.p.r<250||v.p.g>5||v.p.b<250).Average(v=>v.y);
                        TerrainValidation.Require(center(inset)<center(frontPixels)-5,"Half-height inset must lower actual rendered blades toward the terrain");
                        TerrainValidation.Require(roots.SequenceEqual(t.Cache.chunks[0].grass.Select(g=>g.position)),"Ground inset must not move terrain roots or regenerate placements");
                        t.grassGroundInset=0;TerrainValidation.Require(Difference(Pixels(camera,"Temp/GrassCamera-NoInset.png"),frontPixels)==0,"Ground inset zero must preserve the native pivot");
                        output.AppendLine("Half-height ground inset lowers blades; roots unchanged; zero restores native pivot");
                        t.colorNoise.layer1.texture=Texture2D.whiteTexture;t.colorNoise.layer1.strength=1;t.colorNoise.layer1.gain=new Color(.5f,.5f,.5f);
                        var varied=Pixels(camera,"Temp/GrassCamera-ColorNoise.png");
                        TerrainValidation.Require(varied.Sum(pixel=>(long)pixel.r+pixel.g+pixel.b)<frontPixels.Sum(pixel=>(long)pixel.r+pixel.g+pixel.b)-1000,"Color noise gain changes actual grass colors");
                        t.colorNoise.affectGrass=false;TerrainValidation.Require(Difference(Pixels(camera,"Temp/GrassCamera-NoColorNoise.png"),frontPixels)==0,"Affect Grass off restores original grass colors");
                        t.colorNoise.layer1.strength=0;t.colorNoise.affectGrass=true;output.AppendLine("Color noise gain affects grass; disabling Affect Grass restores original colors");
                    }
                    var blade=(Mesh)typeof(TerrainGrassRenderer).GetField("blade",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(grass);var indices=blade.triangles;blade.triangles=indices.Select((value,index)=>indices[index%3==1?index+1:index%3==2?index-1:index]).ToArray();int reverse=Difference(Pixels(camera,"Temp/GrassCamera-Reversed.png"),baseline);blade.triangles=indices;
                    output.AppendLine($"heading {heading}; ortho {ortho}; generated {grass.InstanceCount}; front {front}; reversed {reverse}");File.WriteAllText("Temp/TerrainCameraRegression.txt",output.ToString());
                    if(!probe)TerrainValidation.Require(front>20&&reverse==0,"Grass must be visible through the actual instanced camera draw and its back faces culled: "+output);
                }
                File.WriteAllText("Temp/TerrainCameraRegression.txt",(probe?"PROBE ":"PASS ")+DateTime.UtcNow.ToString("O")+"; actual URP instanced grass visibility; Play Mode stopped: "+!EditorApplication.isPlaying+"\n"+output);
            }
            finally{EditorSceneManager.CloseScene(fixture,true);if(original.IsValid())SceneManager.SetActiveScene(original);RenderSettings.sun=originalSun;}
        }
    }
}
