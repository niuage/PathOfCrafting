using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace PixelWorld.Editor
{
    public static class PixelRendererSetup
    {
        const string Materials = "Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Runtime/Rendering/Materials/";

        [MenuItem("Assets/Pixel Rendering/Configure Selected URP Renderer", true)]
        static bool CanConfigure() => Selection.activeObject is UniversalRendererData;

        [MenuItem("Assets/Pixel Rendering/Configure Selected URP Renderer")]
        static void ConfigureSelected()
        {
            var renderer = (UniversalRendererData)Selection.activeObject;
            string path = AssetDatabase.GetAssetPath(renderer);
            if (!path.StartsWith("Assets/"))
            {
                EditorUtility.DisplayDialog("Choose an editable renderer", "Duplicate the renderer into your Assets folder, then configure that copy.", "OK");
                return;
            }

            var outline = AssetDatabase.LoadAssetAtPath<Material>(Materials + "MAT_Outline.mat");
            var composite = AssetDatabase.LoadAssetAtPath<Material>(Materials + "MAT_Composite.mat");
            var upscale = AssetDatabase.LoadAssetAtPath<Material>(Materials + "MAT_SharpUpscale.mat");
            var atmosphere = AssetDatabase.LoadAssetAtPath<Material>(Materials + "Atmosphere.mat");
            if (!outline || !composite || !upscale || !atmosphere)
            {
                EditorUtility.DisplayDialog("Rendering resources unavailable", "Reimport 3D Pixel Art Studio - Terrain & Rendering to restore its rendering materials.", "OK");
                return;
            }

            Undo.RecordObject(renderer, "Configure pixel rendering");
            var feature = renderer.rendererFeatures.OfType<PixelRendererFeature>().FirstOrDefault();
            if (!feature)
            {
                feature = ScriptableObject.CreateInstance<PixelRendererFeature>();
                feature.name = "Pixel Rendering";
                AssetDatabase.AddObjectToAsset(feature, renderer);
                Undo.RegisterCreatedObjectUndo(feature, "Add pixel rendering");
                renderer.rendererFeatures.Add(feature);
            }
            Undo.RecordObject(feature, "Configure pixel rendering");
            feature.settings ??= new PixelRendererFeature.PixelSettings();
            feature.settings.outlineMaterial = outline;
            feature.settings.compositeMaterial = composite;
            feature.settings.upscaleMaterial = upscale;
            feature.settings.atmosphereMaterial = atmosphere;
            renderer.renderingMode = RenderingMode.Forward;
            renderer.intermediateTextureMode = IntermediateTextureMode.Always;
            renderer.SetDirty();
            EditorUtility.SetDirty(feature);
            EditorUtility.SetDirty(renderer);
            AssetDatabase.SaveAssetIfDirty(renderer);
            Selection.activeObject = renderer;
            EditorGUIUtility.PingObject(renderer);
            Debug.Log("Pixel rendering configured. Use this renderer in the active URP pipeline asset. Add PixelAtmosphere to a scene to enable atmosphere effects.", renderer);
        }
    }
}
