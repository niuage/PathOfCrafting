using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerrainAuthoring.Editor
{
    internal static class WaterPolygonAuthoring
    {
        internal static string NextPondName(Scene scene)
        {
            var names=new HashSet<string>(scene.GetRootGameObjects().SelectMany(root=>root.GetComponentsInChildren<Transform>(true)).Select(t=>t.name),StringComparer.OrdinalIgnoreCase);
            for(int number=1;;number++){string name=$"Pond {number:00}";if(!names.Contains(name))return name;}
        }
        internal static bool Rename(WaterSurface surface,string name,out string message)
        {
            message=null;
            if(!surface||EditorUtility.IsPersistent(surface)||EditorApplication.isPlayingOrWillChangePlaymode){message="Rename a water object in the scene or Prefab Mode while Play Mode is stopped.";return false;}
            name=name?.Trim();
            if(string.IsNullOrEmpty(name)||name.Any(char.IsControl)){message="Enter a pond name with visible text on a single line.";return false;}
            var go=surface.gameObject;if(go.name==name)return true;
            Undo.RecordObject(go,"Rename pond");go.name=name;EditorUtility.SetDirty(go);
            PrefabUtility.RecordPrefabInstancePropertyModifications(go);EditorSceneManager.MarkSceneDirty(go.scene);return true;
        }
        internal static bool Change(WaterPolygon polygon,IReadOnlyList<Vector2> points,string label,out string message)
        {
            if(!polygon||EditorUtility.IsPersistent(polygon)||EditorApplication.isPlayingOrWillChangePlaymode){message="Edit a water object in the scene or Prefab Mode while Play Mode is stopped.";return false;}
            Undo.RecordObject(polygon,label);if(!polygon.TrySetPoints(points,out message))return false;
            EditorUtility.SetDirty(polygon);PrefabUtility.RecordPrefabInstancePropertyModifications(polygon);EditorSceneManager.MarkSceneDirty(polygon.gameObject.scene);SceneView.RepaintAll();return true;
        }
        internal static bool ChangeSmoothing(WaterPolygon polygon,bool enabled,int segments,out string message)
        {
            if(!polygon||EditorUtility.IsPersistent(polygon)||EditorApplication.isPlayingOrWillChangePlaymode){message="Edit a water object in the scene or Prefab Mode while Play Mode is stopped.";return false;}
            Undo.RecordObject(polygon,"Change water edge smoothing");
            if(!polygon.TrySetSmoothing(enabled,segments,out message))return false;
            EditorUtility.SetDirty(polygon);PrefabUtility.RecordPrefabInstancePropertyModifications(polygon);EditorSceneManager.MarkSceneDirty(polygon.gameObject.scene);SceneView.RepaintAll();return true;
        }
        internal static WaterPolygon Create(IReadOnlyList<Vector3> worldPoints,MeshTerrain owner,WaterProfile profile)
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Stop Play Mode before drawing water.");
            if(worldPoints==null||worldPoints.Count<3)throw new ArgumentException("Draw at least three points.");
            var origin=new Vector3(worldPoints.Average(p=>p.x),worldPoints[0].y,worldPoints.Average(p=>p.z));
            var points=worldPoints.Select(p=>new Vector2(p.x-origin.x,p.z-origin.z)).ToArray();
            if(!WaterPolygonGeometry.TryTriangulate(points,out _,out string message))throw new ArgumentException(message);
            Undo.IncrementCurrentGroup();int group=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("Create water polygon");
            var go=new GameObject(NextPondName(owner?owner.gameObject.scene:SceneManager.GetActiveScene()));go.SetActive(false);
            if(owner)SceneManager.MoveGameObjectToScene(go,owner.gameObject.scene);
            go.transform.position=origin;go.layer=owner?owner.terrainLayer:0;
            var polygon=go.AddComponent<WaterPolygon>();var surface=go.GetComponent<WaterSurface>();surface.ownerTerrain=owner;surface.profile=profile;
            if(!polygon.TrySetPoints(points,out message)){UnityEngine.Object.DestroyImmediate(go);throw new ArgumentException(message);}
            surface.hideFlags|=HideFlags.HideInInspector;
            if(owner)go.transform.SetParent(GetWaterParent(owner),true);
            go.SetActive(true);Undo.RegisterCreatedObjectUndo(go,"Create water polygon");
            // Component reordering uses Undo itself: creation must be recorded first.
            for(int i=0;i<4;i++)if(!UnityEditorInternal.ComponentUtility.MoveComponentUp(polygon))break;
            UnityEditorInternal.InternalEditorUtility.SetIsInspectorExpanded(go.GetComponent<MeshFilter>(),false);
            UnityEditorInternal.InternalEditorUtility.SetIsInspectorExpanded(go.GetComponent<MeshRenderer>(),false);
            Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(go.scene);Selection.activeGameObject=go;return polygon;
        }
        static Transform GetWaterParent(MeshTerrain owner)
        {
            var parent=owner.transform.Find("Water");
            if(parent)return parent;
            var group=new GameObject("Water");group.layer=owner.terrainLayer;
            SceneManager.MoveGameObjectToScene(group,owner.gameObject.scene);
            group.transform.SetParent(owner.transform,false);
            Undo.RegisterCreatedObjectUndo(group,"Create water group");
            return group.transform;
        }
        internal static WaterProfile CreateProfile()
        {
            string path=EditorUtility.SaveFilePanelInProject("Create Water Profile","Water Profile","asset","Choose where to save this water's appearance.");if(string.IsNullOrEmpty(path))return null;
            var profile=ScriptableObject.CreateInstance<WaterProfile>();AssetDatabase.CreateAsset(profile,path);AssetDatabase.SaveAssetIfDirty(profile);return profile;
        }
        [MenuItem("GameObject/Terrain Authoring/Polygon Water",false,11)]
        static void MenuCreate(MenuCommand command)=>WaterPolygonTool.BeginDraw(command.context is GameObject go?go.GetComponentInParent<MeshTerrain>():null);
        [MenuItem("Tools/Terrain Authoring/Water/Draw Polygon")]
        static void DrawMenu()=>WaterPolygonTool.BeginDraw(Selection.activeGameObject?Selection.activeGameObject.GetComponentInParent<MeshTerrain>():null);
    }
}
