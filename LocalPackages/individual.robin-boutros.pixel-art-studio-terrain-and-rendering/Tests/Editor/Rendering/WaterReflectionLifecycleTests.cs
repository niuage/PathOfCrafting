using System;
using System.Collections;
using System.Reflection;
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
    public sealed class WaterReflectionLifecycleTests
    {
        // Keep implementation access in this fixture; no runtime test API or assembly friendship needed.
        sealed class CachedCapture : IDisposable
        {
            static readonly Type ServiceType = typeof(WaterRendererFeature).Assembly.GetType("TerrainAuthoring.WaterRendering.WaterReflectionService");
            static readonly Type SourceType = typeof(WaterRendererFeature).Assembly.GetType("TerrainAuthoring.WaterRendering.WaterRenderSource");
            readonly Scene sourceScene;
            Scene providerScene;
            readonly WaterProfile profile;
            readonly object service, waterSource;
            public readonly Camera sourceCamera, reflectionCamera;
            public readonly GameObject reflectionObject;
            public readonly RenderTexture renderTarget, sampledTarget;
            public CachedCapture()
            {
                sourceScene = EditorSceneManager.NewPreviewScene();
                providerScene = EditorSceneManager.NewPreviewScene();
                profile = ScriptableObject.CreateInstance<WaterProfile>(); profile.reflectionQuality = WaterReflectionQuality.Low;
                var go = new GameObject("Surviving reflection source"); SceneManager.MoveGameObjectToScene(go, sourceScene);
                sourceCamera = go.AddComponent<Camera>(); sourceCamera.enabled = false;
                service = Activator.CreateInstance(ServiceType, new object[] { (Func<int>)(() => 1), (Func<bool>)(() => true), null, null });
                waterSource = Activator.CreateInstance(SourceType); SourceType.GetField("profile").SetValue(waterSource, profile);
                var key = Activator.CreateInstance(ServiceType.GetNestedType("Key", BindingFlags.NonPublic), new[] { (object)sourceCamera, waterSource, -1 });
                var capture = ServiceType.GetMethod("CreateCapture", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new[] { key });
                var type = capture.GetType();
                reflectionCamera = (Camera)type.GetField("camera").GetValue(capture); reflectionObject = reflectionCamera.gameObject;
                renderTarget = (RenderTexture)type.GetField("renderTarget").GetValue(capture);
                sampledTarget = ((RTHandle)type.GetField("handle").GetValue(capture)).rt;
                SceneManager.MoveGameObjectToScene(reflectionObject, providerScene);
                ((IDictionary)ServiceType.GetField("captures", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(service)).Add(key, capture);
                ((IDictionary)ServiceType.GetField("cameraSerial", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(service)).Add(sourceCamera, 1);
                type.GetField("serial").SetValue(capture, 1);
                Assert.That(Lookup(), Is.SameAs(capture), "The fixture must begin with a usable, current capture.");
            }
            public object Lookup() => ServiceType.GetMethod("For").Invoke(service, new[] { (object)sourceCamera, waterSource });
            public int Count => (int)ServiceType.GetProperty("CaptureCount").GetValue(service);
            public void Prune() => ServiceType.GetMethod("PruneDestroyedCameras", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(service, null);
            public void CloseProvider()
            {
                EditorSceneManager.ClosePreviewScene(providerScene); providerScene = default;
            }
            public void Dispose()
            {
                ((IDisposable)service).Dispose(); ((IDisposable)service).Dispose();
                if (providerScene.IsValid()) EditorSceneManager.ClosePreviewScene(providerScene);
                if (sourceScene.IsValid() && sourceScene.isLoaded) EditorSceneManager.ClosePreviewScene(sourceScene);
                if (profile) Object.DestroyImmediate(profile);
            }
        }

        [TestCase("scene")]
        [TestCase("camera component")]
        [TestCase("render target released")]
        [TestCase("render target destroyed")]
        [TestCase("sampled target released")]
        [TestCase("sampled target destroyed")]
        public void LostOwnedResourceIsRejectedAndPruned(string damage)
        {
            using (var fixture = new CachedCapture())
            {
                switch (damage)
                {
                    case "scene": fixture.CloseProvider(); break;
                    case "camera component":
                        // URP's required Camera dependency otherwise prevents component removal.
                        Object.DestroyImmediate(fixture.reflectionCamera.GetComponent<UniversalAdditionalCameraData>());
                        Object.DestroyImmediate(fixture.reflectionCamera);
                        Assert.That(!fixture.reflectionCamera && fixture.reflectionObject, Is.True);
                        break;
                    case "render target released": fixture.renderTarget.Release(); break;
                    case "render target destroyed": Object.DestroyImmediate(fixture.renderTarget); break;
                    case "sampled target released": fixture.sampledTarget.Release(); break;
                    case "sampled target destroyed": Object.DestroyImmediate(fixture.sampledTarget); break;
                }
                Assert.That((bool)fixture.sourceCamera, Is.True, "The source survives independently of capture resources.");
                Assert.That(fixture.Lookup(), Is.Null, "Never bind an invalid or stale capture.");
                fixture.Prune(); Assert.That(fixture.Count, Is.Zero);
                Assert.That(!fixture.reflectionObject && !fixture.renderTarget && !fixture.sampledTarget, Is.True, "Dispose all surviving owned resources, including a camera-less GameObject.");
            }
        }

        [Test]
        public void DestroyedSourceIsRejectedAndItsCaptureIsReleased()
        {
            using (var fixture = new CachedCapture())
            {
                Object.DestroyImmediate(fixture.sourceCamera.gameObject);
                Assert.That(fixture.Lookup(), Is.Null);
                fixture.Prune(); Assert.That(fixture.Count, Is.Zero);
                Assert.That(!fixture.reflectionObject && !fixture.renderTarget && !fixture.sampledTarget, Is.True);
            }
        }

        [UnityTest]
        public IEnumerator NextRenderRecreatesCaptureAfterItsSceneCloses()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            var originalGraphics = GraphicsSettings.defaultRenderPipeline; var originalQuality = QualitySettings.renderPipeline;
            var scene = EditorSceneManager.NewPreviewScene(); Scene losingScene = default;
            var data = ScriptableObject.CreateInstance<UniversalRendererData>();
            var feature = ScriptableObject.CreateInstance<WaterRendererFeature>(); feature.sceneViewReflections = false;
            data.rendererFeatures.Add(feature); var pipeline = UniversalRenderPipelineAsset.Create(data); pipeline.msaaSampleCount = 1;
            var profile = ScriptableObject.CreateInstance<WaterProfile>(); profile.reflectionQuality = WaterReflectionQuality.Low;
            var material = profile.CreateMaterial();
            var mesh = new Mesh { vertices = new[] { new Vector3(-3,0,-3), new Vector3(3,0,-3), new Vector3(3,0,3), new Vector3(-3,0,3) }, triangles = new[] { 0,2,1,0,3,2 } };
            mesh.RecalculateBounds();
            var surfaceObject = new GameObject("Reflection recovery water", typeof(MeshFilter), typeof(MeshRenderer));
            SceneManager.MoveGameObjectToScene(surfaceObject, scene); surfaceObject.layer = 31;
            surfaceObject.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = surfaceObject.GetComponent<MeshRenderer>(); renderer.sharedMaterial = material;
            var surface = surfaceObject.AddComponent<WaterSurface>(); surface.profile = profile; surface.surfaceRenderers = new[] { renderer };
            var cameraObject = new GameObject("Reflection recovery camera"); SceneManager.MoveGameObjectToScene(cameraObject, scene);
            var camera = cameraObject.AddComponent<Camera>(); camera.enabled = false; camera.scene = scene;
            camera.overrideSceneCullingMask = EditorSceneManager.GetSceneCullingMask(scene);
            camera.orthographic = true; camera.orthographicSize = 4; camera.nearClipPlane = .1f; camera.farClipPlane = 30;
            camera.cullingMask = 1 << 31; camera.allowHDR = camera.allowMSAA = false;
            camera.transform.SetPositionAndRotation(new Vector3(0,5,-5), Quaternion.Euler(45,0,0));
            var target = new RenderTexture(128,128,24); target.Create();
            try
            {
                GraphicsSettings.defaultRenderPipeline = QualitySettings.renderPipeline = pipeline;
                yield return null; yield return null;
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                RenderPipeline.SubmitRenderRequest(camera, request); RenderPipeline.SubmitRenderRequest(camera, request);
                Assert.That(feature.CompletedCaptureCount, Is.GreaterThan(0));
                for (int i = 0; i < 2; i++)
                {
                    var oldCamera = feature.LastReflectionCamera; Assert.That((bool)oldCamera, Is.True);
                    int completed = feature.CompletedCaptureCount, count = feature.ActiveCaptureCount;
                    losingScene = EditorSceneManager.NewPreviewScene(); SceneManager.MoveGameObjectToScene(oldCamera.gameObject, losingScene);
                    EditorSceneManager.ClosePreviewScene(losingScene); losingScene = default;
                    Assert.That(!oldCamera && camera, Is.True);
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    Assert.That(feature.CompletedCaptureCount, Is.EqualTo(completed + 1), "The next render must produce a fresh capture.");
                    Assert.That((bool)feature.LastReflectionCamera, Is.True);
                    Assert.That(ReferenceEquals(oldCamera, feature.LastReflectionCamera), Is.False);
                    Assert.That(feature.ActiveCaptureCount, Is.EqualTo(count), "Replace the dead entry without accumulating captures.");
                    Assert.That(WaterRendererFeature.LastDrawnSurfaceCount(camera), Is.EqualTo(1));
                }
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                feature.Dispose(); GraphicsSettings.defaultRenderPipeline = originalGraphics; QualitySettings.renderPipeline = originalQuality;
                if (losingScene.IsValid()) EditorSceneManager.ClosePreviewScene(losingScene);
                EditorSceneManager.ClosePreviewScene(scene); target.Release(); Object.DestroyImmediate(target);
                Object.DestroyImmediate(pipeline); Object.DestroyImmediate(data); Object.DestroyImmediate(feature);
                Object.DestroyImmediate(mesh); Object.DestroyImmediate(material); Object.DestroyImmediate(profile);
            }
            yield return null;
        }
    }
}
