using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace PixelDemo.Atmosphere
{
    /// <summary>Owns a temporary light; never edits the scene's sun, moon or settings assets.</summary>
    public sealed class PixelLightning : System.IDisposable
    {
        readonly PixelAtmosphere owner;
        PixelLightningSequence sequence;
        int seed;
        Light light;
        public float Strength { get; private set; }
        public Vector3 Direction => sequence != null ? sequence.Direction : Vector3.up;
        internal Light Light => light;
        public bool Enabled => owner != null && owner.isActiveAndEnabled && owner.rain && owner.rainIntensity > 0
            && owner.atmosphereRainSettings != null && owner.atmosphereRainSettings.lightning
            && owner.atmosphereRainSettings.lightningIntensity > 0;

        public PixelLightning(PixelAtmosphere owner) { this.owner = owner; }
        double Clock
        {
            get
            {
#if UNITY_EDITOR
                if (!Application.IsPlaying(owner.gameObject)) return UnityEditor.EditorApplication.timeSinceStartup;
#endif
                return Time.timeAsDouble;
            }
        }

        public void Tick()
        {
            var settings = owner.atmosphereRainSettings;
            if (settings == null || !Enabled) { sequence?.Reset(); Strength = 0; StopEditorPreview(); return; }
            if (sequence == null || seed != settings.lightningSeed)
            { seed = settings.lightningSeed; sequence = new PixelLightningSequence(seed); }
            double now = Clock;
            sequence.Advance(now, settings, true, Application.IsPlaying(owner.gameObject));
            Strength = sequence.StrengthAt(now);
            if (Strength <= 0) return;
            if (light == null)
            {
                var go = new GameObject("Pixel lightning (temporary)") { hideFlags = HideFlags.HideAndDontSave };
                SceneManager.MoveGameObjectToScene(go, owner.gameObject.scene);
                light = go.AddComponent<Light>(); light.hideFlags = HideFlags.HideAndDontSave;
                light.type = LightType.Directional; light.enabled = false;
                light.shadows = LightShadows.Hard; light.shadowStrength = 1;
                light.shadowBias = .025f; light.shadowNormalBias = .1f;
                light.shadowResolution = UnityEngine.Rendering.LightShadowResolution.High;
            }
            light.transform.rotation = sequence.Rotation;
            light.color = settings.lightningColor;
            light.intensity = Mathf.Clamp(settings.lightningIntensity, 0, 20) * Strength;
        }

        public bool Trigger()
        {
            if (!Enabled) return false;
            Tick(); sequence.Trigger(Clock, owner.atmosphereRainSettings); Tick();
#if UNITY_EDITOR
            if (!Application.IsPlaying(owner.gameObject))
            {
                UnityEditor.EditorApplication.update -= EditorPreview;
                UnityEditor.EditorApplication.update += EditorPreview;
            }
#endif
            return true;
        }

        public void Cancel()
        {
            sequence?.Reset(); Strength = 0; StopEditorPreview();
        }

#if UNITY_EDITOR
        void EditorPreview()
        {
            if (owner == null || Application.IsPlaying(owner.gameObject)) { StopEditorPreview(); return; }
            Tick();
            UnityEditor.SceneView.RepaintAll(); UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
            if (sequence == null || !sequence.IsPending(Clock)) StopEditorPreview();
        }
#endif
        void StopEditorPreview()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.update -= EditorPreview;
#endif
        }

        public void Dispose()
        {
            Cancel();
            if (light != null) CoreUtils.Destroy(light.gameObject);
            light = null;
        }
    }
}
