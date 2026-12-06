using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace TerrainAuthoring.Editor
{
    [InitializeOnLoad]
    public static class TerrainAuthoringChecks
    {
        static TerrainAuthoringChecks()
        {
            EditorApplication.update+=()=>
            {
                if(!File.Exists("Temp/TerrainAuthoring.request") || EditorApplication.isCompiling || EditorApplication.isUpdating || TerrainGestureChecks.IsRunning)return;
                File.Delete("Temp/TerrainAuthoring.request");Run();
            };
        }
        [MenuItem("Tools/Terrain Authoring/Run Authoring UI Checks")]
        public static void Run()
        {
            Directory.CreateDirectory("Temp");
            var original=SceneManager.GetActiveScene();Scene fixture=default;
            var previousTerrain=TerrainSceneTool.Current;var previousSelection=TerrainSceneTool.SelectedChunk;
            try
            {
                TerrainValidation.Require(!EditorApplication.isPlayingOrWillChangePlaymode,"Authoring checks require Edit Mode.");
                fixture=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);SceneManager.SetActiveScene(fixture);
                var terrain=new GameObject("Chunk authoring fixture").AddComponent<MeshTerrain>();
                terrain.samplesX=5;terrain.samplesZ=3;terrain.cellSize=new Vector2(2,3);terrain.grassEnabled=false;
                terrain.transform.SetPositionAndRotation(new Vector3(7,4,-2),Quaternion.Euler(15,35,0));terrain.transform.localScale=Vector3.one*2;
                Require(TerrainSceneTool.ChunkAt(terrain,new Vector3(-.01f,80,-.01f))==new Vector2Int(-1,-1),"Negative coordinates must floor toward the previous chunk.");
                Require(TerrainSceneTool.ChunkAt(terrain,new Vector3(8,0,6))==Vector2Int.one,"Non-square chunk dimensions must snap at their shared boundary.");
                Require(TerrainSceneTool.EditChunk(terrain,Vector2Int.zero,TerrainSceneAction.AddChunk),"Add the initial chunk.");
                terrain.SetSample(0,0,3,ground:2,grass:GrassRule.Disabled);
                Require(TerrainSceneTool.EditChunk(terrain,Vector2Int.left,TerrainSceneAction.AddChunk),"Add a neighboring negative chunk.");
                var added=terrain.Find(Vector2Int.left);int seam=terrain.samplesX-1;
                Require(added.heights[seam]==3 && added.ground[seam]==2 && added.grass[seam]==GrassRule.Disabled,"Placement must preserve shared height, paint, and grass samples.");
                Require(!TerrainSceneTool.EditChunk(terrain,Vector2Int.left,TerrainSceneAction.AddChunk)&&terrain.chunks.Count==2,"Adding an occupied location must be a no-op.");
                Undo.PerformUndo();TerrainPersistence.Reconcile(terrain);
                Require(terrain.chunks.Count==1 && terrain.Find(Vector2Int.left)==null,"Add must be a single Undo action.");
                Undo.PerformRedo();TerrainPersistence.Reconcile(terrain);
                Require(terrain.Find(Vector2Int.left)!=null,"Redo must restore the added chunk.");
                Require(TerrainSceneTool.EditChunk(terrain,Vector2Int.left,TerrainSceneAction.SelectChunk)&&TerrainSceneTool.SelectedChunk==Vector2Int.left,"Select chunk must update the window selection.");
                Require(!TerrainSceneTool.EditChunk(terrain,Vector2Int.right,TerrainSceneAction.SelectChunk),"Empty locations cannot be selected as existing chunks.");
                Require(TerrainSceneTool.EditChunk(terrain,Vector2Int.zero,TerrainSceneAction.RemoveChunk),"Remove chunk.");
                Require(terrain.Find(Vector2Int.zero)==null && terrain.GetComponentsInChildren<TerrainChunkView>().Length==1,"Removed chunk views must be reconciled.");
                Undo.PerformUndo();TerrainPersistence.Reconcile(terrain);
                Require(terrain.Find(Vector2Int.zero).heights[0]==3 && terrain.GetComponentsInChildren<TerrainChunkView>().Length==2,"Remove Undo must restore source data and generated geometry.");
                terrain.transform.localScale=new Vector3(1,2,1);
                Require(!TerrainSceneTool.EditChunk(terrain,Vector2Int.right,TerrainSceneAction.AddChunk),"Unsupported transforms must not be edited.");terrain.transform.localScale=Vector3.one;
                for(int page=0;page<7;page++)CheckWindow(terrain,page);
                CheckWindow(null,0);
                File.WriteAllText("Temp/TerrainAuthoringChecks.txt","PASS: native UI Toolkit pages and stylesheet; empty state; negative/non-square snapping; transformed source; shared samples; occupied-location protection; chunk selection; add Undo/Redo; remove Undo and mesh restoration; invalid transform protection.\nPlay Mode stopped: "+!EditorApplication.isPlaying);
            }
            catch(Exception error){File.WriteAllText("Temp/TerrainAuthoringChecks.txt","FAIL "+error);Debug.LogException(error);}
            finally
            {
                if(fixture.IsValid())EditorSceneManager.CloseScene(fixture,true);
                if(original.IsValid())SceneManager.SetActiveScene(original);
                TerrainSceneTool.Current=previousTerrain;TerrainSceneTool.SelectChunk(previousSelection);
            }
        }
        static void CheckWindow(MeshTerrain terrain,int page)
        {
            var window=ScriptableObject.CreateInstance<TerrainWindow>();
            try
            {
                var serialized=new SerializedObject(window);serialized.FindProperty("terrain").objectReferenceValue=terrain;serialized.FindProperty("page").intValue=page;serialized.ApplyModifiedPropertiesWithoutUndo();
                window.CreateGUI();var root=window.rootVisualElement;
                Require(root.Q<Label>("window-title")!=null && root.Q<ScrollView>("authoring-scroll")!=null,"Window must build native UI Toolkit content.");
                Require(root.styleSheets.count>0,"Movable-package stylesheet must load.");
                Require(root.Query<IMGUIContainer>().ToList().Count==0,"Authoring pages must not wrap IMGUI.");
                Require(root.Q<Button>("select-objects")?.text=="Select objects","Every page must expose a clear exit to normal Scene object selection.");
                foreach(string name in new[]{"sculpt","paint","chunks","water","paths","scatter","export"})Require(root.Q<Button>("page-"+name)!=null,"Missing navigation page "+name);
                if(page==5)
                    foreach(string action in new[]{"Paint","Erase","Exclude","Draw Corridor","Draw Loop","Regenerate"})
                        Require(root.Query<Button>().ToList().Any(button=>button.text==action),"Missing scatter action "+action);
                if(page==2)Require(root.Q<Button>("tool-AddChunk")!=null && root.Q<Button>("tool-SelectChunk")!=null && root.Q<Button>("tool-RemoveChunk")!=null,"Chunk scene actions must be present.");
            }
            finally{UnityEngine.Object.DestroyImmediate(window);}
        }
        static void Require(bool value,string message)=>TerrainValidation.Require(value,message);
        public static void RunBatch()
        {
            EditorSceneManager.OpenScene(TerrainAuthoring.Editor.TerrainSamplePaths.Root + "/TerrainDemos/TerrainShowcase.unity");
            Run();Require(TerrainPackageFiles.ReadAllText("Temp/TerrainAuthoringChecks.txt").StartsWith("PASS"),"Authoring checks failed; see Temp/TerrainAuthoringChecks.txt.");
            TerrainValidation.Run();Require(TerrainPackageFiles.ReadAllText("Temp/TerrainValidation.txt").StartsWith("PASS"),"Terrain regression suite failed; see Temp/TerrainValidation.txt.");
        }
    }
}
