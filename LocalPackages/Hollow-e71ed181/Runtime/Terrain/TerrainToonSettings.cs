using System;
using UnityEngine;
namespace TerrainAuthoring
{
    [Serializable]
    public struct TerrainToonSettings
    {
        [Range(1,10)] public int bands;
        [Range(0,1),Tooltip("Transition width between toon bands. 0 gives hard native steps; 1 matches the softened bands of the original pixel grass and its cloud shadows.")]
        public float bandSoftness;
        // Zero remains the original 0.3 strength when loading scenes and prefabs
        // saved before this control existed, without migrating their source data.
        [SerializeField] float lightStrengthOffset;
        public float lightStrength {get=>Mathf.Clamp(.3f+lightStrengthOffset,0,2);set=>lightStrengthOffset=Mathf.Clamp(value,0,2)-.3f;}
        public Color shadowColor;
        [Range(-1,.5f)] public float shadowIntensity;
        [Range(0,1),Tooltip("Ambient light added to the toon lighting. Use 1 with Lit strength 1 to match the pixel pipeline. Uses the scene's cloud/day-night environment, or ambient probes when no environment is present.")]
        public float ambientStrength;
        public static TerrainToonSettings NativeDefaults=>new TerrainToonSettings{bands=5,shadowColor=Color.black};
        public void Apply(MaterialPropertyBlock properties)
        {
            properties.SetFloat("_ToonBands",Mathf.Clamp(bands,1,10));properties.SetColor("_ToonShadowColor",shadowColor.linear);
            properties.SetFloat("_ToonBandSoftness",bandSoftness);
            properties.SetFloat("_ToonShadowIntensity",shadowIntensity);
            properties.SetFloat("_ToonLightStrength",lightStrength);
            properties.SetFloat("_ToonAmbientStrength",ambientStrength);
        }
    }
}
