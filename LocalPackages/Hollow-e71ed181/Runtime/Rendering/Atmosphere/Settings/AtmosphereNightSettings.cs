using UnityEngine;

namespace PixelDemo.Atmosphere
{
    [CreateAssetMenu(menuName="Pixel Art/Settings/Night Settings")]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceAssembly: "Assembly-CSharp")]
    public sealed class AtmosphereNightSettings : ScriptableObject
    {
        [Tooltip("Apply the night tint, vignette and grain through the Pixel Renderer in Scene and Game views.")]
        public bool nightFinish = true;
        [Tooltip("Extra edge darkening at night. Zero disables it; one blacks out the far edges. Works without a post-processing Volume and does not modify its existing vignette.")]
        [Range(0, 1)]
        public float nightVignette = .12f;

        [Tooltip("Brightness-relative grain contrast, softened in deep shadows and highlights. Zero disables grain; 0.08 is a subtle starting point. Saved additive-grain values are retained, so adjust this after upgrading.")]
        [Range(0, .5f)]
        public float nightGrain = .08f;
        [Tooltip("Grain size in rendered pixels, before pixel upscaling. One gives the finest grain.")]
        [Range(1, 4)] public int nightGrainSize = 1;
        [Tooltip("Grain pattern updates per second in Play Mode. Zero holds the pattern still; Edit Mode is always static.")]
        [Range(0, 60)] public float nightGrainRate = 24;
    }
}
