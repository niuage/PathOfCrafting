using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace TerrainAuthoring.Editor
{
    public static class TerrainPathAuthoring
    {
        public static TerrainPath Create(MeshTerrain terrain,IReadOnlyList<Vector3> worldPoints)
        {
            if (!terrain || EditorUtility.IsPersistent(terrain) || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Select a scene terrain and stop Play Mode before drawing a path.");
            if (worldPoints == null || worldPoints.Count < 2) throw new ArgumentException("A path needs at least two points.");
            Undo.IncrementCurrentGroup(); int group=Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Create terrain path");
            var parent=terrain.transform.Find("Paths");
            if (!parent)
            {
                var folder=new GameObject("Paths"); SceneManager.MoveGameObjectToScene(folder,terrain.gameObject.scene);
                folder.transform.SetParent(terrain.transform,false); Undo.RegisterCreatedObjectUndo(folder,"Create paths group");parent=folder.transform;
            }
            var go=new GameObject(GameObjectUtility.GetUniqueNameForSibling(parent,"Path"));
            SceneManager.MoveGameObjectToScene(go,terrain.gameObject.scene);go.transform.SetParent(parent,false);go.transform.position=worldPoints[0];
            var container=go.AddComponent<SplineContainer>();var spline=new Spline();
            for(int i=0;i<worldPoints.Count;i++)spline.Add(new BezierKnot(go.transform.InverseTransformPoint(worldPoints[i])),TangentMode.AutoSmooth);
            container.Spline=spline;
            var path=go.AddComponent<TerrainPath>();path.terrain=terrain;path.Invalidate();
            // Prefer the first nongrass palette surface, falling back to the second slot.
            if(terrain.palette)for(int i=1;i<Mathf.Min(15,terrain.palette.slots.Length);i++)if(!terrain.palette.slots[i].grass){path.surface=i;break;}
            Undo.RegisterCreatedObjectUndo(go,"Create terrain path");Undo.FlushUndoRecordObjects();Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(go.scene);Selection.activeGameObject=go;SceneView.RepaintAll();return path;
        }
        internal static void Changed(TerrainPath path)
        {
            path.Invalidate();EditorUtility.SetDirty(path.Container);EditorUtility.SetDirty(path);
            PrefabUtility.RecordPrefabInstancePropertyModifications(path.Container);PrefabUtility.RecordPrefabInstancePropertyModifications(path);
            EditorSceneManager.MarkSceneDirty(path.gameObject.scene);SceneView.RepaintAll();
        }
        [MenuItem("GameObject/Terrain Authoring/Spline Path",false,12)]
        static void MenuCreate(MenuCommand command)=>TerrainPathTool.BeginDraw(command.context is GameObject go?go.GetComponentInParent<MeshTerrain>():null);
        [MenuItem("Tools/Terrain Authoring/Paths/Draw Path")]
        static void DrawMenu()=>TerrainPathTool.BeginDraw(Selection.activeGameObject?Selection.activeGameObject.GetComponentInParent<MeshTerrain>():null);
    }
}
