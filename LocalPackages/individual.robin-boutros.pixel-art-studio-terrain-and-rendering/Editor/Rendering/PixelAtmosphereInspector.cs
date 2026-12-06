using UnityEditor;

namespace PixelDemo.Atmosphere.Editor
{
    [CustomEditor(typeof(PixelAtmosphere))]
    public sealed class PixelAtmosphereInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            UnityEditor.EditorGUILayout.HelpBox("Assign settings assets for rain, night effects and projected rays. Lightning controls are in Rain Settings. Rays require the Pixel Renderer Feature and a directional main light with shadows enabled.", UnityEditor.MessageType.Info);
            serializedObject.Update();
            EditorGUILayout.LabelField("Scene View", EditorStyles.boldLabel);
            EditorGUI.BeginChangeCheck();
            var showRain = serializedObject.FindProperty(nameof(PixelAtmosphere.showRainInSceneView));
            EditorGUILayout.PropertyField(showRain, new UnityEngine.GUIContent("Show Rain in Scene View", showRain.tooltip));
            if (EditorGUI.EndChangeCheck())
            {
                serializedObject.ApplyModifiedProperties();
                SceneView.RepaintAll();
            }
            EditorGUILayout.Space();
            SettingsAssetInspector.Draw(target, serializedObject);
            EditorGUILayout.Space();
            var atmosphere = (PixelAtmosphere)target;
            using (new EditorGUI.DisabledScope(!atmosphere.CanPreviewLightning))
                if (UnityEngine.GUILayout.Button("Preview Lightning")) atmosphere.PreviewLightning();
        }
    }
}
