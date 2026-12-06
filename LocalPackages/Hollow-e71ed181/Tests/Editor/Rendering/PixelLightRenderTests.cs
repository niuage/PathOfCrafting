using System.Collections;
using System.Collections.Generic;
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
    public sealed class PixelLightRenderTests
    {
        [UnityTest]
        public IEnumerator VolumesRespectRadiusNormalsOcclusionShadowsAndParticleCenters()
        {
            Assert.That(EditorApplication.isPlayingOrWillChangePlaymode, Is.False);
            var oldDefault = GraphicsSettings.defaultRenderPipeline;
            var oldQuality = QualitySettings.renderPipeline;
            bool oldAsyncCompilation = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            var previousScene = SceneManager.GetActiveScene();
            var scene = EditorSceneManager.NewPreviewScene();
            GameObject particleObject = null;
            var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
            var feature = ScriptableObject.CreateInstance<PixelRendererFeature>();
            feature.settings.width = feature.settings.height = 128;
            renderer.rendererFeatures.Add(feature);
            var pipeline = UniversalRenderPipelineAsset.Create(renderer); pipeline.msaaSampleCount = 1;
            var lightMaterial = new Material(Shader.Find("Pixel Art/Volume Light"));
            var wallMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            wallMaterial.SetColor("_BaseColor", Color.black);
            wallMaterial.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            wallMaterial.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            var wall = GameObject.CreatePrimitive(PrimitiveType.Quad);
            SceneManager.MoveGameObjectToScene(wall, scene);
            wall.layer = 31;
            wall.transform.position = new Vector3(0,0,2); wall.transform.localScale = Vector3.one * 20;
            wall.GetComponent<MeshRenderer>().sharedMaterial = wallMaterial;
            var volume = GameObject.CreatePrimitive(PrimitiveType.Cube);
            SceneManager.MoveGameObjectToScene(volume, scene);
            volume.layer = 31;
            volume.transform.localScale = Vector3.one * 6;
            volume.GetComponent<MeshRenderer>().sharedMaterial = lightMaterial;
            var cameraObject = new GameObject("Volume test camera");
            SceneManager.MoveGameObjectToScene(cameraObject, scene);
            var camera = cameraObject.AddComponent<Camera>(); camera.enabled = false; camera.scene = scene;
            camera.orthographic = true; camera.orthographicSize = 4;
            camera.transform.position = new Vector3(0,0,-6);
            camera.nearClipPlane = .1f; camera.farClipPlane = 30;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.black;
            camera.allowHDR = camera.allowMSAA = false;
            camera.cullingMask = 1 << 31;
            try
            {
                GraphicsSettings.defaultRenderPipeline = QualitySettings.renderPipeline = pipeline;
                yield return null; yield return null;
                lightMaterial.SetColor("_LightColor", Color.red);
                lightMaterial.SetFloat("_HaloIntensity", 0); lightMaterial.SetFloat("_Intensity", 1);
                lightMaterial.SetFloat("_Falloff", 1); lightMaterial.SetFloat("_LightSteps", 0);
                Compile(lightMaterial);
                var smooth = Capture(camera);
                Assert.That(At(smooth, 0, 0).r, Is.GreaterThan(.2f), "Light must reach a surface inside its sphere");
                Assert.That(At(smooth, 3.5f, 0).r, Is.LessThan(.01f), "Outside the sphere stays unlit");
                Assert.That(At(smooth, 0, 0).g, Is.LessThan(.01f));
                lightMaterial.SetFloat("_LightSteps", 4);
                var bands = Capture(camera);
                var levels = new HashSet<int>();
                for (int x = 40; x < 88; x++) levels.Add(Mathf.RoundToInt(bands[64 * 128 + x].r * 255));
                Assert.That(levels.Count, Is.InRange(2, 5), "Surface falloff must quantize into distinct bands");
                wall.transform.rotation = Quaternion.Euler(0,180,0);
                lightMaterial.SetFloat("_NormalWrap", 0);
                Assert.That(At(Capture(camera),0,0).r, Is.LessThan(.01f), "Backfaces must not receive light");
                wall.transform.rotation = Quaternion.identity;
                lightMaterial.SetFloat("_LightSteps", 0);
                var blocker = GameObject.CreatePrimitive(PrimitiveType.Cube);
                SceneManager.MoveGameObjectToScene(blocker, scene);
                blocker.layer = 31;
                blocker.GetComponent<MeshRenderer>().sharedMaterial = wallMaterial;
                blocker.transform.position = new Vector3(.6f,0,1);
                blocker.transform.localScale = new Vector3(.45f,4,.35f);
                yield return null;
                lightMaterial.DisableKeyword("_SCREEN_SHADOWS");
                float unshadowed = At(Capture(camera),1.2f,0).r;
                lightMaterial.EnableKeyword("_SCREEN_SHADOWS");
                lightMaterial.SetFloat("_ShadowSteps",32); lightMaterial.SetFloat("_ShadowThickness",.5f);
                Compile(lightMaterial);
                float shadowed = At(Capture(camera),1.2f,0).r;
                Assert.That(unshadowed, Is.GreaterThan(.1f));
                Assert.That(shadowed, Is.LessThan(unshadowed * .5f), "Visible blocker must cast a depth-marched shadow");
                lightMaterial.DisableKeyword("_SCREEN_SHADOWS");
                lightMaterial.SetFloat("_Intensity",0); lightMaterial.SetFloat("_HaloIntensity",1);
                lightMaterial.SetFloat("_HaloSize",.2f); lightMaterial.SetFloat("_HaloSteps",0);
                blocker.SetActive(false);
                Assert.That(At(Capture(camera),0,0).r, Is.GreaterThan(.5f), "Halo must be visible in front of opaque geometry");
                blocker.SetActive(true); blocker.transform.position = new Vector3(0,0,-2); blocker.transform.localScale = new Vector3(4,4,.2f);
                Assert.That(At(Capture(camera),0,0).r, Is.LessThan(.01f), "Opaque foreground must occlude the halo");
                blocker.SetActive(false);
                volume.SetActive(false);
                // Simulate particles in the Test Runner's normal scene, isolated
                // by the camera's layer mask, and leave user scene objects untouched.
                particleObject = new GameObject("Light particles");
                SceneManager.MoveGameObjectToScene(particleObject, previousScene);
                camera.scene = previousScene;
                particleObject.layer = 31;
                var particles = particleObject.AddComponent<ParticleSystem>();
                yield return null;
                particles.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = particles.main; main.simulationSpace = ParticleSystemSimulationSpace.World; main.startSpeed = 0;
                main.startLifetime = 100; main.startSize = 2; main.maxParticles = 2;
                var emission = particles.emission; emission.rateOverTime = 100;
                var particleRenderer = particleObject.GetComponent<ParticleSystemRenderer>();
                particleRenderer.renderMode = ParticleSystemRenderMode.Mesh;
                particleRenderer.mesh = volume.GetComponent<MeshFilter>().sharedMesh;
                particleRenderer.sharedMaterial = lightMaterial;
                PixelWorld.Editor.PixelLightTools.ConfigureStreams(particleRenderer);
                lightMaterial.EnableKeyword("_PARTICLE_STREAMS");
                Compile(lightMaterial);
                lightMaterial.SetFloat("_HaloSize",.2f);
                particleObject.transform.position = new Vector3(15,3,0);
                // Emit() alone does not populate particles in Edit Mode. Simulate emission,
                // then place the live particles deterministically for the render assertions.
                particles.Simulate(.1f, false, true, false); particles.Pause();
                var states = new ParticleSystem.Particle[2]; particles.GetParticles(states);
                states[0].position = new Vector3(-1,0,0); states[1].position = new Vector3(1,0,0);
                states[0].startColor = states[1].startColor = Color.white;
                particles.SetParticles(states,2);
                Assert.That(particles.particleCount, Is.EqualTo(2), "The particle fixture must contain two live particles");
                var particlePixels = Capture(camera);
                Assert.That(At(particlePixels,-1,0).r, Is.GreaterThan(.4f), "First particle uses its own world center");
                Assert.That(At(particlePixels,1,0).r, Is.GreaterThan(.4f), "Second particle uses its own world center");
                Assert.That(At(particlePixels,0,0).r, Is.LessThan(.01f), "Particles must not collapse to emitter center");
                states[0].position = new Vector3(1,0,0); states[0].startColor = new Color(1,1,1,0);
                particles.SetParticles(states,1);
                Assert.That(At(Capture(camera),1,0).r, Is.LessThan(.01f), "Particle alpha fades halos");
                particleObject.SetActive(false); volume.SetActive(true);
                camera.scene = scene;
                lightMaterial.DisableKeyword("_PARTICLE_STREAMS"); lightMaterial.SetFloat("_Intensity",1); lightMaterial.SetFloat("_HaloIntensity",0);
                camera.orthographic = false; camera.transform.position = new Vector3(0,0,-.5f);
                Assert.That(At(Capture(camera),0,0).r, Is.GreaterThan(.1f), "Camera inside a volume must still render its light");
                Assert.That(ShaderUtil.GetShaderMessages(lightMaterial.shader), Is.Empty);
            }
            finally
            {
                GraphicsSettings.defaultRenderPipeline = oldDefault; QualitySettings.renderPipeline = oldQuality;
                ShaderUtil.allowAsyncCompilation = oldAsyncCompilation;
                if (particleObject) Object.DestroyImmediate(particleObject);
                EditorSceneManager.ClosePreviewScene(scene);
                Object.DestroyImmediate(pipeline); Object.DestroyImmediate(renderer); Object.DestroyImmediate(feature);
                Object.DestroyImmediate(lightMaterial); Object.DestroyImmediate(wallMaterial);
            }
            yield return null;
        }
        static void Compile(Material material)
        {
            for (int pass = 0; pass < material.passCount; pass++) ShaderUtil.CompilePass(material, pass, true);
        }
        static Color At(Color[] pixels, float x, float y) => pixels[Mathf.Clamp((int)((y/8+.5f)*128),0,127)*128 + Mathf.Clamp((int)((x/8+.5f)*128),0,127)];
        static Color[] Capture(Camera camera)
        {
            var target = RenderTexture.GetTemporary(128,128,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            var image = new Texture2D(128,128,TextureFormat.RGBA32,false,true);
            var previous = RenderTexture.active;
            try
            {
                RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest { destination=target });
                RenderTexture.active=target; image.ReadPixels(new Rect(0,0,128,128),0,0); image.Apply(); return image.GetPixels();
            }
            finally { RenderTexture.active=previous; RenderTexture.ReleaseTemporary(target); Object.DestroyImmediate(image); }
        }
    }
}
