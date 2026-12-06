using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;

namespace PixelDemo.Atmosphere
{
    // One provider per scene. Render passes capture values, never retain this mutable component.
    [ExecuteAlways, DisallowMultipleComponent, AddComponentMenu("Pixel Art/Pixel Atmosphere")]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
    public sealed class PixelAtmosphere : MonoBehaviour
    {
        public enum RayPreview { Scene, Mask }
        static readonly List<PixelAtmosphere> Providers = new();
        [HideInInspector, Tooltip("Show rain streaks, splashes, spatter and water ripples in the Scene view. Game view and builds are unaffected.")]
        public bool showRainInSceneView = true;
        [Header("Settings assets")]
        public AtmosphereRainSettings atmosphereRainSettings;
        public AtmosphereNightSettings atmosphereNightSettings;
        [Tooltip("One asset for all projected light-ray controls.")]
        public AtmosphereRaySettings atmosphereRaySettings;
        [Header("Scene references")]
        public DayNightCycleManager cycle;
        public CloudShadowManager clouds;
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("rainStreakTexture")]
        Texture2D legacy_rainStreakTexture;
        public Texture2D rainStreakTexture { get => atmosphereRainSettings != null ? atmosphereRainSettings.rainStreakTexture : legacy_rainStreakTexture; set { if (atmosphereRainSettings != null) atmosphereRainSettings.rainStreakTexture = value; else legacy_rainStreakTexture = value; } }
        [HideInInspector] public Volume postVolume; // Retained for older scenes; night finish no longer edits a Volume.
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("nightFinish")]
        bool legacy_nightFinish = true;
        public bool nightFinish { get => atmosphereNightSettings != null ? atmosphereNightSettings.nightFinish : legacy_nightFinish; set { if (atmosphereNightSettings != null) atmosphereNightSettings.nightFinish = value; else legacy_nightFinish = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("nightVignette")]
        float legacy_nightVignette = .12f;
        public float nightVignette { get => atmosphereNightSettings != null ? atmosphereNightSettings.nightVignette : legacy_nightVignette; set { if (atmosphereNightSettings != null) atmosphereNightSettings.nightVignette = value; else legacy_nightVignette = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("lightRays")]
        bool legacy_lightRays = true;
        public bool lightRays { get => atmosphereRaySettings != null ? atmosphereRaySettings.lightRays : legacy_lightRays; set { if (atmosphereRaySettings != null) atmosphereRaySettings.lightRays = value; else legacy_lightRays = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("rain")]
        bool legacy_rain;
        public bool rain { get => atmosphereRainSettings != null ? atmosphereRainSettings.rain : legacy_rain; set { if (atmosphereRainSettings != null) atmosphereRainSettings.rain = value; else legacy_rain = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("rainIntensity")]
        float legacy_rainIntensity = .65f;
        public float rainIntensity { get => atmosphereRainSettings != null ? atmosphereRainSettings.rainIntensity : legacy_rainIntensity; set { if (atmosphereRainSettings != null) atmosphereRainSettings.rainIntensity = value; else legacy_rainIntensity = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("projectedSliceCount")]
        int legacy_projectedSliceCount = 6;
        public int projectedSliceCount { get => atmosphereRaySettings != null ? atmosphereRaySettings.projectedSliceCount : legacy_projectedSliceCount; set { if (atmosphereRaySettings != null) atmosphereRaySettings.projectedSliceCount = value; else legacy_projectedSliceCount = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("projectedSliceSpacing")]
        float legacy_projectedSliceSpacing = 1.5f;
        public float projectedSliceSpacing { get => atmosphereRaySettings != null ? atmosphereRaySettings.projectedSliceSpacing : legacy_projectedSliceSpacing; set { if (atmosphereRaySettings != null) atmosphereRaySettings.projectedSliceSpacing = value; else legacy_projectedSliceSpacing = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("projectedSliceOpacity")]
        float legacy_projectedSliceOpacity = .2f;
        public float projectedSliceOpacity { get => atmosphereRaySettings != null ? atmosphereRaySettings.projectedSliceOpacity : legacy_projectedSliceOpacity; set { if (atmosphereRaySettings != null) atmosphereRaySettings.projectedSliceOpacity = value; else legacy_projectedSliceOpacity = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("projectedMaxOpacity")]
        float legacy_projectedMaxOpacity = .6f;
        public float projectedMaxOpacity { get => atmosphereRaySettings != null ? atmosphereRaySettings.projectedMaxOpacity : legacy_projectedMaxOpacity; set { if (atmosphereRaySettings != null) atmosphereRaySettings.projectedMaxOpacity = value; else legacy_projectedMaxOpacity = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("projectedDayColor")]
        Color legacy_projectedDayColor = new(1, .99f, .82f);
        public Color projectedDayColor { get => atmosphereRaySettings != null ? atmosphereRaySettings.projectedDayColor : legacy_projectedDayColor; set { if (atmosphereRaySettings != null) atmosphereRaySettings.projectedDayColor = value; else legacy_projectedDayColor = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("projectedNightColor")]
        Color legacy_projectedNightColor = new(.48f, .68f, 1);
        public Color projectedNightColor { get => atmosphereRaySettings != null ? atmosphereRaySettings.projectedNightColor : legacy_projectedNightColor; set { if (atmosphereRaySettings != null) atmosphereRaySettings.projectedNightColor = value; else legacy_projectedNightColor = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("projectedNightMultiplier")]
        float legacy_projectedNightMultiplier = .25f;
        public float projectedNightMultiplier { get => atmosphereRaySettings != null ? atmosphereRaySettings.projectedNightMultiplier : legacy_projectedNightMultiplier; set { if (atmosphereRaySettings != null) atmosphereRaySettings.projectedNightMultiplier = value; else legacy_projectedNightMultiplier = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("projectedRainMultiplier")]
        float legacy_projectedRainMultiplier = .65f;
        public float projectedRainMultiplier { get => atmosphereRaySettings != null ? atmosphereRaySettings.projectedRainMultiplier : legacy_projectedRainMultiplier; set { if (atmosphereRaySettings != null) atmosphereRaySettings.projectedRainMultiplier = value; else legacy_projectedRainMultiplier = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("projectedAngleResponse")]
        float legacy_projectedAngleResponse = .15f;
        public float projectedAngleResponse { get => atmosphereRaySettings != null ? atmosphereRaySettings.projectedAngleResponse : legacy_projectedAngleResponse; set { if (atmosphereRaySettings != null) atmosphereRaySettings.projectedAngleResponse = value; else legacy_projectedAngleResponse = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("projectedContactFade")]
        float legacy_projectedContactFade = 2;
        public float projectedContactFade { get => atmosphereRaySettings != null ? atmosphereRaySettings.projectedContactFade : legacy_projectedContactFade; set { if (atmosphereRaySettings != null) atmosphereRaySettings.projectedContactFade = value; else legacy_projectedContactFade = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("projectedObjectShadows")]
        bool legacy_projectedObjectShadows = true;
        public bool projectedObjectShadows { get => atmosphereRaySettings != null ? atmosphereRaySettings.projectedObjectShadows : legacy_projectedObjectShadows; set { if (atmosphereRaySettings != null) atmosphereRaySettings.projectedObjectShadows = value; else legacy_projectedObjectShadows = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("projectedHeightRange")]
        Vector2 legacy_projectedHeightRange = new(-2, 80);
        public Vector2 projectedHeightRange { get => atmosphereRaySettings != null ? atmosphereRaySettings.projectedHeightRange : legacy_projectedHeightRange; set { if (atmosphereRaySettings != null) atmosphereRaySettings.projectedHeightRange = value; else legacy_projectedHeightRange = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("projectedPatternEnabled")]
        bool legacy_projectedPatternEnabled = true;
        public bool projectedPatternEnabled { get => atmosphereRaySettings != null ? atmosphereRaySettings.projectedPatternEnabled : legacy_projectedPatternEnabled; set { if (atmosphereRaySettings != null) atmosphereRaySettings.projectedPatternEnabled = value; else legacy_projectedPatternEnabled = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("projectedPattern")]
        Texture2D legacy_projectedPattern;
        public Texture2D projectedPattern { get => atmosphereRaySettings != null ? atmosphereRaySettings.projectedPattern : legacy_projectedPattern; set { if (atmosphereRaySettings != null) atmosphereRaySettings.projectedPattern = value; else legacy_projectedPattern = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("projectedPatternScale")]
        float legacy_projectedPatternScale = .04f;
        public float projectedPatternScale { get => atmosphereRaySettings != null ? atmosphereRaySettings.projectedPatternScale : legacy_projectedPatternScale; set { if (atmosphereRaySettings != null) atmosphereRaySettings.projectedPatternScale = value; else legacy_projectedPatternScale = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("projectedPatternCutoff")]
        float legacy_projectedPatternCutoff = .25f;
        public float projectedPatternCutoff { get => atmosphereRaySettings != null ? atmosphereRaySettings.projectedPatternCutoff : legacy_projectedPatternCutoff; set { if (atmosphereRaySettings != null) atmosphereRaySettings.projectedPatternCutoff = value; else legacy_projectedPatternCutoff = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("projectedEdgeWidth")]
        float legacy_projectedEdgeWidth;
        public float projectedEdgeWidth { get => atmosphereRaySettings != null ? atmosphereRaySettings.projectedEdgeWidth : legacy_projectedEdgeWidth; set { if (atmosphereRaySettings != null) atmosphereRaySettings.projectedEdgeWidth = value; else legacy_projectedEdgeWidth = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("projectedPatternVelocity")]
        Vector2 legacy_projectedPatternVelocity = new(.005f, 0);
        public Vector2 projectedPatternVelocity { get => atmosphereRaySettings != null ? atmosphereRaySettings.projectedPatternVelocity : legacy_projectedPatternVelocity; set { if (atmosphereRaySettings != null) atmosphereRaySettings.projectedPatternVelocity = value; else legacy_projectedPatternVelocity = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("rayPreview")]
        RayPreview legacy_rayPreview;
        public RayPreview rayPreview { get => atmosphereRaySettings != null ? atmosphereRaySettings.rayPreview : legacy_rayPreview; set { if (atmosphereRaySettings != null) atmosphereRaySettings.rayPreview = value; else legacy_rayPreview = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("rayFollowCamera")]
        bool legacy_rayFollowCamera = true;
        public bool rayFollowCamera { get => atmosphereRaySettings != null ? atmosphereRaySettings.rayFollowCamera : legacy_rayFollowCamera; set { if (atmosphereRaySettings != null) atmosphereRaySettings.rayFollowCamera = value; else legacy_rayFollowCamera = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("rayFitCameraView")]
        bool legacy_rayFitCameraView = true;
        public bool rayFitCameraView { get => atmosphereRaySettings != null ? atmosphereRaySettings.rayFitCameraView : legacy_rayFitCameraView; set { if (atmosphereRaySettings != null) atmosphereRaySettings.rayFitCameraView = value; else legacy_rayFitCameraView = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("rayVolume")]
        Bounds legacy_rayVolume = new(Vector3.up * 3, new Vector3(24, 10, 24));
        public Bounds rayVolume { get => atmosphereRaySettings != null ? atmosphereRaySettings.rayVolume : legacy_rayVolume; set { if (atmosphereRaySettings != null) atmosphereRaySettings.rayVolume = value; else legacy_rayVolume = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("rayGroundHeight")]
        float legacy_rayGroundHeight;
        public float rayGroundHeight { get => atmosphereRaySettings != null ? atmosphereRaySettings.rayGroundHeight : legacy_rayGroundHeight; set { if (atmosphereRaySettings != null) atmosphereRaySettings.rayGroundHeight = value; else legacy_rayGroundHeight = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("rayFollowLookAhead")]
        float legacy_rayFollowLookAhead = 100;
        public float rayFollowLookAhead { get => atmosphereRaySettings != null ? atmosphereRaySettings.rayFollowLookAhead : legacy_rayFollowLookAhead; set { if (atmosphereRaySettings != null) atmosphereRaySettings.rayFollowLookAhead = value; else legacy_rayFollowLookAhead = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("rayHorizontalFeather")]
        float legacy_rayHorizontalFeather = 6;
        public float rayHorizontalFeather { get => atmosphereRaySettings != null ? atmosphereRaySettings.rayHorizontalFeather : legacy_rayHorizontalFeather; set { if (atmosphereRaySettings != null) atmosphereRaySettings.rayHorizontalFeather = value; else legacy_rayHorizontalFeather = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("rayVerticalFeather")]
        float legacy_rayVerticalFeather = 1;
        public float rayVerticalFeather { get => atmosphereRaySettings != null ? atmosphereRaySettings.rayVerticalFeather : legacy_rayVerticalFeather; set { if (atmosphereRaySettings != null) atmosphereRaySettings.rayVerticalFeather = value; else legacy_rayVerticalFeather = value; } }
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("nightGrain")]
        float legacy_nightGrain = .08f;
        public float nightGrain { get => atmosphereNightSettings != null ? atmosphereNightSettings.nightGrain : legacy_nightGrain; set { if (atmosphereNightSettings != null) atmosphereNightSettings.nightGrain = value; else legacy_nightGrain = value; } }
        public bool IsNight => cycle != null && (cycle.timeOfDay < .25f || cycle.timeOfDay > .75f);
        public float NightBlend => cycle != null && cycle.sunLight != null
            ? 1 - Mathf.SmoothStep(0, 1, Mathf.Clamp01(cycle.sunLight.intensity / .4f)) : 0;
        public float AnimationTime => Application.IsPlaying(gameObject) ? Time.time : 0;
        PixelLightning lightning;
        internal PixelLightning Lightning => lightning;
        public float LightningStrength => lightning != null ? lightning.Strength : 0;
        public bool CanPreviewLightning => isActiveAndEnabled && rain && rainIntensity > 0
            && atmosphereRainSettings != null && atmosphereRainSettings.lightning && atmosphereRainSettings.lightningIntensity > 0;
        public bool PreviewLightning()
        {
            if (!CanPreviewLightning) return false;
            lightning ??= new PixelLightning(this);
            return lightning.Trigger();
        }
        public void StopLightning() => lightning?.Cancel();

        public void ResetProjectedLook()
        {
            projectedSliceCount=6; projectedSliceSpacing=1.5f; projectedSliceOpacity=.2f; projectedMaxOpacity=.6f;
            projectedDayColor=new Color(1,.99f,.82f); projectedNightColor=new Color(.48f,.68f,1);
            projectedNightMultiplier=.25f; projectedRainMultiplier=.65f; projectedAngleResponse=.15f; projectedContactFade=2;
            projectedObjectShadows=true; projectedPatternEnabled=true; projectedPattern=null;
            projectedPatternScale=.04f; projectedPatternCutoff=.25f; projectedEdgeWidth=0; projectedPatternVelocity=new Vector2(.005f,0);
        }

        public Bounds RayBoundsForCamera(Camera camera)
        {
            var bounds = rayVolume;
            bounds.size = Vector3.Max(bounds.size, Vector3.one * .01f);
            float bottom = Mathf.Min(projectedHeightRange.x, projectedHeightRange.y);
            float top = Mathf.Max(bottom + .01f, Mathf.Max(projectedHeightRange.x, projectedHeightRange.y));
            bounds.SetMinMax(new Vector3(bounds.min.x, bottom, bounds.min.z), new Vector3(bounds.max.x, top, bounds.max.z));
            if (!rayFollowCamera || camera == null) return bounds;
            var ray = camera.ViewportPointToRay(new Vector3(.5f, .5f, 0));
            // Preserve horizontal following even near/above the horizon; no infinite
            // ray/ground intersection or hard switch at a particular camera pitch.
            float travel = Mathf.Clamp((ray.origin.y - rayGroundHeight) / Mathf.Max(.01f, -ray.direction.y),
                0, Mathf.Max(1, rayFollowLookAhead));
            var focus = ray.GetPoint(travel);
            bounds.center += new Vector3(focus.x, 0, focus.z);
            if (!rayFitCameraView) return bounds;
            var extents = bounds.extents;
            for (int corner = 0; corner < 4; corner++)
            {
                var edgeRay = camera.ViewportPointToRay(new Vector3(corner & 1, corner >> 1, 0));
                for (int side = 0; side < 2; side++)
                {
                    float y = side == 0 ? bounds.min.y : bounds.max.y;
                    float t = Mathf.Clamp((edgeRay.origin.y - y) / Mathf.Max(.01f, -edgeRay.direction.y),
                        0, Mathf.Max(1, rayFollowLookAhead));
                    var point = edgeRay.GetPoint(t) - bounds.center;
                    extents.x = Mathf.Max(extents.x, Mathf.Abs(point.x) + Mathf.Max(0, rayHorizontalFeather));
                    extents.z = Mathf.Max(extents.z, Mathf.Abs(point.z) + Mathf.Max(0, rayHorizontalFeather));
                }
            }
            bounds.extents = extents;
            return bounds;
        }

        void OnEnable()
        {
            if (Providers.Count == 0) { PixelFoliageRain.Initialize(); PixelLightningRendering.Initialize(); }
            if (!Providers.Contains(this)) Providers.Add(this);
        }
        void OnDisable()
        {
            Providers.Remove(this);
            if (Providers.Count == 0) { PixelFoliageRain.Shutdown(); PixelLightningRendering.Shutdown(); }
            lightning?.Dispose(); lightning = null;
        }
        public static PixelAtmosphere ForCamera(Camera camera)
        {
            if (camera == null || (camera.cameraType != CameraType.Game && camera.cameraType != CameraType.SceneView)) return null;
            var scene = camera.cameraType == CameraType.SceneView ? SceneManager.GetActiveScene() : camera.gameObject.scene;
            return ForScene(scene);
        }
        internal static PixelAtmosphere ForScene(Scene scene)
        {
            foreach (var provider in Providers)
                if (provider != null && provider.isActiveAndEnabled && provider.gameObject.scene == scene) return provider;
            return null;
        }
        public void SelectNight(bool night)
        {
            if (cycle == null) return;
            cycle.isTimePassing = false;
            cycle.timeOfDay = night ? 0 : .4f;
        }
        void LateUpdate()
        {
            if (lightning == null && CanPreviewLightning) lightning = new PixelLightning(this);
            lightning?.Tick();
        }
    }
}
