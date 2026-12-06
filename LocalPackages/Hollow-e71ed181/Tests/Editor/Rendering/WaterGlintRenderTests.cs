using System.Collections;
using NUnit.Framework;
using TerrainAuthoring;
using TerrainAuthoring.WaterRendering;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace PixelDemo.Rendering.Tests
{
    public sealed class WaterGlintRenderTests
    {
        [UnityTest]
        public IEnumerator WaterStageUsesFinalPixelResolutionDuringCameraMovement()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            var originalDefault = GraphicsSettings.defaultRenderPipeline;
            var originalQuality = QualitySettings.renderPipeline;
            var scene = EditorSceneManager.NewPreviewScene();
            var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
            var pixel = ScriptableObject.CreateInstance<PixelRendererFeature>();
            var water = ScriptableObject.CreateInstance<WaterRendererFeature>();
            var outline = new Material(Shader.Find("Hidden/OutlineShader"));
            var composite = new Material(Shader.Find("Hidden/CompositeShader"));
            pixel.settings.width = pixel.settings.height = 64;
            pixel.settings.outlineMaterial = outline; pixel.settings.compositeMaterial = composite;
            pixel.settings.upscaleMaterial = null;
            renderer.rendererFeatures.Add(pixel); renderer.rendererFeatures.Add(water);
            var pipeline = UniversalRenderPipelineAsset.Create(renderer);
            pipeline.msaaSampleCount = 1;
            var profile = ScriptableObject.CreateInstance<WaterProfile>();
            profile.shallowColor = profile.deepColor = profile.shadowColor = Color.black;
            profile.foamColor = Color.white; profile.opacity = 1;
            profile.foamWidth = profile.intersectionWidth = profile.refractionStrength = 0;
            profile.reflectionQuality = WaterReflectionQuality.Disabled; profile.reflectionStrength = 0;
            profile.ambientStrength = profile.shadowStrength = 0; profile.cloudShadows = false;
            profile.glintDensity = 1; profile.glintSpeed = 0;
            // Eight final pixels per pattern row makes the camera phase measurable.
            profile.patternScale = Mathf.Sqrt(2);
            var material = profile.CreateMaterial();
            var surfaceMesh = new Mesh
            {
                vertices = new[] { new Vector3(-8,0,-8), new Vector3(8,0,-8), new Vector3(8,0,8), new Vector3(-8,0,8) },
                triangles = new[] { 0, 2, 1, 0, 3, 2 }
            };
            var surfaceObject = new GameObject("Glint fixture", typeof(MeshFilter), typeof(MeshRenderer));
            SceneManager.MoveGameObjectToScene(surfaceObject, scene);
            surfaceObject.layer = 31;
            surfaceObject.GetComponent<MeshFilter>().sharedMesh = surfaceMesh;
            var surfaceRenderer = surfaceObject.GetComponent<MeshRenderer>(); surfaceRenderer.sharedMaterial = material;
            var surface = surfaceObject.AddComponent<WaterSurface>();
            surface.profile = profile; surface.surfaceRenderers = new[] { surfaceRenderer };
            var cameraObject = new GameObject("Glint integration camera");
            SceneManager.MoveGameObjectToScene(cameraObject, scene);
            var camera = cameraObject.AddComponent<Camera>();
            camera.scene = scene; camera.enabled = false; camera.orthographic = true; camera.orthographicSize = 2;
            camera.nearClipPlane = .1f; camera.farClipPlane = 30;
            camera.cullingMask = 1 << 31; camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.black;
            camera.allowHDR = camera.allowMSAA = false;
            camera.transform.SetPositionAndRotation(new Vector3(0,8,-8), Quaternion.Euler(45,0,0));
            var lightObject = new GameObject("Glint fixture sun");
            SceneManager.MoveGameObjectToScene(lightObject, scene);
            var light = lightObject.AddComponent<Light>(); light.type = LightType.Directional; light.cullingMask = 1 << 31;
            light.transform.rotation = Quaternion.Euler(90, 0, 0);
            try
            {
                GraphicsSettings.defaultRenderPipeline = QualitySettings.renderPipeline = pipeline;
                yield return null; yield return null;
                foreach (int outputSize in new[] { 128, 256 })
                {
                    float minimum = float.MaxValue, maximum = 0;
                    for (int phase = 0; phase < 8; phase++)
                    {
                        camera.transform.position = new Vector3(0, 8, -8 + phase / 8f * (4f / 64 * Mathf.Sqrt(2)));
                        var pixels = Capture(camera, outputSize);
                        Assert.That(WaterRendererFeature.LastDrawnSurfaceCount(camera), Is.EqualTo(1));
                        int partial = 0;
                        foreach (var color in pixels) if (color.r > .001f && color.r < .999f) partial++;
                        Assert.That(partial, Is.Zero, "Water highlights must use the full highlight color, with no blended edge pixels");
                        float energy = 0;
                        // Compare the same interior block of final pixels, away from the plane's edges.
                        for (int y = 16; y < 48; y++)
                        for (int x = 16; x < 48; x++)
                        {
                            int px = Mathf.FloorToInt((x + .5f) * outputSize / 64);
                            int py = Mathf.FloorToInt((y + .5f) * outputSize / 64);
                            energy += pixels[py * outputSize + px].r;
                        }
                        minimum = Mathf.Min(minimum, energy); maximum = Mathf.Max(maximum, energy);
                    }
                    Assert.That(minimum, Is.GreaterThan(1), "Visible glints must reach the final camera color");
                    Assert.That(maximum / minimum, Is.LessThan(1.15f), $"Water highlights flicker while panning ({outputSize}px)");
                }
            }
            finally
            {
                GraphicsSettings.defaultRenderPipeline = originalDefault; QualitySettings.renderPipeline = originalQuality;
                EditorSceneManager.ClosePreviewScene(scene);
                Object.DestroyImmediate(pipeline); Object.DestroyImmediate(renderer);
                Object.DestroyImmediate(pixel); Object.DestroyImmediate(water);
                Object.DestroyImmediate(outline); Object.DestroyImmediate(composite);
                Object.DestroyImmediate(material); Object.DestroyImmediate(profile); Object.DestroyImmediate(surfaceMesh);
            }
            yield return null;
        }

        static Color[] Capture(Camera camera, int size)
        {
            var target = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var image = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            var previous = RenderTexture.active;
            try
            {
                RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = target });
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0,0,size,size), 0, 0); image.Apply();
                return image.GetPixels();
            }
            finally
            {
                RenderTexture.active = previous; RenderTexture.ReleaseTemporary(target); Object.DestroyImmediate(image);
            }
        }
    }
}
