using UnityEngine;

namespace PixelDemo.Atmosphere
{
    /// <summary>All light-ray controls shared by scene atmosphere providers.</summary>
    [CreateAssetMenu(menuName = "Pixel Art/Settings/Ray Settings", fileName = "Ray Settings")]
    public sealed class AtmosphereRaySettings : ScriptableObject
    {
        [Tooltip("Enable light rays in every scene using this asset.")]
        public bool lightRays = true;

        public PixelAtmosphere.RayPreview rayPreview;

        [Range(1, 16)]
        public int projectedSliceCount = 6;
        [Min(.1f), Tooltip("World-space distance between light-aligned sheets.")]
        public float projectedSliceSpacing = 1.5f;
        [Range(0, 1)]
        public float projectedSliceOpacity = .2f;
        [Range(0, 1)]
        public float projectedMaxOpacity = .6f;
        public Color projectedDayColor = new(1, .99f, .82f);
        public Color projectedNightColor = new(.48f, .68f, 1);
        [Range(0, 2)]
        public float projectedNightMultiplier = .25f;
        [Range(0, 2)]
        public float projectedRainMultiplier = .65f;
        [Range(0, 1), Tooltip("Optional view-angle modulation. It never switches the effect off at an orbit angle.")]
        public float projectedAngleResponse = .15f;
        [Min(0), Tooltip("Fade the sheet intersection into geometry while keeping beam sides hard.")]
        public float projectedContactFade = 2;
        public bool projectedObjectShadows = true;
        [Tooltip("World-space lower/upper coverage. Keep the ceiling above the camera so sheet ends stay outside the view.")]
        public Vector2 projectedHeightRange = new(-2, 80);

        public bool projectedPatternEnabled = true;
        [Tooltip("Light-space opening mask. If empty, uses the existing cloud-noise texture. This is separate from ground cloud shading.")]
        public Texture2D projectedPattern;
        [Min(.001f)]
        public float projectedPatternScale = .04f;
        [Range(0, 1)]
        public float projectedPatternCutoff = .25f;
        [Range(0, .2f), Tooltip("0 keeps the beam sides hard. Positive values soften only pattern boundaries.")]
        public float projectedEdgeWidth;
        [Tooltip("Pattern movement in light-space UV/second. Independent of the day/night clock; zero freezes it.")]
        public Vector2 projectedPatternVelocity = new(.005f, 0);

        [Tooltip("Follow each camera's ground focus in X/Z. Clouds and shadows stay anchored in world space.")]
        public bool rayFollowCamera = true;
        [Tooltip("Expand horizontal coverage to contain the visible height band at any zoom or aspect ratio.")]
        public bool rayFitCameraView = true;
        [Tooltip("Horizontal coverage bounds, or minimum size and center offset when following. Center Y anchors the sheets; Height Range sets vertical coverage.")]
        public Bounds rayVolume = new(Vector3.up * 3, new Vector3(24, 10, 24));
        public float rayGroundHeight;
        [Min(1), Tooltip("Limits ground-focus look-ahead for cameras looking near the horizon.")]
        public float rayFollowLookAhead = 100;
        [Min(0), Tooltip("World units over which the horizontal coverage boundary fades away.")]
        public float rayHorizontalFeather = 6;
        [Min(0), Tooltip("World units over which the top and bottom of the coverage fade away.")]
        public float rayVerticalFeather = 1;
    }
}
