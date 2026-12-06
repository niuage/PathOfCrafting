using System.Linq;
using UnityEditor;
using UnityEngine;
namespace TerrainAuthoring.Editor
{
    [CustomEditor(typeof(TerrainQuickPaint))]
    internal sealed class TerrainQuickPaintInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();var terrain=TerrainSceneTool.Current;var names=Enumerable.Range(0,16).Select(i=>i==15?"16 · Void":(i+1)+" · "+(terrain&&terrain.palette&&terrain.palette.slots.Length>i?terrain.palette.slots[i].name:"Surface")).ToArray();
            var ground=serializedObject.FindProperty("ground");var wall=serializedObject.FindProperty("wall");ground.intValue=EditorGUILayout.Popup("Ground surface",ground.intValue,names);wall.intValue=EditorGUILayout.Popup("Wall surface",wall.intValue,names);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("grass"),new GUIContent("Grass rule"));EditorGUILayout.PropertyField(serializedObject.FindProperty("globalPreset"),new GUIContent("Show in all palettes"));
            EditorGUILayout.HelpBox("Sculpt tools apply ground and grass to the selected samples, and wall material to their eight-neighbor ring. The whole stroke supports one Undo.",MessageType.Info);serializedObject.ApplyModifiedProperties();
        }
    }
}
