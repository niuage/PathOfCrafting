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
    public sealed class WaterDistortionRenderTests
    {
        [UnityTest]
        public IEnumerator DistortionReachesRefractionAndPlanarReflectionInBothRenderers()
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
            profile.foamColor = Color.white; profile.opacity = 0;
            profile.foamWidth = profile.intersectionWidth = profile.refractionStrength = 0;
            profile.reflectionQuality = WaterReflectionQuality.Disabled; profile.reflectionStrength = 0;
            profile.ambientStrength = profile.shadowStrength = 0; profile.cloudShadows = false;
            profile.glintDensity = 0; profile.glintSpeed = 0;
            profile.distortionSpeed = 0; profile.reflectionDistortion = 0;
            profile.waveStrength = profile.foamMotion = 0; profile.waveSpeed = 0;
            profile.patternScale = Mathf.Sqrt(2);
            var objectMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            objectMaterial.SetColor("_BaseColor", Color.white);
            foreach (var position in new[] { new Vector3(-.7f,-1,0), new Vector3(.7f,-1,.7f), new Vector3(0,1,.8f) })
            {
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                SceneManager.MoveGameObjectToScene(cube, scene); cube.layer = 31;
                cube.transform.position = position;
                cube.transform.localScale = new Vector3(.6f, 1, .6f);
                cube.GetComponent<MeshRenderer>().sharedMaterial = objectMaterial;
            }
            var material = profile.CreateMaterial();
            var surfaceMesh = new Mesh
            {
                vertices = new[] { new Vector3(-8,0,-8), new Vector3(8,0,-8), new Vector3(8,0,8), new Vector3(-8,0,8) },
                triangles = new[] { 0, 2, 1, 0, 3, 2 }
            };
            var surfaceObject = new GameObject("Distortion fixture", typeof(MeshFilter), typeof(MeshRenderer));
            SceneManager.MoveGameObjectToScene(surfaceObject, scene);
            surfaceObject.layer = 31;
            surfaceObject.GetComponent<MeshFilter>().sharedMesh = surfaceMesh;
            var surfaceRenderer = surfaceObject.GetComponent<MeshRenderer>(); surfaceRenderer.sharedMaterial = material;
            var surface = surfaceObject.AddComponent<WaterSurface>();
            surface.profile = profile; surface.surfaceRenderers = new[] { surfaceRenderer };
            var cameraObject = new GameObject("Distortion integration camera");
            SceneManager.MoveGameObjectToScene(cameraObject, scene);
            var camera = cameraObject.AddComponent<Camera>();
            camera.scene = scene; camera.enabled = false; camera.orthographic = true; camera.orthographicSize = 2;
            camera.nearClipPlane = .1f; camera.farClipPlane = 30;
            camera.cullingMask = 1 << 31; camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.black;
            camera.allowHDR = camera.allowMSAA = false;
            camera.transform.SetPositionAndRotation(new Vector3(0,8,-8), Quaternion.Euler(45,0,0));
            var lightObject = new GameObject("Distortion fixture sun");
            SceneManager.MoveGameObjectToScene(lightObject, scene);
            var light = lightObject.AddComponent<Light>(); light.type = LightType.Directional; light.cullingMask = 1 << 31;
            light.transform.rotation = Quaternion.Euler(90, 0, 0);
            try
            {
                GraphicsSettings.defaultRenderPipeline = QualitySettings.renderPipeline = pipeline;
                yield return null; yield return null;
                foreach (bool pixelMode in new[] { false, true })
                {
                    pixel.SetActive(pixelMode);
                    profile.reflectionQuality = WaterReflectionQuality.Disabled;
                    profile.reflectionStrength = profile.reflectionDistortion = profile.refractionStrength = 0;
                    Capture(camera, 256); // Warm renderer ownership before captures.
                    var still = Capture(camera, 256);
                    profile.refractionStrength = .03f;
                    var refracted = Capture(camera, 256);
                    Assert.That(ChangedPixels(still, refracted), Is.GreaterThan(20), $"Refraction must distort underwater objects ({pixelMode})");
                    profile.waveStrength = .3f;
                    Assert.That(ChangedPixels(refracted, Capture(camera, 256)), Is.GreaterThan(20), $"Broad waves must reach refraction ({pixelMode})");
                    profile.waveStrength = 0;
                    Assert.That(ChangedPixels(refracted, Capture(camera, 256)), Is.Zero, "Zero wave strength restores the original ripple field");
                    profile.refractionStrength = 0;
                    Assert.That(ChangedPixels(still, Capture(camera, 256)), Is.Zero, "Zero strength must restore still refraction");
                    profile.reflectionQuality = WaterReflectionQuality.High;
                    profile.reflectionStrength = 1; profile.reflectionTint = Color.white;
                    Capture(camera, 256);
                    var reflected = Capture(camera, 256);
                    profile.reflectionDistortion = .03f;
                    Assert.That(ChangedPixels(reflected, Capture(camera, 256)), Is.GreaterThan(20), $"Planar reflection must use the ripple field ({pixelMode})");
                    var rippledReflection = Capture(camera, 256);
                    profile.waveStrength = .3f;
                    Assert.That(ChangedPixels(rippledReflection, Capture(camera, 256)), Is.GreaterThan(20), $"Broad waves must reach planar reflection ({pixelMode})");
                    profile.waveStrength = 0;
                    profile.reflectionDistortion = 0;
                    Assert.That(ChangedPixels(reflected, Capture(camera, 256)), Is.Zero, "Zero strength must restore still reflection");
                }
            }
            finally
            {
                GraphicsSettings.defaultRenderPipeline = originalDefault; QualitySettings.renderPipeline = originalQuality;
                EditorSceneManager.ClosePreviewScene(scene);
                Object.DestroyImmediate(pipeline); Object.DestroyImmediate(renderer);
                Object.DestroyImmediate(pixel); Object.DestroyImmediate(water);
                Object.DestroyImmediate(outline); Object.DestroyImmediate(composite);
                Object.DestroyImmediate(material); Object.DestroyImmediate(objectMaterial); Object.DestroyImmediate(profile); Object.DestroyImmediate(surfaceMesh);
            }
            yield return null;
        }

        static int ChangedPixels(Color[] first, Color[] second)
        {
            int count = 0;
            for (int i = 0; i < first.Length; i++)
                if (Mathf.Abs(first[i].r - second[i].r) > .01f) count++;
            return count;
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
