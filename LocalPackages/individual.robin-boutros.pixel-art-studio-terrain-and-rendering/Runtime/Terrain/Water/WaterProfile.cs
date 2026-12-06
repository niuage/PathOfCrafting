using UnityEngine;

namespace TerrainAuthoring
{
    public enum WaterReflectionQuality { Disabled, Low, High }

    /// <summary>Shared, scene-independent appearance. Materials and captures are derived, private resources.</summary>
    [CreateAssetMenu(menuName = "Terrain Authoring/Water Profile", fileName = "Water Profile")]
    public sealed class WaterProfile : ScriptableObject
    {
        [Header("Palette")]
        public Color shallowColor = new Color(.22f, .64f, .67f, 1);
        public Color deepColor = new Color(.06f, .26f, .38f, 1);
        public Color shadowColor = new Color(.32f, .44f, .57f, 1);
        public Color foamColor = new Color(.83f, .94f, .88f, 1);
        [Min(.01f)] public float depthDistance = 3;
        [Range(2, 8)] public int depthBands = 4;
        [Range(0, 1)] public float opacity = .76f;
        [Header("Crisp shore and contact foam")]
        [Tooltip("Horizontal shoreline foam width in world units. Searches scene depth for visible land within this width, on authoring polygons and prefab exports alike. Zero disables shoreline foam.")]
        [Range(0, 8)] public float foamWidth = .16f;
        [Tooltip("Scene-depth contact thickness in world units for intersecting terrain and objects. Zero disables contact foam; Foam Width independently controls the shoreline band.")]
        [Min(0)] public float intersectionWidth = .10f;
        [Tooltip("Maximum horizontal spread of scene-depth contact foam from the visible shoreline/intersection, in world units. Requires visible land above the water level, preventing foam on submerged steps. Zero disables contact foam; Foam Width controls the independent shoreline band.")]
        [InspectorName("Maximum Contact Distance"), Min(0)] public float contactMaxDistance = .5f;
        [Tooltip("How much the foam edge gently recedes and returns within its configured width. Zero keeps foam static. Applies to shoreline and contact foam.")]
        [Range(0, 1)] public float foamMotion = .4f;
        [Tooltip("World-space foam pattern frequency. Higher values create smaller moving patches.")]
        [Min(.01f)] public float foamScale = 1.5f;
        [Tooltip("Foam pattern drift in world units per second. Zero freezes the pattern. Animation Rate controls stepping.")]
        [Min(0)] public float foamSpeed = .2f;
        [Header("Gentle waves")]
        [Tooltip("Strength of rolling surface normals, affecting lighting, reflections and refraction. Zero disables waves. The mesh stays at its authored level so shoreline contact and grass remain stable.")]
        [Range(0, .5f)] public float waveStrength = .08f;
        [Tooltip("Distance between the main wave crests, in world units.")]
        [Min(.1f)] public float waveLength = 3;
        [Tooltip("Wave travel in world units per second. Zero freezes the wave shape. Animation Rate controls stepping.")]
        [Min(0)] public float waveSpeed = .35f;
        [Tooltip("World-space travel direction in degrees: 0 along +X, 90 along +Z.")]
        [Range(0, 360)] public float waveDirection = 25;
        [Header("Pixel highlights")]
        [Tooltip("Fraction of world-grid cells containing a highlight. Zero removes all highlights.")]
        [Range(0, 1)] public float glintDensity = .08f;
        [Tooltip("Longest highlight as a fraction of its world-grid cell. Pixel lengths are rounded to whole pixels.")]
        [Range(.05f, 1)] public float glintLength = .52f;
        [Tooltip("Individual size differences. Zero gives equal lengths; one gives each highlight a fixed length between 25% and 100% of Maximum Length.")]
        [Range(0, 1)] public float glintLengthVariation;
        [Tooltip("Grow and shrink each highlight at its own phase and speed. Zero keeps lengths fixed; one animates between 25% and 100% of each highlight's length. Changes use whole pixels.")]
        [Range(0, 1)] public float glintLengthAnimation;
        [Tooltip("Base grow/shrink cycles per second, with slight speed variation per highlight. Independent of Cycle Speed and visibility. Zero freezes lengths; Animation Rate controls stepping.")]
        [Min(0)] public float glintLengthSpeed = .12f;
        [Tooltip("Fraction of highlights that remain visible throughout their cycle. Zero makes all cycle in and out; one keeps all visible. Permanent highlights can still animate their length.")]
        [Range(0, 1)] public float permanentGlintFraction;
        [Tooltip("World-grid frequency. Higher values place smaller cells closer together.")]
        [Min(.01f)] public float patternScale = 1.2f;
        [Tooltip("Visibility cycles per second for non-permanent highlights. Independent of Length Animation Speed. Zero freezes visibility.")]
        [Min(0)] public float glintSpeed = .12f;
        [Tooltip("Frames per second for highlights, foam, waves and distortion. Zero uses continuous animation.")]
        [Range(0, 30)] public float animationRate = 8;
        [Header("Surface distortion")]
        [Tooltip("World-space noise frequency. Higher values make smaller ripples; independent of the highlight pattern.")]
        [Min(.01f)] public float distortionScale = .65f;
        [Tooltip("Ripple drift in world units per second. Zero freezes distortion; Animation Rate controls stepping.")]
        [Min(0)] public float distortionSpeed = .18f;
        [Tooltip("Reflection UV displacement. Zero keeps reflections still. Uses the same ripples as refraction.")]
        [Range(0, .03f)] public float reflectionDistortion = .008f;
        [Tooltip("Underwater UV displacement, limited to samples behind the water. Zero disables refraction distortion.")]
        [Range(0, .03f)] public float refractionStrength = .008f;
        [Header("Reflection")]
        public WaterReflectionQuality reflectionQuality = WaterReflectionQuality.Low;
        public Color reflectionTint = new Color(.47f, .65f, .70f, 1);
        [Range(0, 1)] public float reflectionStrength = .26f;
        [Tooltip("Objects included in the planar capture. Water is excluded by its dedicated shader pass.")]
        public LayerMask reflectionLayers = ~0;
        [Min(1)] public float reflectionDistance = 150;
        [Range(-10, 10)] public int reflectionPriority;
        [Header("Lighting")]
        [Range(1, 6)] public int lightBands = 3;
        [Range(0, 1)] public float shadowStrength = .65f;
        [Range(0, 1)] public float ambientStrength = .25f;
        public bool cloudShadows = true;
        [Header("Shoreline grass")]
        [Tooltip("Keep grass whose roots are within this vertical depth below the water surface, in world units. For example, 0.5 keeps grass in the first half-unit of shallow water. Zero hides grass as soon as its roots are submerged. Placements are retained and reappear when the water or this value changes.")]
        [Min(0)] public float grassSubmergenceDepth = .5f;

        public const string ShaderName = "TerrainAuthoring/Water";
        public Material CreateMaterial()
        {
            var material = CreateDefaultMaterial();
            if (material) ApplyTo(material);
            return material;
        }
        public static Material CreateDefaultMaterial()
        {
            // Resources reference keeps the surface in exported prefabs and player builds.
            var shader = Resources.Load<Shader>("TerrainAuthoring/Water/Water");
            if (!shader) shader = Shader.Find(ShaderName);
            return shader ? new Material(shader) { name = "Water (generated)", hideFlags = HideFlags.HideAndDontSave } : null;
        }
        public void ApplyTo(Material material)
        {
            if (!material) return;
            material.SetColor("_ShallowColor", shallowColor); material.SetColor("_DeepColor", deepColor);
            material.SetColor("_WaterShadowColor", shadowColor); material.SetColor("_FoamColor", foamColor);
            material.SetColor("_ReflectionTint", reflectionTint);
            material.SetVector("_WaterDepth", new Vector4(Mathf.Max(.01f, depthDistance), Mathf.Clamp(depthBands, 2, 8), Mathf.Clamp01(opacity), Mathf.Clamp(foamWidth, 0, 8)));
            material.SetVector("_WaterPattern", new Vector4(Mathf.Clamp01(glintDensity), Mathf.Clamp(glintLength, .05f, 1), Mathf.Max(.01f, patternScale), Mathf.Max(0, glintSpeed)));
            material.SetVector("_WaterGlintStyle", GlintStyle);
            material.SetVector("_WaterDistortion", Distortion);
            material.SetVector("_WaterFoamMotion", FoamMotion);
            material.SetVector("_WaterWaves", Waves);
            material.SetVector("_WaterWaveDirection", WaveDirection);
            material.SetVector("_WaterSurface", new Vector4(Mathf.Clamp(refractionStrength, 0, .03f), Mathf.Clamp01(reflectionStrength), Mathf.Max(0, intersectionWidth), Mathf.Max(0, animationRate)));
            material.SetVector("_WaterLight", new Vector4(Mathf.Clamp(lightBands, 1, 6), Mathf.Clamp01(shadowStrength), Mathf.Clamp01(ambientStrength), cloudShadows ? 1 : 0));
        }
        public void ApplyTo(MaterialPropertyBlock properties)
        {
            if (properties == null) return;
            properties.SetColor("_ShallowColor", shallowColor); properties.SetColor("_DeepColor", deepColor);
            properties.SetColor("_WaterShadowColor", shadowColor); properties.SetColor("_FoamColor", foamColor);
            properties.SetColor("_ReflectionTint", reflectionTint);
            properties.SetVector("_WaterDepth", new Vector4(Mathf.Max(.01f, depthDistance), Mathf.Clamp(depthBands, 2, 8), Mathf.Clamp01(opacity), Mathf.Clamp(foamWidth, 0, 8)));
            properties.SetVector("_WaterPattern", new Vector4(Mathf.Clamp01(glintDensity), Mathf.Clamp(glintLength, .05f, 1), Mathf.Max(.01f, patternScale), Mathf.Max(0, glintSpeed)));
            properties.SetVector("_WaterGlintStyle", GlintStyle);
            properties.SetVector("_WaterDistortion", Distortion);
            properties.SetVector("_WaterFoamMotion", FoamMotion);
            properties.SetVector("_WaterWaves", Waves);
            properties.SetVector("_WaterWaveDirection", WaveDirection);
            properties.SetVector("_WaterSurface", new Vector4(Mathf.Clamp(refractionStrength, 0, .03f), Mathf.Clamp01(reflectionStrength), Mathf.Max(0, intersectionWidth), Mathf.Max(0, animationRate)));
            properties.SetVector("_WaterLight", new Vector4(Mathf.Clamp(lightBands, 1, 6), Mathf.Clamp01(shadowStrength), Mathf.Clamp01(ambientStrength), cloudShadows ? 1 : 0));
        }
        Vector4 Distortion => new Vector4(Mathf.Max(.01f, distortionScale), Mathf.Max(0, distortionSpeed), Mathf.Clamp(reflectionDistortion, 0, .03f), 0);
        Vector4 FoamMotion => new Vector4(Mathf.Clamp01(foamMotion), Mathf.Max(.01f, foamScale), Mathf.Max(0, foamSpeed), Mathf.Max(0, contactMaxDistance));
        Vector4 Waves => new Vector4(Mathf.Clamp(waveStrength, 0, .5f), Mathf.Max(.1f, waveLength), Mathf.Max(0, waveSpeed), 0);
        Vector4 WaveDirection => new Vector4(Mathf.Cos(waveDirection * Mathf.Deg2Rad), Mathf.Sin(waveDirection * Mathf.Deg2Rad), 0, 0);
        Vector4 GlintStyle => new Vector4(Mathf.Clamp01(glintLengthVariation), Mathf.Clamp01(glintLengthAnimation), Mathf.Clamp01(permanentGlintFraction), Mathf.Max(0, glintLengthSpeed));
    }
}
