using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace TerrainAuthoring.Editor
{
    [InitializeOnLoad]
    public static class TerrainWorkflowChecks
    {
        static TerrainWorkflowChecks(){EditorApplication.update+=()=>{if(File.Exists("Temp/TerrainWorkflow.request")&&!EditorApplication.isCompiling&&!EditorApplication.isUpdating){File.Delete("Temp/TerrainWorkflow.request");Run();}};}
        [MenuItem("Tools/Terrain Authoring/Run Persistence and Performance Checks")]
        public static void Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Stop Play Mode first.");
            string root="Assets/TerrainAuthoring/Editor/Workflow-"+Guid.NewGuid().ToString("N");Directory.CreateDirectory(root);AssetDatabase.Refresh();
            var original=SceneManager.GetActiveScene();Scene scene=default;
            try
            {
                scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);SceneManager.SetActiveScene(scene);
                var t=new GameObject("Workflow terrain").AddComponent<MeshTerrain>();t.samplesX=t.samplesZ=5;var chunk=t.AddChunk(Vector2Int.zero);t.SetSample(0,0,2);TerrainPersistence.Reconcile(t);
                EditorSceneManager.SaveScene(scene,root+"/Original.unity");var cache=t.Cache;
                EditorSceneManager.SaveScene(scene,root+"/Saved As.unity");TerrainValidation.Require(t.Cache!=cache && t.Cache.owner.Contains("Saved As.unity"),"Save As must isolate caches.");
                var duplicate=UnityEngine.Object.Instantiate(t.gameObject).GetComponent<MeshTerrain>();TerrainPersistence.Reconcile(duplicate);duplicate.SetSample(0,0,7);TerrainPersistence.Reconcile(duplicate);
                TerrainValidation.Require(duplicate.Cache!=t.Cache && t.chunks[0].heights[0]==2,"Object duplication shares editable state/cache.");
                t.Cache=null;TerrainPersistence.Reconcile(t);TerrainValidation.Require(t.Cache.chunks[0].mesh.vertexCount>0 && t.chunks[0].heights[0]==2,"Missing cache recovery.");
                TerrainPersistence.Persist(t,root+"/Authoring.prefab");
                var prefab=PrefabUtility.SaveAsPrefabAsset(t.gameObject,root+"/Authoring.prefab");
                var instance=(GameObject)PrefabUtility.InstantiatePrefab(prefab,scene);var it=instance.GetComponent<MeshTerrain>();TerrainPersistence.Reconcile(it);
                using(var stroke=new TerrainStroke(it,"Prefab sculpt")){it.SetSample(1,1,5);stroke.Finish();}
                TerrainValidation.Require(t.chunks[0].heights[6]==0,"Prefab sculpt changed original.");
                PrefabUtility.RevertPrefabInstance(instance,InteractionMode.AutomatedAction);TerrainPersistence.Reconcile(it);TerrainValidation.Require(it.chunks[0].heights[6]==0,"Prefab Revert did not restore source.");
                using(var stroke=new TerrainStroke(it,"Prefab sculpt")){it.SetSample(1,1,6);stroke.Finish();}
                PrefabUtility.ApplyPrefabInstance(instance,InteractionMode.AutomatedAction);
                var loaded=PrefabUtility.LoadPrefabContents(root+"/Authoring.prefab");
                try
                {
                    var pt=loaded.GetComponent<MeshTerrain>();TerrainValidation.Require(pt.chunks[0].heights[6]==6,"Prefab Apply lost source.");TerrainPersistence.Persist(pt,root+"/Authoring.prefab");PrefabUtility.SaveAsPrefabAsset(loaded,root+"/Authoring.prefab");
                }
                finally{PrefabUtility.UnloadPrefabContents(loaded);}
                string variantPath=root+"/Variant.prefab";var variant=PrefabUtility.SaveAsPrefabAsset(instance,variantPath);TerrainValidation.Require(variant&&variant.GetComponent<MeshTerrain>().chunks[0].heights[6]==6,"Variant source lost.");
                UnityEngine.Object.DestroyImmediate(instance);UnityEngine.Object.DestroyImmediate(t.gameObject);UnityEngine.Object.DestroyImmediate(duplicate.gameObject);
                var native=new GameObject("Native prefab terrain").AddComponent<MeshTerrain>();native.samplesX=native.samplesZ=3;native.AddChunk(Vector2Int.zero);native.SetSample(0,0,3);
                string nativePath=root+"/Native.prefab";PrefabUtility.SaveAsPrefabAsset(native.gameObject,nativePath);TerrainPrefabIntegration.Prepare(nativePath);
                var prepared=AssetDatabase.LoadAssetAtPath<GameObject>(nativePath).GetComponent<MeshTerrain>();TerrainValidation.Require(prepared.bakedData && prepared.bakedData.owner.StartsWith(nativePath+"|") && EditorUtility.IsPersistent(prepared.bakedData.chunks[0].surface),"Native prefab creation must bake owned cache assets.");
                UnityEngine.Object.DestroyImmediate(native.gameObject);
                string benchmark=Benchmark();
                File.WriteAllText("Temp/TerrainWorkflowChecks.txt","PASS "+DateTime.UtcNow.ToString("O")+"\nSave As, object duplication, missing-cache recovery, prefab instance sculpt/Revert/Apply, variant source; native prefab cache ownership.\n"+benchmark+"\nPlay Mode stopped: "+!EditorApplication.isPlaying+"\n");
            }
            catch(Exception error){File.WriteAllText("Temp/TerrainWorkflowChecks.txt","FAIL "+error);Debug.LogException(error);}
            finally{if(scene.IsValid())EditorSceneManager.CloseScene(scene,true);if(original.IsValid())SceneManager.SetActiveScene(original);AssetDatabase.DeleteAsset(root);}
        }
        static string Benchmark()
        {
            var go=new GameObject("4x4 benchmark");go.transform.position=Vector3.one*10000;var t=go.AddComponent<MeshTerrain>();t.palette=TerrainPaletteBuilder.DefaultPalette();
            try
            {
                for(int z=0;z<4;z++)for(int x=0;x<4;x++)t.AddChunk(new Vector2Int(x,z));
                var clock=System.Diagnostics.Stopwatch.StartNew();TerrainPersistence.Reconcile(t);clock.Stop();double initial=clock.Elapsed.TotalMilliseconds;
                var views=t.GetComponentsInChildren<TerrainChunkView>();var revisions=views.Select(v=>v.colliderRevision).ToArray();long allocated=GC.GetAllocatedBytesForCurrentThread();clock.Restart();
                using(var stroke=new TerrainStroke(t)){var s=new TerrainBrushSettings{radius=4,amount=1,strength=1};TerrainBrush.Apply(t,TerrainBrush.Selection(t,new Vector3(20,0,20),s),s);stroke.Finish();}
                clock.Stop();allocated=GC.GetAllocatedBytesForCurrentThread()-allocated;int changed=views.Where((v,i)=>v.colliderRevision!=revisions[i]).Count();TerrainValidation.Require(changed==1,"Local benchmark stroke rebuilt "+changed+" chunk colliders.");
                int grass=t.Cache.chunks.Sum(c=>c.grass.Count),batches=t.Cache.chunks.Sum(c=>Mathf.CeilToInt(c.grass.Count/1023f));
                string allocation=allocated>0?allocated+" bytes":"unavailable (runtime counter returned zero)";
                return $"4x4 chunks; 33x33 samples; 2-unit cells; 3 grass subdivisions. Initial build {initial:F1} ms; one-chunk stroke {clock.Elapsed.TotalMilliseconds:F1} ms; managed allocation {allocation}; grass {grass}; maximum unculled instancing batches {batches}. Target <100 ms: {clock.Elapsed.TotalMilliseconds<100}.";
            }
            finally{UnityEngine.Object.DestroyImmediate(go);}
        }
    }
}
