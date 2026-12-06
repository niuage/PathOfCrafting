using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
namespace TerrainAuthoring.Editor
{
    [InitializeOnLoad]
    internal static class NativeReferencePlayChecks
    {
        const string State="Temp/NativeReferenceSession.json",Report="Temp/NativeReferencePlay.txt",Runtime="Temp/NativeReferenceRuntime.txt";
        [Serializable] sealed class Session {public int index;public string previous,results="";public long deadline;public bool attached;}
        static readonly string[] scenes={TerrainAuthoring.Editor.TerrainSamplePaths.Root + "/TerrainReference/Native Terrain Demo.unity",TerrainAuthoring.Editor.TerrainSamplePaths.Root + "/TerrainReference/Native Preset Demo.unity"};
        static NativeReferencePlayChecks(){EditorApplication.update+=Poll;EditorApplication.playModeStateChanged+=Changed;}
        static void Begin(Session state)
        {state.attached=false;state.deadline=DateTime.UtcNow.AddMinutes(4).Ticks;File.WriteAllText(State,JsonUtility.ToJson(state));if(File.Exists(Runtime))File.Delete(Runtime);EditorSceneManager.playModeStartScene=AssetDatabase.LoadAssetAtPath<SceneAsset>(scenes[state.index]);EditorApplication.isPlaying=true;}
        static void Poll()
        {
            if(EditorApplication.isCompiling||EditorApplication.isUpdating)return;
            if(File.Exists("Temp/NativeReferencePlay.request")&&!EditorApplication.isPlayingOrWillChangePlaymode&&!File.Exists(State))
            {File.Delete("Temp/NativeReferencePlay.request");Begin(new Session{previous=AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene)});}
            if(!File.Exists(State)||!EditorApplication.isPlaying)return;var state=JsonUtility.FromJson<Session>(TerrainPackageFiles.ReadAllText(State));
            if(!state.attached)
            {
                var type=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("TerrainAuthoring.Validation.NativeReferenceProbe")).First(t=>t!=null);var probe=new GameObject("Native reference probe").AddComponent(type);type.GetField("reportPath").SetValue(probe,Path.GetFullPath(Runtime));state.attached=true;File.WriteAllText(State,JsonUtility.ToJson(state));
            }
            if(File.Exists(Runtime)||DateTime.UtcNow.Ticks>state.deadline)
            {state.results+=(File.Exists(Runtime)?TerrainPackageFiles.ReadAllText(Runtime):"FAIL native scene timed out")+"\n";File.WriteAllText(State,JsonUtility.ToJson(state));EditorApplication.isPlaying=false;}
        }
        static void Changed(PlayModeStateChange mode)
        {
            if(mode!=PlayModeStateChange.EnteredEditMode||!File.Exists(State))return;var state=JsonUtility.FromJson<Session>(TerrainPackageFiles.ReadAllText(State));state.index++;
            if(state.index<scenes.Length&&!state.results.Contains("FAIL"))EditorApplication.delayCall+=()=>Begin(state);
            else{EditorSceneManager.playModeStartScene=AssetDatabase.LoadAssetAtPath<SceneAsset>(state.previous);File.WriteAllText(Report,state.results+"Play Mode stopped: "+!EditorApplication.isPlaying);File.Delete(State);}
        }
    }
}
