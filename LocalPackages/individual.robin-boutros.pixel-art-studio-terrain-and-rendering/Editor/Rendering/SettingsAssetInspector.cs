using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace PixelDemo.Atmosphere.Editor
{
    // Scene providers expose asset references; edit settings on the assets themselves.
    public static class SettingsAssetInspector
    {
        public static void Draw(UnityEngine.Object provider, SerializedObject serialized)
        {
            serialized.Update();
            var property = serialized.GetIterator();
            bool enter = true;
            while (property.NextVisible(enter))
            {
                enter = false;
                var field = provider.GetType().GetField(property.name);
                bool section = field != null && typeof(ScriptableObject).IsAssignableFrom(field.FieldType);
                string label = section ? ObjectNames.NicifyVariableName(field.FieldType.Name.Replace("Atmosphere", "")) : property.displayName;
                using (new EditorGUI.DisabledScope(property.name == "m_Script"))
                    EditorGUILayout.PropertyField(property, new GUIContent(label), true);
                if (field == null || !typeof(ScriptableObject).IsAssignableFrom(field.FieldType)) continue;
                var asset = property.objectReferenceValue as ScriptableObject;
                if (asset == null)
                {
                    using (new EditorGUI.DisabledScope(Application.isPlaying))
                    if (GUILayout.Button("Create " + ObjectNames.NicifyVariableName(field.FieldType.Name)))
                    {
                        string path = EditorUtility.SaveFilePanelInProject("Create settings asset", field.FieldType.Name, "asset", "Choose a location for this section.");
                        if (string.IsNullOrEmpty(path)) continue;
                        asset = ScriptableObject.CreateInstance(field.FieldType);
                        // Also supports older scenes and freshly generated demo scenes.
                        foreach (var setting in field.FieldType.GetFields(BindingFlags.Public | BindingFlags.Instance))
                        {
                            var source = provider.GetType().GetProperty(setting.Name);
                            if (source != null) setting.SetValue(asset, source.GetValue(provider));
                        }
                        AssetDatabase.CreateAsset(asset, path);
                        property.objectReferenceValue = asset;
                    }
                    continue;
                }
            }
            serialized.ApplyModifiedProperties();
        }
    }

    [CustomEditor(typeof(CloudShadowManager))]
    public sealed class CloudShadowManagerInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI() => SettingsAssetInspector.Draw(target, serializedObject);
    }
}
