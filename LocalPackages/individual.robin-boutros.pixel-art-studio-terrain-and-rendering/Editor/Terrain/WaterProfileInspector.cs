using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace TerrainAuthoring.Editor
{
    [CustomEditor(typeof(WaterProfile)), CanEditMultipleObjects]
    public sealed class WaterProfileInspector : UnityEditor.Editor
    {
        static readonly Dictionary<string, string> HighlightLabels = new Dictionary<string, string>
        {
            { "glintDensity", "Density" },
            { "glintLength", "Maximum Length" },
            { "glintLengthVariation", "Length Variation" },
            { "glintLengthAnimation", "Length Animation" },
            { "glintLengthSpeed", "Length Animation Speed" },
            { "permanentGlintFraction", "Permanent Fraction" },
            { "glintSpeed", "Cycle Speed" }
        };

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var property = serializedObject.GetIterator();
            bool enter = true;
            while (property.NextVisible(enter))
            {
                enter = false;
                string label = HighlightLabels.TryGetValue(property.name, out var name) ? name : property.displayName;
                using (new EditorGUI.DisabledScope(property.name == "m_Script"))
                    EditorGUILayout.PropertyField(property, new GUIContent(label, property.tooltip), true);
            }
            if (serializedObject.ApplyModifiedProperties()) SceneView.RepaintAll();
        }
    }
}
