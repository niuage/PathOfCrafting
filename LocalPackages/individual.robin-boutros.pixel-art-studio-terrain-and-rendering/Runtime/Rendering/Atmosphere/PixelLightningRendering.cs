using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace PixelDemo.Atmosphere
{
    /// <summary>Scopes main-light selection and leaf flash uniforms to each camera, including nested reflections.</summary>
    public static class PixelLightningRendering
    {
        static readonly int Flash = Shader.PropertyToID("_PixelLightning");
        static readonly int Highlight = Shader.PropertyToID("_PixelLightningLeafColor");
        static readonly int Shade = Shader.PropertyToID("_PixelLightningLeafShade");
        static readonly int Mid = Shader.PropertyToID("_PixelLightningLeafMid");
        static readonly int Wrap = Shader.PropertyToID("_PixelLightningLeafWrap");
        static readonly int BaseColor = Shader.PropertyToID("_PixelLightningBaseColor");
        static readonly int BaseDirection = Shader.PropertyToID("_PixelLightningBaseDirection");
        static readonly Stack<State> States = new();
        static Light active;
        static Light ordinarySun;
        static bool initialized;
        struct State
        {
            public Light sun, active, ordinarySun;
            public int mask;
            public float wrap;
            public Vector4 flash, highlight, shade, mid, color, direction;
        }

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
            while (States.Count > 0) EndCamera();
            if (active != null) active.enabled = false;
            active = null; ordinarySun = null; initialized = false;
        }
        static void Begin(ScriptableRenderContext context, Camera camera) => BeginCamera(camera);
        static void End(ScriptableRenderContext context, Camera camera) => EndCamera();
        static Color Linear(Color color) => QualitySettings.activeColorSpace == ColorSpace.Linear ? color.linear : color;

        public static void BeginCamera(Camera camera)
        {
            var state = new State { sun = RenderSettings.sun, active = active, ordinarySun = ordinarySun, mask = active != null ? active.cullingMask : 0,
                flash = Shader.GetGlobalVector(Flash), highlight = Shader.GetGlobalVector(Highlight), wrap = Shader.GetGlobalFloat(Wrap),
                shade = Shader.GetGlobalVector(Shade), mid = Shader.GetGlobalVector(Mid),
                color = Shader.GetGlobalVector(BaseColor), direction = Shader.GetGlobalVector(BaseDirection) };
            States.Push(state);
            ordinarySun = state.active != null && state.sun == state.active ? ordinarySun : state.sun;
            if (active != null) active.enabled = false;
            active = null;
            RenderSettings.sun = ordinarySun;
            Shader.SetGlobalVector(Flash, Vector4.zero);
            Shader.SetGlobalFloat(Wrap, 0);
            if (camera == null || camera.cameraType == CameraType.Preview) return;
            var scene = camera.cameraType == CameraType.SceneView ? SceneManager.GetActiveScene() : camera.gameObject.scene;
            var provider = PixelAtmosphere.ForScene(scene);
            var lightning = provider != null ? provider.Lightning : null;
            if (lightning == null || !lightning.Enabled || lightning.Strength <= 0 || lightning.Light == null) return;
            var settings = provider.atmosphereRainSettings;
            // A nested reflection inherits the parent's ordinary light snapshot,
            // rather than treating the temporary flash light as the base canopy light.
            if (state.sun == state.active && state.active != null)
            {
                Shader.SetGlobalVector(BaseColor, state.color);
                Shader.SetGlobalVector(BaseDirection, state.direction);
            }
            else
            {
                Shader.SetGlobalColor(BaseColor, state.sun != null ? Linear(state.sun.color) * state.sun.intensity : Color.black);
                Shader.SetGlobalVector(BaseDirection, state.sun != null ? -state.sun.transform.forward : Vector3.up);
            }
            active = lightning.Light; active.cullingMask = camera.cullingMask; active.enabled = true;
            RenderSettings.sun = active;
            Shader.SetGlobalVector(Flash, new Vector4(lightning.Strength, Mathf.Clamp01(settings.lightningLeafStrength),
                Mathf.Clamp(settings.lightningLeafThreshold, 0, .95f), Mathf.Clamp(settings.lightningLeafVariation, 0, .45f)));
            var highlight = Linear(settings.lightningLeafColor);
            highlight.a = Mathf.Clamp01(settings.lightningLeafCoverage);
            Shader.SetGlobalColor(Highlight, highlight);
            var shade = Linear(settings.lightningLeafShadeColor);
            shade.a = Mathf.Clamp01(settings.lightningLeafToneVariation);
            Shader.SetGlobalColor(Shade, shade);
            Shader.SetGlobalColor(Mid, Linear(settings.lightningLeafMidColor));
            Shader.SetGlobalFloat(Wrap, Mathf.Clamp01(settings.lightningLeafWrap));
        }

        public static void EndCamera()
        {
            if (States.Count == 0) return;
            if (active != null) active.enabled = false;
            var state = States.Pop(); active = state.active; ordinarySun = state.ordinarySun;
            if (active != null) { active.cullingMask = state.mask; active.enabled = true; }
            RenderSettings.sun = state.sun;
            Shader.SetGlobalVector(Flash, state.flash); Shader.SetGlobalVector(Highlight, state.highlight);
            Shader.SetGlobalVector(Shade, state.shade); Shader.SetGlobalVector(Mid, state.mid);
            Shader.SetGlobalFloat(Wrap, state.wrap);
            Shader.SetGlobalVector(BaseColor, state.color); Shader.SetGlobalVector(BaseDirection, state.direction);
        }
    }
}
