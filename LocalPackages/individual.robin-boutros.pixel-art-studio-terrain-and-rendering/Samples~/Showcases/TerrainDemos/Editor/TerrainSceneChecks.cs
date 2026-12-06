using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TerrainAuthoring;
using TerrainAuthoring.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
namespace PixelDemo
{
    [InitializeOnLoad]
    public static class TerrainSceneChecks
    {
        const string StatePath="Temp/TerrainPlayState.json",Report="Temp/TerrainPlayChecks.txt";
        [Serializable] sealed class State
        {
            public string original,phase;public int index;public double started;
            public List<string> errors=new List<string>(),results=new List<string>();
            public bool originalOptionsEnabled;public int originalOptions;
        }
        static State state;
        static double next;
        static TerrainSceneChecks()
        {
            if(File.Exists(StatePath))state=JsonUtility.FromJson<State>(File.ReadAllText(StatePath));
            EditorApplication.update+=Tick;EditorApplication.playModeStateChanged+=Mode;Application.logMessageReceived+=Log;
            if(state!=null)EditorApplication.delayCall+=Resume;
        }
        static void Save()=>File.WriteAllText(StatePath,JsonUtility.ToJson(state));
        static void Log(string message,string stack,LogType type){if(state!=null&&(type==LogType.Error||type==LogType.Exception||type==LogType.Assert)){state.errors.Add(message);Save();}}
        [MenuItem("Tools/Terrain Authoring/Run Scene Smoke Checks")]
        public static void Run()
        {
            if(state!=null||EditorApplication.isPlayingOrWillChangePlaymode)return;
            if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
            state=new State{original=SceneManager.GetActiveScene().path,originalOptionsEnabled=EditorSettings.enterPlayModeOptionsEnabled,originalOptions=(int)EditorSettings.enterPlayModeOptions};StartCase();
        }
        static void StartCase()
        {
            EditorSceneManager.OpenScene(state.index==1?TerrainDemoSetup.PaletteScene:TerrainDemoSetup.TerrainScene);
            if(state.index==2)foreach(var t in TerrainPersistence.All())t.storage=TerrainStorage.RegenerateOnLoad;
            EditorSettings.enterPlayModeOptionsEnabled=state.index==3;
            EditorSettings.enterPlayModeOptions=EnterPlayModeOptions.DisableDomainReload;
            state.phase="starting";state.started=EditorApplication.timeSinceStartup;Save();EditorApplication.isPlaying=true;
        }
        static void Resume(){if(EditorApplication.isPlaying){state.phase="running";state.started=EditorApplication.timeSinceStartup;Save();}else if(state.phase=="stopping")QueueNext();}
        static void Mode(PlayModeStateChange mode)
        {
            if(state==null)return;
            if(mode==PlayModeStateChange.EnteredPlayMode){state.phase="running";state.started=EditorApplication.timeSinceStartup;Save();}
            if(mode==PlayModeStateChange.EnteredEditMode){if(state.phase!="stopping")state.errors.Add("Play Mode interrupted.");QueueNext();}
        }
        static void QueueNext(){state.phase="next";Save();next=EditorApplication.timeSinceStartup+1;}
        static void Tick()
        {
            if(state==null)
            {
                if(File.Exists("Temp/TerrainPlay.request")&&!EditorApplication.isCompiling&&!EditorApplication.isUpdating){File.Delete("Temp/TerrainPlay.request");Run();}
                return;
            }
            if(state.phase=="next" && !EditorApplication.isPlayingOrWillChangePlaymode && EditorApplication.timeSinceStartup>=next)
            {if(state.errors.Count>0||++state.index>=4)Finish();else StartCase();return;}
            if(state.phase!="running"||!EditorApplication.isPlaying||EditorApplication.timeSinceStartup-state.started<3)return;
            try
            {
                var terrains=UnityEngine.Object.FindObjectsByType<MeshTerrain>();if(terrains.Length==0)throw new Exception("No terrain in scene.");
                foreach(var t in terrains)
                {
                    TerrainValidation.Require(t.Cache&&t.Cache.chunks.Count>=t.chunks.Count,"Missing baked terrain cache.");
                    TerrainValidation.Require(t.GetComponentsInChildren<MeshCollider>().Length==t.chunks.Count,"Missing terrain collider.");
                    TerrainValidation.Require(t.GetComponent<TerrainGrassRenderer>().InstanceCount>0,"Grass renderer submitted no instances.");
                    TerrainValidation.Require(t.palette.terrainMaterial.shader.isSupported&&t.palette.grassMaterial.shader.isSupported,"Terrain shaders unsupported.");
                }
                Capture(Camera.main,"Temp/TerrainScene-"+state.index+".png");
                state.results.Add("Case "+state.index+": "+(state.index==1?"palette comparison":state.index==2?"regenerate on load":state.index==3?"domain reload disabled":"baked valley")+", chunks="+terrains.Sum(t=>t.chunks.Count)+", grass="+terrains.Sum(t=>t.GetComponent<TerrainGrassRenderer>().InstanceCount));
            }
            catch(Exception e){state.errors.Add(e.ToString());}
            finally{state.phase="stopping";Save();EditorApplication.isPlaying=false;}
        }
        public static void Capture(Camera camera,string path)
        {
            var rt=new RenderTexture(1280,720,24,RenderTextureFormat.ARGB32);var image=new Texture2D(1280,720,TextureFormat.RGBA32,false);var old=RenderTexture.active;
            try{rt.Create();RenderPipeline.SubmitRenderRequest(camera,new UniversalRenderPipeline.SingleCameraRequest{destination=rt});RenderTexture.active=rt;image.ReadPixels(new Rect(0,0,1280,720),0,0);image.Apply();File.WriteAllBytes(path,image.EncodeToPNG());}
            finally{RenderTexture.active=old;rt.Release();UnityEngine.Object.DestroyImmediate(rt);UnityEngine.Object.DestroyImmediate(image);}
        }
        static void Finish()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode){state.phase="stopping";Save();EditorApplication.isPlaying=false;return;}
            var completed=state;state=null;File.Delete(StatePath);EditorSettings.enterPlayModeOptionsEnabled=completed.originalOptionsEnabled;EditorSettings.enterPlayModeOptions=(EnterPlayModeOptions)completed.originalOptions;
            if(!string.IsNullOrEmpty(completed.original))EditorSceneManager.OpenScene(completed.original);
            File.WriteAllText(Report,(completed.errors.Count==0?"PASS":"FAIL")+" "+DateTime.UtcNow.ToString("O")+"\n"+string.Join("\n",completed.results)+"\n"+string.Join("\n",completed.errors)+"\nPlay Mode stopped: "+!EditorApplication.isPlaying+"\n");
            Debug.Log("Terrain scene checks complete; Play Mode stopped.");
        }
    }
}
