using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
namespace TerrainAuthoring.Editor
{
    [InitializeOnLoad]
    internal static class TerrainFeedbackPreview
    {
        static TerrainWindow window;static Scene scene;static string settings;static MeshTerrain previous;static TerrainSceneAction action;
        static TerrainFeedbackPreview(){EditorApplication.update+=()=>{const string path="Temp/TerrainFeedbackPreview.request";if(!File.Exists(path)||EditorApplication.isCompiling||EditorApplication.isUpdating||TerrainGestureChecks.IsRunning)return;string request=TerrainPackageFiles.ReadAllText(path).Trim();File.Delete(path);try{if(request=="close")Close();else Open();}catch(Exception e){Debug.LogException(e);Close();}};}
        static void Open()
        {
            if(window)return;settings=JsonUtility.ToJson(TerrainSceneTool.Settings);previous=TerrainSceneTool.Current;action=TerrainSceneTool.Action;var active=SceneManager.GetActiveScene();scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            var terrain=new GameObject("Native Palette Preview").AddComponent<MeshTerrain>();terrain.transform.position=Vector3.one*100000;terrain.samplesX=terrain.samplesZ=3;terrain.grassEnabled=false;terrain.collision=false;terrain.palette=AssetDatabase.LoadAssetAtPath<TerrainPalette>(TerrainPaletteBuilder.PaletteFolder+"/Biomes - Icey.asset");terrain.AddChunk(Vector2Int.zero);TerrainPersistence.Reconcile(terrain);if(active.IsValid())SceneManager.SetActiveScene(active);
            TerrainSceneTool.Settings.mode=TerrainBrushMode.Smooth;TerrainSceneTool.Settings.strength=.2f;TerrainSceneTool.Settings.quickPaint=null;TerrainSceneTool.SetAction(TerrainSceneAction.Brush);
            window=ScriptableObject.CreateInstance<TerrainWindow>();window.titleContent=new GUIContent("Terrain Feedback Check");window.ShowUtility();window.position=new Rect(80,70,320,900);window.SetTerrain(terrain);window.CreateGUI();window.rootVisualElement.schedule.Execute(()=>window.rootVisualElement.Q<Button>("clear-quick-paint")?.Focus());
        }
        static void Close()
        {if(window)window.Close();window=null;if(scene.IsValid())EditorSceneManager.CloseScene(scene,true);scene=default;if(settings!=null)JsonUtility.FromJsonOverwrite(settings,TerrainSceneTool.Settings);settings=null;TerrainSceneTool.Current=previous;TerrainSceneTool.SetAction(action);}
    }
}
