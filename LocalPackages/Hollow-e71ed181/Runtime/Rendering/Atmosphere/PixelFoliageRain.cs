using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace PixelDemo.Atmosphere
{
    /// <summary>Camera-local leaf rain uniforms, also used by nested water reflections.</summary>
    public static class PixelFoliageRain
    {
        static readonly int Rain = Shader.PropertyToID("_PixelLeafRain");
        static readonly Stack<Vector4> States = new();
        static bool initialized;

        internal static void Initialize()
        {
            if (initialized) return;
            RenderPipelineManager.beginCameraRendering += Begin;
            RenderPipelineManager.endCameraRendering += End;
            initialized = true;
        }

        internal static void Shutdown()
        {
            if (!initialized) return;
            RenderPipelineManager.beginCameraRendering -= Begin;
            RenderPipelineManager.endCameraRendering -= End;
            while (States.Count > 0) Shader.SetGlobalVector(Rain, States.Pop());
            initialized = false;
        }

        static void Begin(ScriptableRenderContext context, Camera camera) => BeginCamera(camera);
        static void End(ScriptableRenderContext context, Camera camera) => EndCamera();

        public static Vector4 SettingsForCamera(Camera camera)
        {
            if (camera == null || camera.cameraType == CameraType.Preview) return Vector4.zero;
            var scene = camera.cameraType == CameraType.SceneView ? SceneManager.GetActiveScene() : camera.gameObject.scene;
            // Reflection cameras live in the source camera's scene. They need
            // matching leaf positions even though atmosphere overlays skip them.
            var provider = PixelAtmosphere.ForScene(scene);
            if (provider == null || !provider.rain || provider.rainIntensity <= 0) return Vector4.zero;
            var settings = provider.atmosphereRainSettings;
            return new Vector4(provider.AnimationTime,
                Mathf.Clamp01(provider.rainIntensity) * (settings != null ? Mathf.Clamp(settings.leafResponseStrength, 0, AtmosphereRainSettings.MaximumLeafResponseStrength) : .75f),
                settings != null ? Mathf.Clamp(settings.leafImpactRate, .1f, 4) : 1.2f,
                settings != null ? Mathf.Clamp(settings.leafRecoveryTime, .15f, 1) : .42f);
        }

        public static void BeginCamera(Camera camera)
        {
            States.Push(Shader.GetGlobalVector(Rain));
            Shader.SetGlobalVector(Rain, SettingsForCamera(camera));
        }

        public static void EndCamera()
        {
            if (States.Count > 0) Shader.SetGlobalVector(Rain, States.Pop());
        }
    }
}
