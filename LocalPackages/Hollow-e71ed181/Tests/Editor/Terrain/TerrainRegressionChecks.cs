using System;
using System.IO;
using System.Collections;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
namespace TerrainAuthoring.Editor
{
    [InitializeOnLoad]
    internal static class TerrainRegressionChecks
    {
        static TerrainRegressionChecks(){EditorApplication.update+=Poll;}
        static IEnumerator windowRun;
        static void Poll()
        {
            if(windowRun!=null){try{if(!windowRun.MoveNext()){(windowRun as IDisposable)?.Dispose();windowRun=null;File.WriteAllText("Temp/TerrainRegression.txt",TerrainPackageFiles.ReadAllText("Temp/TerrainWindowRegression.txt"));}}catch(Exception error){(windowRun as IDisposable)?.Dispose();windowRun=null;File.WriteAllText("Temp/TerrainRegression.txt","FAIL "+error);Debug.LogException(error);}return;}
            const string path="Temp/TerrainRegression.request";if(!File.Exists(path)||EditorApplication.isCompiling||EditorApplication.isUpdating||EditorApplication.isPlayingOrWillChangePlaymode)return;
            string action=TerrainPackageFiles.ReadAllText(path).Trim();File.Delete(path);
            try{if(action=="diagnose")Diagnose();else if(action=="window")windowRun=WindowSelection();else if(action=="water-target")File.WriteAllText("Temp/TerrainRegression.txt",CheckWaterTargetLifecycle());else throw new ArgumentException(action);}catch(Exception error){File.WriteAllText("Temp/TerrainRegression.txt","FAIL "+error);Debug.LogException(error);}
        }
        static IEnumerator WindowSelection()
        {
            var previousSelection=Selection.activeObject;var active=SceneManager.GetActiveScene();var previousCurrent=TerrainSceneTool.Current;var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);TerrainWindow window=null;
            try
            {
                var first=new GameObject("Selected terrain").AddComponent<MeshTerrain>();var second=new GameObject("Other terrain").AddComponent<MeshTerrain>();Selection.activeGameObject=first.gameObject;
                window=ScriptableObject.CreateInstance<TerrainWindow>();window.CreateGUI();
                TerrainValidation.Require(window.TargetTerrain==first,"Opening the authoring window must bind the already-selected terrain when multiple terrains exist");
                var workspace=window.rootVisualElement.Q(className:"workspace");TerrainValidation.Require(workspace.style.display==DisplayStyle.Flex&&window.rootVisualElement.Q<Button>("tool-RaiseLower")!=null,"Selected terrain exposes editing tools");
                Selection.activeGameObject=second.gameObject;yield return null;yield return null;TerrainValidation.Require(window.TargetTerrain==second,"Hierarchy selection updates authoring target");
                Selection.activeObject=previousSelection;window.SetTerrain(null);Selection.activeGameObject=first.gameObject;yield return null;yield return null;TerrainValidation.Require(window.TargetTerrain==first&&workspace.style.display==DisplayStyle.Flex,"Selection recovers empty target after a context change");
                File.WriteAllText("Temp/TerrainWindowRegression.txt","PASS "+DateTime.UtcNow.ToString("O")+"; selected-before-open; multiple terrains; selection updates; empty-state recovery; tools visible; Play Mode stopped: "+!EditorApplication.isPlaying);
            }
            finally{if(window)UnityEngine.Object.DestroyImmediate(window);EditorSceneManager.CloseScene(scene,true);if(active.IsValid())SceneManager.SetActiveScene(active);Selection.activeObject=previousSelection;TerrainSceneTool.Current=previousCurrent;}
        }
        public static string CheckWaterTargetLifecycle()
        {
            TerrainValidation.Require(!EditorApplication.isPlayingOrWillChangePlaymode,"Water window checks require Edit Mode.");
            for(int i=0;i<SceneManager.sceneCount;i++)TerrainValidation.Require(!SceneManager.GetSceneAt(i).isDirty,"Save modified scenes before water window checks.");
            var active=SceneManager.GetActiveScene();var previousSelection=Selection.objects;var previousCurrent=TerrainSceneTool.Current;
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);TerrainWindow window=null;
            try
            {
                SceneManager.SetActiveScene(scene);
                var terrain=new GameObject("Water target fixture").AddComponent<MeshTerrain>();
                var owned=new GameObject("Owned pond").AddComponent<WaterSurface>();owned.ownerTerrain=terrain;
                var child=new GameObject("Child pond").AddComponent<WaterSurface>();child.transform.SetParent(terrain.transform);
                new GameObject("Unrelated pond").AddComponent<WaterSurface>();
                window=ScriptableObject.CreateInstance<TerrainWindow>();window.SetTerrain(terrain);
                var serialized=new SerializedObject(window);serialized.FindProperty("page").intValue=3;serialized.ApplyModifiedPropertiesWithoutUndo();window.CreateGUI();
                var root=window.rootVisualElement;
                var changed=typeof(TerrainWindow).GetMethod("OnProjectChanged",BindingFlags.Instance|BindingFlags.NonPublic);
                TerrainValidation.Require(root.Query<TextField>("pond-name").ToList().Count==2,"Water lists owned and child surfaces, excluding unrelated surfaces.");
                // Keep live surfaces registered while the window retains the destroyed Unity reference.
                UnityEngine.Object.DestroyImmediate(terrain);
                changed.Invoke(window,null);
                TerrainValidation.Require(root.Query<TextField>("pond-name").ToList().Count==0&&root.Q(className:"workspace").style.display==DisplayStyle.None,"Destroyed targets rebuild into the empty state without stale pond controls.");
                window.SetTerrain(null);changed.Invoke(window,null);
                TerrainValidation.Require(root.Query<TextField>("pond-name").ToList().Count==0,"Unassigned targets remain safe with live water surfaces.");
                var replacement=new GameObject("Replacement target").AddComponent<MeshTerrain>();owned.ownerTerrain=replacement;
                window.SetTerrain(replacement);changed.Invoke(window,null);
                TerrainValidation.Require(root.Query<TextField>("pond-name").ToList().Count==1&&root.Q(className:"workspace").style.display==DisplayStyle.Flex,"Assigning another terrain restores its water list and workspace.");
                return "PASS: owned/child filtering; destroyed target project refresh; unassigned target; replacement target recovery.";
            }
            finally
            {
                if(window)UnityEngine.Object.DestroyImmediate(window);
                EditorSceneManager.CloseScene(scene,true);if(active.IsValid())SceneManager.SetActiveScene(active);
                Selection.objects=previousSelection;TerrainSceneTool.Current=previousCurrent;
            }
        }
        static void Diagnose()
        {
            var output=new System.Text.StringBuilder();output.AppendLine("Selection: "+Selection.activeObject+" / "+Selection.activeGameObject);output.AppendLine("Playing: "+EditorApplication.isPlaying);
            foreach(var window in Resources.FindObjectsOfTypeAll<TerrainWindow>())
            {
                var t=window.TargetTerrain;var root=window.rootVisualElement;var field=root.Q<UnityEditor.UIElements.ObjectField>("terrain-target");output.AppendLine($"Window {window.titleContent.text}; target {t}; valid {(bool)t}; field {field?.value}; attached {root.panel!=null}; workspace {root.Q(className:"workspace")?.style.display}; labels {string.Join(" | ",root.Query<HelpBox>().ToList().Select(b=>b.text))}");
            }
            foreach(var t in TerrainPersistence.All())
            {
                output.AppendLine($"Instance {t.GetEntityId()}; scene handle {t.gameObject.scene.handle}; preview {EditorSceneManager.IsPreviewScene(t.gameObject.scene)}; loaded {t.gameObject.scene.isLoaded}; flags {t.gameObject.hideFlags}; parent {t.transform.parent}; selected {Selection.activeGameObject==t.gameObject}");
                output.AppendLine($"Terrain {t.name}; scene {t.gameObject.scene.path}; pos {t.transform.position}; active {t.isActiveAndEnabled}; layer {t.terrainLayer}; chunks {t.chunks.Count}; grass {t.grassEnabled}; size {t.grassSize}; palette {t.palette?.name}; cache chunks {t.Cache?.chunks.Count}; stored {t.bakedData}");
                output.AppendLine("Appearance: "+JsonUtility.ToJson(t.appearance));
                foreach(var source in t.chunks)output.AppendLine($"Source {source.coordinate}: {t.SourceHash(source)} / grass {TerrainGrass.SourceHash(t,source)}");
                if(t.Cache)foreach(var c in t.Cache.chunks)output.AppendLine($"Cache {c.coordinate}: grass {c.grass.Count}; mesh {c.mesh?.vertexCount}; normals {(c.mesh&&c.mesh.normals.Length>0?c.mesh.normals[0]:Vector3.zero)}");
                var grass=t.GetComponent<TerrainGrassRenderer>();output.AppendLine($"Grass renderer {grass}; active {grass&&grass.isActiveAndEnabled}; visible instance count {grass?.InstanceCount}; material {t.palette?.grassMaterial?.shader?.name}");
            }
            foreach(var c in Resources.FindObjectsOfTypeAll<Camera>().Where(c=>c.gameObject.scene.IsValid()))output.AppendLine($"Camera {c.name}; type {c.cameraType}; scene {c.gameObject.scene.path}; pos {c.transform.position}; forward {c.transform.forward}; mask {c.cullingMask}; enabled {c.enabled}");
            File.WriteAllText("Temp/TerrainRegression.txt",output.ToString());
        }
    }
}
