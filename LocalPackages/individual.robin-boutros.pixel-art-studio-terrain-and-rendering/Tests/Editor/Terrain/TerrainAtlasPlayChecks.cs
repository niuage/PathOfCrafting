using System;
using System.IO;
using System.Collections.Generic;
using UnityEditor.Build.Reporting;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace TerrainAuthoring.Editor
{
    [InitializeOnLoad]
    public static class TerrainAtlasPlayChecks
    {
        const string StatePath="Temp/TerrainAtlasSession.json",Report="Temp/TerrainAtlasPlay.txt",RuntimeReport="Temp/TerrainAtlasRuntime.txt";
        [Serializable] sealed class Session {public string root,scene,previousStart,outcome;public long deadline;}
        static TerrainAtlasPlayChecks(){EditorApplication.update+=Poll;EditorApplication.playModeStateChanged+=Changed;}
        static void Poll()
        {
            if(EditorApplication.isCompiling||EditorApplication.isUpdating)return;
            if(File.Exists("Temp/TerrainAtlasPlay.request")&&!EditorApplication.isPlayingOrWillChangePlaymode)
            {
                File.Delete("Temp/TerrainAtlasPlay.request");
                try
                {
                    var state=Create();state.previousStart=AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene);state.deadline=DateTime.UtcNow.AddMinutes(3).Ticks;File.WriteAllText(StatePath,JsonUtility.ToJson(state));
                    if(File.Exists(RuntimeReport))File.Delete(RuntimeReport);EditorSceneManager.playModeStartScene=AssetDatabase.LoadAssetAtPath<SceneAsset>(state.scene);EditorApplication.isPlaying=true;
                }
                catch(Exception error){File.WriteAllText(Report,"FAIL "+error);Debug.LogException(error);}
            }
            if(File.Exists("Temp/TerrainAtlasBuild.request")&&!EditorApplication.isPlayingOrWillChangePlaymode&&!File.Exists(StatePath))
            {File.Delete("Temp/TerrainAtlasBuild.request");BuildPlayer();}
            if(!File.Exists(StatePath)||!EditorApplication.isPlaying)return;
            var session=JsonUtility.FromJson<Session>(TerrainPackageFiles.ReadAllText(StatePath));
            if(File.Exists(RuntimeReport)||DateTime.UtcNow.Ticks>session.deadline)
            {session.outcome=File.Exists(RuntimeReport)?TerrainPackageFiles.ReadAllText(RuntimeReport):"FAIL: runtime atlas check timed out";File.WriteAllText(StatePath,JsonUtility.ToJson(session));EditorApplication.isPlaying=false;}
        }
        static void Changed(PlayModeStateChange state)
        {
            if(state!=PlayModeStateChange.EnteredEditMode||!File.Exists(StatePath))return;
            var session=JsonUtility.FromJson<Session>(TerrainPackageFiles.ReadAllText(StatePath));EditorSceneManager.playModeStartScene=AssetDatabase.LoadAssetAtPath<SceneAsset>(session.previousStart);
            AssetDatabase.DeleteAsset(session.root);File.Delete(StatePath);File.WriteAllText(Report,(string.IsNullOrEmpty(session.outcome)?"FAIL: interrupted runtime check":session.outcome)+"\nPlay Mode stopped: "+!EditorApplication.isPlaying);
        }
        static void BuildPlayer()
        {
            Session session=null;var snapshots=new Dictionary<string,byte[]>();
            foreach(string path in new[]{"ProjectSettings/ProjectSettings.asset","ProjectSettings/GraphicsSettings.asset","ProjectSettings/QualitySettings.asset"}.Concat(AssetDatabase.FindAssets("t:RenderPipelineAsset").Concat(AssetDatabase.FindAssets("t:RenderPipelineGlobalSettings")).Select(AssetDatabase.GUIDToAssetPath)).Distinct())if(File.Exists(path))snapshots[path]=TerrainPackageFiles.ReadAllBytes(path);
            try
            {
                session=Create();if(File.Exists(RuntimeReport))File.Delete(RuntimeReport);
                var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{scenes=new[]{session.scene},locationPathName="Temp/TerrainAtlasPlayer.app",target=BuildTarget.StandaloneOSX,options=BuildOptions.Development|BuildOptions.DetailedBuildReport});
                if(report.summary.result!=BuildResult.Succeeded)throw new InvalidOperationException("Atlas player build failed: "+report.summary.result+" / "+report.summary.totalErrors+" errors");
                File.WriteAllLines("Temp/TerrainAtlasBuildWarnings.txt",report.steps.SelectMany(step=>step.messages).Where(message=>message.type==LogType.Warning||message.type==LogType.Error).Select(message=>message.content).Distinct());
                File.WriteAllText("Temp/TerrainAtlasBuild.txt","PASS "+DateTime.UtcNow.ToString("O")+"; "+report.summary.totalSize+" bytes; "+report.summary.totalWarnings+" warnings; Play Mode stopped: "+!EditorApplication.isPlaying);
            }
            catch(Exception error){File.WriteAllText("Temp/TerrainAtlasBuild.txt","FAIL "+error);Debug.LogException(error);}
            finally
            {
                if(session!=null)AssetDatabase.DeleteAsset(session.root);
                foreach(var item in snapshots){File.WriteAllBytes(item.Key,item.Value);if(item.Key.StartsWith("Assets/",StringComparison.Ordinal))AssetDatabase.ImportAsset(item.Key,ImportAssetOptions.ForceUpdate);}
            }
        }
        static Session Create()
        {
            var session=new Session{root=TerrainAuthoring.Editor.TerrainSamplePaths.Root + "/TerrainValidation/Atlas-"+Guid.NewGuid().ToString("N")};session.scene=session.root+"/Matrix.unity";
            Directory.CreateDirectory(session.root);AssetDatabase.Refresh();var previous=SceneManager.GetActiveScene();var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);SceneManager.SetActiveScene(scene);
            try
            {
                var probeType=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("TerrainAuthoring.Validation.TerrainAtlasProbe")).FirstOrDefault(t=>t!=null);
                if(probeType==null)throw new InvalidOperationException("Atlas validation runtime assembly missing");
                var probe=new GameObject("Atlas probe").AddComponent(probeType);probeType.GetField("palette").SetValue(probe,TerrainPaletteBuilder.DefaultPalette());probeType.GetField("reportPath").SetValue(probe,Path.GetFullPath(RuntimeReport));
                var lit=new Material(Shader.Find("Universal Render Pipeline/Lit"));AssetDatabase.CreateAsset(lit,session.root+"/Lit.mat");probeType.GetField("litOverride").SetValue(probe,lit);
                var unsupported=new Material(TerrainPaletteBuilder.DefaultPalette().terrainMaterial.shader);AssetDatabase.CreateAsset(unsupported,session.root+"/Unsupported.mat");probeType.GetField("unsupportedOverride").SetValue(probe,unsupported);
                var camera=new GameObject("Validation Camera").AddComponent<Camera>();camera.transform.position=new Vector3(28,55,-20);camera.transform.LookAt(new Vector3(28,0,12));camera.orthographic=true;camera.orthographicSize=40;
                new GameObject("Validation Light").AddComponent<Light>().type=LightType.Directional;
                EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene,session.scene);
            }
            catch{AssetDatabase.DeleteAsset(session.root);throw;}
            finally{EditorSceneManager.CloseScene(scene,true);if(previous.IsValid())SceneManager.SetActiveScene(previous);}
            return session;
        }
    }
}
