using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace PixelWorld.Editor
{
    public static class PixelLightTools
    {
        const string Materials = "Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Runtime/Rendering/Materials/";

        [MenuItem("GameObject/Pixel Rendering/Volume Light", false, 20)]
        static void CreateLight(MenuCommand command)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(Materials + "VolumeLight.mat");
            if (!material) { Debug.LogError("Volume light material is missing. Reimport the rendering package."); return; }
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "Volume Light";
            Object.DestroyImmediate(go.GetComponent<Collider>());
            GameObjectUtility.SetParentAndAlign(go, command.context as GameObject);
            go.transform.localPosition = Vector3.up;
            go.transform.localScale = Vector3.one * 6;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            Undo.RegisterCreatedObjectUndo(go, "Create volume light");
            Selection.activeGameObject = go;
        }

        [MenuItem("GameObject/Pixel Rendering/Firefly Lights", false, 21)]
        static void CreateFireflies(MenuCommand command)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(Materials + "FireflyLight.mat");
            if (!material) { Debug.LogError("Firefly light material is missing. Reimport the rendering package."); return; }
            var go = new GameObject("Firefly Lights");
            GameObjectUtility.SetParentAndAlign(go, command.context as GameObject);
            var particles = go.AddComponent<ParticleSystem>();
            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = particles.main;
            main.duration = 12; main.loop = true; main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(5, 9);
            main.startSpeed = new ParticleSystem.MinMaxCurve(.05f, .15f);
            main.startSize = new ParticleSystem.MinMaxCurve(1.5f, 2.5f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(.55f, 1, .1f), new Color(1, .85f, .15f));
            main.maxParticles = 80; main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = particles.emission; emission.rateOverTime = 5;
            var shape = particles.shape; shape.shapeType = ParticleSystemShapeType.Box; shape.scale = new Vector3(8, .8f, 8);
            var noise = particles.noise; noise.enabled = true; noise.strength = .25f; noise.frequency = .25f; noise.scrollSpeed = .15f;
            var fade = particles.colorOverLifetime; fade.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, .15f), new GradientAlphaKey(1, .7f), new GradientAlphaKey(0, 1) });
            fade.color = gradient;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            renderer.mesh = cube.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(cube);
            renderer.renderMode = ParticleSystemRenderMode.Mesh;
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            ConfigureStreams(renderer);
            Undo.RegisterCreatedObjectUndo(go, "Create firefly lights");
            Selection.activeGameObject = go;
        }

        public static void ConfigureStreams(ParticleSystemRenderer renderer)
        {
            // Center and Size make CPU-batched particles independent of the emitter transform.
            renderer.enableGPUInstancing = false;
            renderer.SetActiveVertexStreams(new List<ParticleSystemVertexStream>
            {
                ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Color,
                ParticleSystemVertexStream.Center, ParticleSystemVertexStream.SizeX
            });
        }
    }

    public sealed class PixelLightShaderGUI : ShaderGUI
    {
        public override void OnGUI(MaterialEditor editor, MaterialProperty[] properties)
        {
            EditorGUILayout.HelpBox("Requires Volume Lights on the camera's Pixel Renderer Feature. Use a unit cube: its world scale is the light diameter. Keep scale uniform. Opaque depth and normals receive lighting; transparent surfaces do not.", MessageType.Info);
            editor.PropertiesDefaultGUI(properties);
            var material = editor.target as Material;
            if (material && material.IsKeywordEnabled("_PARTICLE_STREAMS"))
            {
                EditorGUILayout.HelpBox("Mesh particles use Position, Color, Center and Size.X streams, without UVs. Particle size is the light diameter; alpha fades both light and halo.", MessageType.Info);
                var selected = Selection.activeGameObject ? Selection.activeGameObject.GetComponent<ParticleSystemRenderer>() : null;
                using (new EditorGUI.DisabledScope(!selected))
                    if (GUILayout.Button("Configure Selected Particle Streams"))
                    {
                        Undo.RecordObject(selected, "Configure light particle streams");
                        PixelLightTools.ConfigureStreams(selected);
                        EditorUtility.SetDirty(selected);
                    }
            }
            editor.RenderQueueField();
            editor.EnableInstancingField();
        }
    }
}
