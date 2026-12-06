using System.Linq;
using UnityEditor;
using UnityEngine;

namespace PixelDemo.Atmosphere.Editor
{
    [CustomEditor(typeof(AtmosphereRainSettings))]
    public sealed class AtmosphereRainSettingsInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            EditorGUILayout.Space();
            var providers = Object.FindObjectsByType<PixelAtmosphere>()
                .Where(p => p.atmosphereRainSettings == target && p.CanPreviewLightning).ToArray();
            using (new EditorGUI.DisabledScope(providers.Length == 0))
                if (GUILayout.Button(new GUIContent("Preview Lightning", "Trigger a strike using these settings, including the chance of a second flash. Works in Edit Mode and Play Mode.")))
                    foreach (var provider in providers) provider.PreviewLightning();
            if (providers.Length == 0)
                EditorGUILayout.HelpBox("To preview, assign this asset to an enabled Pixel Atmosphere in an open scene, then enable Rain and Lightning with nonzero intensity.", MessageType.Info);
        }
    }
}
