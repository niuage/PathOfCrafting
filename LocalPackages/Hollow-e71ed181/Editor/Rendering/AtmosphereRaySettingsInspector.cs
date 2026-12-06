using UnityEditor;
using UnityEngine;

namespace PixelDemo.Atmosphere.Editor
{
    [CustomEditor(typeof(AtmosphereRaySettings)), CanEditMultipleObjects]
    public sealed class AtmosphereRaySettingsInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            EditorGUILayout.HelpBox("Assign this asset to Ray Settings on a Pixel Atmosphere component in each scene. Changes affect every scene using this asset.", MessageType.Info);
            DrawField("lightRays", "Enable Light Rays");
            using (new EditorGUI.DisabledScope(!serializedObject.FindProperty("lightRays").boolValue &&
                !serializedObject.FindProperty("lightRays").hasMultipleDifferentValues))
            {
                DrawField("rayPreview", "Preview");
                DrawSection("Projected Slices", "projectedSliceCount", "projectedSliceSpacing", "projectedSliceOpacity",
                    "projectedMaxOpacity", "projectedDayColor", "projectedNightColor", "projectedNightMultiplier",
                    "projectedRainMultiplier", "projectedAngleResponse", "projectedContactFade", "projectedObjectShadows", "projectedHeightRange");
                DrawSection("Projected Pattern", "projectedPatternEnabled", "projectedPattern", "projectedPatternScale",
                    "projectedPatternCutoff", "projectedEdgeWidth", "projectedPatternVelocity");
                if (!serializedObject.FindProperty("projectedPattern").hasMultipleDifferentValues &&
                    serializedObject.FindProperty("projectedPattern").objectReferenceValue == null &&
                    serializedObject.FindProperty("projectedPatternEnabled").boolValue)
                    EditorGUILayout.HelpBox("No pattern assigned: uses the scene's cloud noise. Assign a mask texture here or cloud noise on Cloud Shadow Manager to break up the beams.", MessageType.Info);
                DrawSection("Coverage", "rayFollowCamera", "rayFitCameraView", "rayVolume", "rayGroundHeight",
                    "rayFollowLookAhead", "rayHorizontalFeather", "rayVerticalFeather");
            }
            serializedObject.ApplyModifiedProperties();
        }

        void DrawSection(string title, params string[] fields)
        {
            EditorGUILayout.Space(4);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
                foreach (string field in fields) DrawField(field);
            }
        }

        void DrawField(string name, string label = null)
        {
            var property = serializedObject.FindProperty(name);
            label ??= name == "rayVolume" ? "Coverage Bounds" : ObjectNames.NicifyVariableName(name.StartsWith("projected") ? name.Substring(9) : name.Substring(3));
            EditorGUILayout.PropertyField(property, new GUIContent(label, property.tooltip), true);
        }
    }
}
