using System.Collections;
using NUnit.Framework;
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
    public sealed class PixelOutlineSamplingTests
    {
        Scene originalScene, scene;
        Light originalSun;
        RenderPipelineAsset originalDefault, originalQuality;
        UniversalRenderPipelineAsset pipeline;
        UniversalRendererData renderer;
        PixelRendererFeature feature;
        Camera camera;
        GameObject sphere;
        Material fill, outline, composite;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            originalScene = SceneManager.GetActiveScene();
            originalSun = RenderSettings.sun;
            originalDefault = GraphicsSettings.defaultRenderPipeline;
            originalQuality = QualitySettings.renderPipeline;
            scene = EditorSceneManager.NewPreviewScene();

            renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
            renderer.name = "Outline sampling test renderer";
            feature = ScriptableObject.CreateInstance<PixelRendererFeature>();
            outline = new Material(Shader.Find("Hidden/OutlineShader"));
            composite = new Material(Shader.Find("Hidden/CompositeShader"));
            feature.settings.width = feature.settings.height = 64;
            feature.settings.outlineMaterial = outline;
            feature.settings.compositeMaterial = composite;
            feature.settings.creaseAlpha = 0;
            // A nearest final upscale exposes the internal pixels without display interpolation.
            feature.settings.upscaleMaterial = null;
            renderer.rendererFeatures.Add(feature);
            pipeline = UniversalRenderPipelineAsset.Create(renderer);
            pipeline.msaaSampleCount = 1;
            GraphicsSettings.defaultRenderPipeline = QualitySettings.renderPipeline = pipeline;

            sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            SceneManager.MoveGameObjectToScene(sphere, scene);
            sphere.layer = 31;
            sphere.transform.position = new Vector3(5000, 0, 0);
            fill = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            fill.SetColor("_BaseColor", Color.red);
            sphere.GetComponent<Renderer>().sharedMaterial = fill;
            camera = new GameObject("Outline sampling test camera").AddComponent<Camera>();
            SceneManager.MoveGameObjectToScene(camera.gameObject, scene);
            camera.scene = scene;
            camera.enabled = false;
            camera.cullingMask = 1 << 31;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.green;
            camera.allowHDR = camera.allowMSAA = false;
            camera.orthographicSize = 1.4f;
            camera.fieldOfView = 40;
            camera.nearClipPlane = .1f;
            camera.farClipPlane = 20;
            camera.transform.position = new Vector3(5000, 0, -4);
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
            yield return null;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            GraphicsSettings.defaultRenderPipeline = originalDefault;
            QualitySettings.renderPipeline = originalQuality;
            if (scene.IsValid() && scene.isLoaded) EditorSceneManager.ClosePreviewScene(scene);
            if (originalScene.IsValid()) SceneManager.SetActiveScene(originalScene);
            RenderSettings.sun = originalSun;
            yield return null;
            yield return null;
            Object.DestroyImmediate(pipeline);
            Object.DestroyImmediate(renderer);
            Object.DestroyImmediate(feature);
            Object.DestroyImmediate(fill);
            Object.DestroyImmediate(outline);
            Object.DestroyImmediate(composite);
        }

        [UnityTest]
        public IEnumerator OutlinedSilhouettesKeepForegroundAndBackgroundColorsSeparate()
        {
            foreach (bool orthographic in new[] { true, false })
            foreach (var size in new[] { new Vector2Int(128, 128), new Vector2Int(137, 109), new Vector2Int(256, 192) })
            foreach (float phase in new[] { 0f, .017f, .043f })
            {
                camera.orthographic = orthographic;
                sphere.transform.position = new Vector3(5000 + phase, phase, 0);
                var pixels = Capture(size);
                int red = 0, green = 0, darkRed = 0, mixed = 0;
                foreach (var color in pixels)
                {
                    if (color.r > 240 && color.g < 4) red++;
                    if (color.g > 240 && color.r < 4) green++;
                    if (color.r > 16 && color.r < 220 && color.g < 4) darkRed++;
                    if (color.r > 4 && color.g > 4) mixed++;
                }
                string label = $"{(orthographic ? "Orthographic" : "Perspective")}, {size}, phase {phase}";
                Assert.That(red, Is.GreaterThan(50), label + ": visible sphere");
                Assert.That(green, Is.GreaterThan(500), label + ": visible background");
                Assert.That(darkRed, Is.GreaterThan(8), label + ": visible outline");
                Assert.That(mixed, Is.Zero, label + ": no ground-colored fringe mixed into the sphere/outline");
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator MissingOutlineMaterialsRetainFilteredDownsampling()
        {
            feature.settings.compositeMaterial = null;
            camera.orthographic = true;
            var pixels = Capture(new Vector2Int(128, 128));
            int mixed = 0;
            foreach (var color in pixels) if (color.r > 4 && color.g > 4) mixed++;
            Assert.That(mixed, Is.GreaterThan(8), "The no-outline path keeps its original filtered edge colors");
            yield return null;
        }

        [UnityTest]
        public IEnumerator EarlyWaterOutlinesSurviveGrassWhileVisibleLeavesMaskHiddenGeometry()
        {
            // Reflection captures use the same early opaque-outline stage as visible water.
            // A forward-only card models terrain grass: it writes actual opaque depth,
            // but deliberately omits the camera depth/normal prepass.
            camera.gameObject.AddComponent<TerrainAuthoring.WaterRendering.WaterReflectionCamera>();
            var card = GameObject.CreatePrimitive(PrimitiveType.Quad);
            SceneManager.MoveGameObjectToScene(card, scene);
            card.layer = 31;
            card.transform.position = new Vector3(5000, 0, 1);
            card.transform.localScale = Vector3.one * 8;
            var material = new Material(Shader.Find("Hidden/PixelDemo/Tests/Outline foliage coverage"));
            card.GetComponent<Renderer>().sharedMaterial = material;
            try
            {
                foreach (bool orthographic in new[] { true, false })
                {
                    camera.orthographic = orthographic;
                    foreach (bool leaves in new[] { false, true })
                    {
                        material.SetShaderPassEnabled("PixelFoliageDepth", leaves);
                        var pixels = Capture(new Vector2Int(128, 128));
                        int red = 0, green = 0, darkRed = 0;
                        foreach (var color in pixels)
                        {
                            if (color.r > 240 && color.g < 4) red++;
                            if (color.g > 240 && color.r < 4) green++;
                            if (color.r > 16 && color.r < 220 && color.g < 4) darkRed++;
                        }
                        string label = $"{(orthographic ? "Orthographic" : "Perspective")}, {(leaves ? "leaf" : "grass")} card";
                        Assert.That(red, Is.GreaterThan(50), label + ": visible foreground sphere");
                        Assert.That(green, Is.GreaterThan(500), label + ": visible card");
                        if (leaves)
                            Assert.That(darkRed, Is.Zero, label + ": visible leaves suppress hidden sphere outlines");
                        else
                            Assert.That(darkRed, Is.GreaterThan(8), label + ": grass retains foreground silhouettes");
                        yield return null;
                    }
                }
            }
            finally
            {
                Object.DestroyImmediate(card);
                Object.DestroyImmediate(material);
            }
        }

        Color32[] Capture(Vector2Int size)
        {
            camera.aspect = (float)size.x / size.y;
            var target = RenderTexture.GetTemporary(size.x, size.y, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var previous = RenderTexture.active;
            var image = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false, true);
            try
            {
                RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = target });
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
                image.Apply();
                return image.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(image);
            }
        }
    }
}
