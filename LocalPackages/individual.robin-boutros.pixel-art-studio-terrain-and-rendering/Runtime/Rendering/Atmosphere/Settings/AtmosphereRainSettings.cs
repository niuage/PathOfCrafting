using UnityEngine;

namespace PixelDemo.Atmosphere
{
    [CreateAssetMenu(menuName="Pixel Art/Settings/Rain Settings")]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
    public sealed class AtmosphereRainSettings : ScriptableObject
    {
        // Keep the leaf shader's amplitude cap and foliage culling bounds in sync.
        public const float MaximumLeafResponseStrength = 5;
        public Texture2D rainStreakTexture;
        public bool rain;
        [Range(0, 1)]
        public float rainIntensity = .65f;

        [Header("Streaks")]
        [Tooltip("Fall-speed multiplier for the streak pattern. 1 preserves the original speed; 0 freezes scrolling. Surface impacts and leaf response keep animating.")]
        [Min(0)] public float streakSpeed = 1;
        [Tooltip("Rotation in degrees counterclockwise from the original screen-space fall direction. 0 preserves the original drift. Changes travel direction, not the painted streak shape.")]
        [Range(-180, 180)] public float streakDirection;
        [Tooltip("Size multiplier for the repeating streak texture. 1 preserves the original size. Larger values make larger, fewer streaks; smaller values make smaller, more numerous streaks.")]
        [Range(.25f, 4)] public float streakScale = 1;

        [Header("Surface impacts")]
        [Tooltip("Brightness of short impact crowns on gently sloped visible surfaces. Zero disables ground splashes.")]
        [Range(0, 1)] public float splashStrength = .55f;
        [Tooltip("Approximate impact sites per square world unit. Positions remain fixed during camera movement.")]
        [Range(.25f, 8)] public float impactDensity = 2;
        [Tooltip("Ground impact radius in world units.")]
        [Range(.04f, .3f)] public float splashRadius = .12f;
        [Tooltip("Steeper surfaces do not receive ground splashes.")]
        [Range(0, 75)] public float maximumSplashSlope = 50;

        [Header("Upper-edge spatter")]
        [Tooltip("Small droplets above upper depth silhouettes, including tree canopies. Zero disables edge spatter.")]
        [Range(0, 1)] public float spatterStrength = .65f;
        [Tooltip("Maximum droplet height in pixels of the pixel renderer, independent of display resolution.")]
        [Range(1, 6)] public int spatterHeight = 3;

        [Header("Water ripples")]
        [Tooltip("Expanding impact rings on visible Water Surface geometry. Requires the Water Renderer Feature. Zero disables ripples.")]
        [Range(0, 1)] public float rippleStrength = .5f;
        [Tooltip("Maximum ripple radius in world units.")]
        [Range(.08f, .6f)] public float rippleRadius = .28f;

        [Header("Leaf response")]
        [Tooltip("Rain dip multiplier for upward-facing leaf clusters. 0 disables the response; 1 uses the leaf material's Rain Dip at Strength 1; 5 gives five times that movement. Rain Intensity, surface exposure and cluster variation reduce the result. Wind is controlled separately on the material.")]
        [Range(0, MaximumLeafResponseStrength)] public float leafResponseStrength = .75f;
        [Tooltip("Impact opportunities per second for each exposed leaf cluster. Random missed impacts and quiet gaps keep the canopy from moving in unison.")]
        [Range(.1f, 4)] public float leafImpactRate = 1.2f;
        [Tooltip("Seconds for a leaf cluster to dip, rebound and settle after an impact.")]
        [Range(.15f, 1)] public float leafRecoveryTime = .42f;

        [Header("Lightning")]
        [Tooltip("Automatic lightning during Play Mode while Rain and Rain Intensity are enabled. Use Preview Lightning on this asset or Pixel Atmosphere to test a strike.")]
        public bool lightning = true;
        [Tooltip("Random quiet interval in seconds between completed strikes, including after the last flash of a double strike.")]
        public Vector2 lightningInterval = new(10, 24);
        [Tooltip("Duration in seconds of each flash: a fast bright peak followed by a short decay.")]
        [Range(.05f, 2)] public float lightningDuration = .28f;
        [Tooltip("Intensity of the temporary directional light. Zero disables lightning. The normal sun and moon settings are preserved.")]
        [Range(0, 20)] public float lightningIntensity = 3.5f;
        [ColorUsage(false, true)] public Color lightningColor = new(.7f, .8f, 1);
        [Tooltip("Percentage of strikes followed by a second flash from the same direction.")]
        [Range(0, 100)] public float doubleFlashChance = 35;
        [Tooltip("Random dark gap in seconds between the end of the first flash and the start of the second.")]
        public Vector2 doubleFlashGap = new(.06f, .15f);
        [Range(0, 1)] public float secondFlashStrength = .75f;
        [Tooltip("Random light elevation in degrees above the horizon. The compass direction is randomized for each strike.")]
        public Vector2 lightningElevation = new(30, 65);
        [Tooltip("Independent random sequence for strike timing and direction. Changing this restarts the schedule.")]
        public int lightningSeed = 1947;

        [Header("Lightning leaf highlights")]
        [Tooltip("Blue-white highlight on leaf clusters facing the flash. Unselected clusters retain their ordinary canopy lighting.")]
        [Range(0, 1)] public float lightningLeafStrength = .9f;
        [Tooltip("Blue tone for darker highlighted clusters. Unselected clusters keep their original green shading.")]
        [ColorUsage(false, true)] public Color lightningLeafShadeColor = new(.39f, .5f, .78f);
        [Tooltip("Pale-blue tone between the blue clusters and near-white highlights.")]
        [ColorUsage(false, true)] public Color lightningLeafMidColor = new(.64f, .76f, .96f);
        [InspectorName("Lightning Leaf Bright Color")]
        [Tooltip("Near-white tone for the brightest highlighted clusters. Retains the previously saved Lightning Leaf Color.")]
        [ColorUsage(false, true)] public Color lightningLeafColor = new(.9f, .97f, 1);
        [Tooltip("Stable variation between the three palette colors per cluster. Zero chooses tones by light facing; one distributes tones independently. Does not change highlight coverage.")]
        [Range(0, 1)] public float lightningLeafToneVariation = .8f;
        [Tooltip("Wrap the lightning highlight around the canopy. Zero uses the original normal facing; higher values include more side-facing clusters. Coverage and cast shadows still preserve dark pockets.")]
        [Range(0, 1)] public float lightningLeafWrap = .35f;
        [Tooltip("Higher values preserve more dark canopy patches by requiring clusters to face the flash more directly.")]
        [Range(0, .95f)] public float lightningLeafThreshold = .5f;
        [Tooltip("Stable variation of the highlight threshold per cluster. This breaks up large uniform bright areas without random flicker.")]
        [Range(0, .45f)] public float lightningLeafVariation = .22f;
        [Tooltip("Fraction of eligible clusters that can receive the pale highlight. Lower values retain green pockets even on a canopy facing the flash directly.")]
        [Range(0, 1)] public float lightningLeafCoverage = .7f;
    }
}
