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
    public static class TerrainPaletteUndoChecks
    {
        static string folder,path;static byte[] before;static TerrainPalette palette;static Scene scene,previous;
        static TerrainPaletteUndoChecks(){EditorApplication.update+=()=>{if(File.Exists("Temp/TerrainPaletteUndo.request")&&!EditorApplication.isCompiling&&!EditorApplication.isUpdating){File.Delete("Temp/TerrainPaletteUndo.request");Run();}};}
        static void Run()
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode||palette)return;
            try
            {
                folder="Assets/TerrainAuthoring/Editor/PaletteUndo-"+Guid.NewGuid().ToString("N");Directory.CreateDirectory(folder);AssetDatabase.Refresh();path=folder+"/Palette.asset";
                previous=SceneManager.GetActiveScene();scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);SceneManager.SetActiveScene(scene);
                palette=ScriptableObject.CreateInstance<TerrainPalette>();palette.name="Palette fixture";palette.resolution=32;AssetDatabase.CreateAsset(palette,path);TerrainPaletteBuilder.Build(palette);
                int revision=palette.revision;TerrainPaletteBuilder.Build(palette);TerrainValidation.Require(palette.revision==revision,"Unchanged explicit rebuild must preserve content revision");
                before=TerrainPackageFiles.ReadAllBytes(path);palette.name="Unsaved palette label";EditorUtility.SetDirty(palette);
                var terrain=new GameObject("Unrelated terrain").AddComponent<MeshTerrain>();terrain.samplesX=terrain.samplesZ=3;terrain.AddChunk(Vector2Int.zero);TerrainPersistence.Reconcile(terrain);
                using(var stroke=new TerrainStroke(terrain)){terrain.SetSample(0,0,2);stroke.Finish();}
                Undo.PerformUndo();EditorApplication.delayCall+=CheckUnrelated;
            }
            catch(Exception error){Finish(error);}
        }
        static void CheckUnrelated()
        {
            try
            {
                TerrainValidation.Require(before.SequenceEqual(TerrainPackageFiles.ReadAllBytes(path))&&palette.name=="Unsaved palette label"&&EditorUtility.IsDirty(palette),"Terrain Undo must not rebuild/save an unrelated dirty palette");
                palette.name="Palette fixture";TerrainPaletteBuilder.Build(palette);
                Undo.IncrementCurrentGroup();Undo.SetCurrentGroupName("Palette tint regression");Undo.RecordObject(palette,"Palette tint regression");palette.slots[0].tint=Color.red;Undo.FlushUndoRecordObjects();TerrainPaletteBuilder.Build(palette);
                Undo.PerformUndo();EditorApplication.delayCall+=CheckPaletteUndo;
            }
            catch(Exception error){Finish(error);}
        }
        static void CheckPaletteUndo()
        {
            try
            {
                TerrainValidation.Require(palette.slots[0].tint==Color.white&&!EditorUtility.IsDirty(palette),"Palette Undo must rebuild/save its own resources");
                string copy=folder+"/Disk.asset";File.Copy(path,copy);AssetDatabase.ImportAsset(copy);TerrainValidation.Require(AssetDatabase.LoadAssetAtPath<TerrainPalette>(copy).slots[0].tint==Color.white,"Palette Undo lost saved source");
                Undo.PerformRedo();EditorApplication.delayCall+=()=>
                {
                    try{TerrainValidation.Require(palette.slots[0].tint==Color.red&&!EditorUtility.IsDirty(palette),"Palette Redo must rebuild/save its own resources");Finish(null);}
                    catch(Exception error){Finish(error);}
                };
            }
            catch(Exception error){Finish(error);}
        }
        static void Finish(Exception error)
        {
            File.WriteAllText("Temp/TerrainPaletteUndo.txt",error==null?"PASS "+DateTime.UtcNow.ToString("O")+"; unrelated dirty palette remains unsaved; palette Undo/Redo rebuilds its own assets; unchanged rebuild revision stable; Play Mode stopped: "+!EditorApplication.isPlaying:"FAIL "+error);
            if(error!=null)Debug.LogException(error);if(scene.IsValid())EditorSceneManager.CloseScene(scene,true);if(previous.IsValid())SceneManager.SetActiveScene(previous);if(folder!=null)AssetDatabase.DeleteAsset(folder);palette=null;
        }
    }
}
