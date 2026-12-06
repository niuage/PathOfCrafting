using System.Collections.Generic;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;

namespace TerrainAuthoring.Editor
{
    [CustomEditor(typeof(WaterPolygon))]
    public sealed class WaterPolygonInspector:UnityEditor.Editor
    {
        bool showPoints;
        string feedback;
        public override void OnInspectorGUI()
        {
            var polygon=(WaterPolygon)target;var surface=polygon.GetComponent<WaterSurface>();
            using(new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                EditorGUI.BeginChangeCheck();string pondName=EditorGUILayout.DelayedTextField(new GUIContent("Pond Name","Scene object name, also shown in the Water list and Hierarchy. Press Enter to apply."),surface.name);
                if(EditorGUI.EndChangeCheck())WaterPolygonAuthoring.Rename(surface,pondName,out feedback);
                EditorGUI.BeginChangeCheck();var profile=(WaterProfile)EditorGUILayout.ObjectField("Water Profile",surface.profile,typeof(WaterProfile),false);
                if(EditorGUI.EndChangeCheck()){Undo.RecordObject(surface,"Change water profile");surface.profile=profile;EditorUtility.SetDirty(surface);PrefabUtility.RecordPrefabInstancePropertyModifications(surface);}
                if(!surface.profile&&GUILayout.Button("Create Water Profile…")){var created=WaterPolygonAuthoring.CreateProfile();if(created){Undo.RecordObject(surface,"Assign water profile");surface.profile=created;EditorUtility.SetDirty(surface);}}
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Outline",EditorStyles.boldLabel);
                EditorGUI.BeginChangeCheck();
                bool smooth=EditorGUILayout.Toggle(new GUIContent("Smooth Edges","Use Unity Auto Smooth for a curved shoreline. The original points remain editable."),polygon.SmoothEdges);
                int segments=polygon.CurveSegments;
                using(new EditorGUI.DisabledScope(!smooth))
                {
                    segments=EditorGUILayout.IntSlider(new GUIContent("Curve Segments","Line segments per spline span. Higher values create smoother curves with more mesh vertices."),segments,WaterPolygonGeometry.MinCurveSegments,WaterPolygonGeometry.MaxCurveSegments);
                }
                if(EditorGUI.EndChangeCheck())WaterPolygonAuthoring.ChangeSmoothing(polygon,smooth,segments,out feedback);
                var mesh=polygon.GetComponent<MeshFilter>().sharedMesh;
                if(mesh)EditorGUILayout.LabelField($"{polygon.Points.Count} control points · {mesh.vertexCount} mesh vertices · {mesh.GetIndexCount(0)/3} triangles",EditorStyles.miniLabel);
                if(smooth)EditorGUILayout.HelpBox("Unity Auto Smooth shapes the shoreline through the points. Drag points to reshape it; + inserts on the dotted control outline.",MessageType.Info);
                EditorGUILayout.Space();
                if(GUILayout.Button(WaterPolygonTool.IsActive&&WaterPolygonTool.Target==polygon?"Finish Editing Points":"Edit Points")){if(WaterPolygonTool.IsActive&&WaterPolygonTool.Target==polygon)WaterPolygonTool.Exit();else WaterPolygonTool.Edit(polygon);}
                EditorGUILayout.HelpBox("Drag points to reshape. Click + on an edge to insert a point. Select a point and press Delete to remove it. Use the Move tool / Transform Position Y for water height.",MessageType.Info);
                showPoints=EditorGUILayout.Foldout(showPoints,"Point coordinates",true);
                if(showPoints)for(int i=0;i<polygon.Points.Count;i++)
                {
                    EditorGUILayout.BeginHorizontal();EditorGUI.BeginChangeCheck();var point=EditorGUILayout.Vector2Field("Point "+(i+1),polygon.Points[i]);
                    if(EditorGUI.EndChangeCheck()){var next=new List<Vector2>(polygon.Points);next[i]=point;WaterPolygonAuthoring.Change(polygon,next,"Edit water point",out feedback);}
                    if(GUILayout.Button("+",GUILayout.Width(24))){var next=new List<Vector2>(polygon.Points);next.Insert(i+1,(next[i]+next[(i+1)%next.Count])*.5f);WaterPolygonAuthoring.Change(polygon,next,"Insert water point",out feedback);GUIUtility.ExitGUI();}
                    using(new EditorGUI.DisabledScope(polygon.Points.Count<=3))if(GUILayout.Button("−",GUILayout.Width(24))){var next=new List<Vector2>(polygon.Points);next.RemoveAt(i);WaterPolygonAuthoring.Change(polygon,next,"Delete water point",out feedback);GUIUtility.ExitGUI();}EditorGUILayout.EndHorizontal();
                }
            }
            if(!string.IsNullOrEmpty(feedback))EditorGUILayout.HelpBox(feedback,MessageType.Warning);
            if(!string.IsNullOrEmpty(polygon.MigrationMessage))EditorGUILayout.HelpBox(polygon.MigrationMessage,MessageType.Info);
            if(!string.IsNullOrEmpty(polygon.ValidationMessage))EditorGUILayout.HelpBox(polygon.ValidationMessage,MessageType.Warning);
            if(!surface.IsValid)EditorGUILayout.HelpBox(surface.ValidationMessage,MessageType.Warning);
            var status=WaterRendererSetup.ReadStatus();if(!status.Ready){EditorGUILayout.HelpBox(status.Message,MessageType.Warning);using(new EditorGUI.DisabledScope(!status.CanConfigure))if(GUILayout.Button("Enable Water Rendering"))WaterRendererSetup.Configure(WaterRendererSetup.ActivePipeline,out feedback);}
        }
    }
    [CustomEditor(typeof(WaterSurface))]
    public sealed class WaterSurfaceInspector:UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var surface=(WaterSurface)target;
            if(!surface.GetComponent<WaterPolygon>()){serializedObject.Update();EditorGUILayout.PropertyField(serializedObject.FindProperty("profile"));serializedObject.ApplyModifiedProperties();EditorGUILayout.HelpBox("Baked water mesh. Move this object to change its height. Draw a new polygon for an editable outline.",MessageType.Info);}
            if(!surface.IsValid)EditorGUILayout.HelpBox(surface.ValidationMessage,MessageType.Warning);
        }
    }
}
