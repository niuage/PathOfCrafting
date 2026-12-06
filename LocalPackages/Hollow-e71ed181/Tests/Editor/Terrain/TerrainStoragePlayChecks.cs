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
    public static class TerrainStoragePlayChecks
    {
        const string StatePath="Temp/TerrainStorageSession.json",Report="Temp/TerrainStoragePlay.txt",RuntimeReport="Temp/TerrainStorageRuntime.txt";
        [Serializable] sealed class Session {public string root,scene,previousStart,outcome;public long deadline;}
        static TerrainStoragePlayChecks(){EditorApplication.update+=Poll;EditorApplication.playModeStateChanged+=Changed;}
        static void Poll()
        {
            if(EditorApplication.isCompiling||EditorApplication.isUpdating)return;
            if(File.Exists("Temp/TerrainStoragePlay.request")&&!EditorApplication.isPlayingOrWillChangePlaymode)
            {
                File.Delete("Temp/TerrainStoragePlay.request");
                try
                {
                    var state=Create();state.previousStart=AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene);state.deadline=DateTime.UtcNow.AddMinutes(3).Ticks;File.WriteAllText(StatePath,JsonUtility.ToJson(state));
                    if(File.Exists(RuntimeReport))File.Delete(RuntimeReport);EditorSceneManager.playModeStartScene=AssetDatabase.LoadAssetAtPath<SceneAsset>(state.scene);EditorApplication.isPlaying=true;
                }
                catch(Exception error){File.WriteAllText(Report,"FAIL "+error);Debug.LogException(error);}
            }
            if(File.Exists("Temp/TerrainStorageBuild.request")&&!EditorApplication.isPlayingOrWillChangePlaymode&&!File.Exists(StatePath))
            {File.Delete("Temp/TerrainStorageBuild.request");BuildPlayer();}
            if(!File.Exists(StatePath)||!EditorApplication.isPlaying)return;
            var session=JsonUtility.FromJson<Session>(TerrainPackageFiles.ReadAllText(StatePath));
            if(File.Exists(RuntimeReport)||DateTime.UtcNow.Ticks>session.deadline)
            {session.outcome=File.Exists(RuntimeReport)?TerrainPackageFiles.ReadAllText(RuntimeReport):"FAIL: runtime storage check timed out";File.WriteAllText(StatePath,JsonUtility.ToJson(session));EditorApplication.isPlaying=false;}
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
                var required=new HashSet<string>();var forbidden=new HashSet<string>();var scene=EditorSceneManager.OpenScene(session.scene,OpenSceneMode.Additive);
                try
                {
                    foreach(var terrain in scene.GetRootGameObjects().SelectMany(root=>root.GetComponentsInChildren<MeshTerrain>(true)))
                    {
                        string stem=TerrainPersistence.DataFolder(terrain,session.scene)+"/Chunk 0 0";bool baked=terrain.storage==TerrainStorage.Baked;
                        foreach(var item in new[]{new{suffix=" Surface.asset",wanted=baked},new{suffix=" Grass.asset",wanted=baked&&terrain.grassEnabled&&terrain.bakeGrass},new{suffix=" Collision.asset",wanted=baked&&terrain.collision&&terrain.bakeCollision}})
                            (item.wanted?required:forbidden).Add(stem+item.suffix);
                    }
                }
                finally{EditorSceneManager.CloseScene(scene,true);}
                var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{scenes=new[]{session.scene},locationPathName="Temp/TerrainStoragePlayer.app",target=BuildTarget.StandaloneOSX,options=BuildOptions.Development|BuildOptions.DetailedBuildReport});
                if(report.summary.result!=BuildResult.Succeeded)throw new InvalidOperationException("Storage player build failed: "+report.summary.result+" / "+report.summary.totalErrors+" errors");
                File.WriteAllLines("Temp/TerrainStorageBuildWarnings.txt",report.steps.SelectMany(step=>step.messages).Where(message=>message.type==LogType.Warning||message.type==LogType.Error).Select(message=>message.content).Distinct());
                var packed=new HashSet<string>(report.packedAssets.SelectMany(asset=>asset.contents).Select(content=>content.sourceAssetPath));
                var missing=required.Except(packed).ToArray();var leaked=forbidden.Intersect(packed).ToArray();
                File.WriteAllLines("Temp/TerrainStoragePackedAssets.txt",packed.OrderBy(path=>path));
                if(missing.Length>0||leaked.Length>0)throw new InvalidOperationException("Packed storage dependencies: missing ["+string.Join(",",missing)+"], forbidden ["+string.Join(",",leaked)+"]");
                File.WriteAllText("Temp/TerrainStorageBuild.txt","PASS "+DateTime.UtcNow.ToString("O")+"; actual packed dependencies: "+required.Count+" required, "+forbidden.Count+" forbidden; "+report.summary.totalSize+" bytes; "+report.summary.totalWarnings+" warnings; Play Mode stopped: "+!EditorApplication.isPlaying);
            }
            catch(Exception error){File.WriteAllText("Temp/TerrainStorageBuild.txt","FAIL "+error);Debug.LogException(error);}
            finally
            {
                if(session!=null)AssetDatabase.DeleteAsset(session.root);
                foreach(var item in snapshots){File.WriteAllBytes(item.Key,item.Value);if(item.Key.StartsWith("Assets/",StringComparison.Ordinal))AssetDatabase.ImportAsset(item.Key,ImportAssetOptions.ForceUpdate);}
            }
        }
        static Session Create()
        {
            var session=new Session{root=TerrainAuthoring.Editor.TerrainSamplePaths.Root + "/TerrainValidation/Storage-"+Guid.NewGuid().ToString("N")};session.scene=session.root+"/Matrix.unity";
            Directory.CreateDirectory(session.root);AssetDatabase.Refresh();var previous=SceneManager.GetActiveScene();var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);SceneManager.SetActiveScene(scene);
            try
            {
                var terrains=new MeshTerrain[32];
                for(int i=0;i<terrains.Length;i++)
                {
                    var t=new GameObject("Storage "+i).AddComponent<MeshTerrain>();t.transform.position=new Vector3(i%8*8,0,i/8*8);t.samplesX=t.samplesZ=3;t.cellSize=Vector2.one;t.palette=TerrainPaletteBuilder.DefaultPalette();t.AddChunk(Vector2Int.zero);terrains[i]=t;TerrainPersistence.Reconcile(t);
                }
                // Leave old optional payload assets present but unreferenced, to
                // test actual player dependency filtering in the build check.
                EditorSceneManager.SaveScene(scene,session.scene);
                for(int i=0;i<terrains.Length;i++)
                {var t=terrains[i];t.storage=(i&1)==0?TerrainStorage.Baked:TerrainStorage.RegenerateOnLoad;t.grassEnabled=(i&2)!=0;t.collision=(i&4)!=0;t.bakeGrass=(i&8)!=0;t.bakeCollision=(i&16)!=0;if(i==31)t.gameObject.SetActive(false);}
                var probeType=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("TerrainAuthoring.Validation.TerrainStorageProbe")).FirstOrDefault(t=>t!=null);
                if(probeType==null)throw new InvalidOperationException("Storage validation runtime assembly missing");
                var probe=new GameObject("Storage probe").AddComponent(probeType);probeType.GetField("terrains").SetValue(probe,terrains);probeType.GetField("reportPath").SetValue(probe,Path.GetFullPath(RuntimeReport));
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
