using System;
using UnityEngine;
namespace TerrainAuthoring
{
    [Serializable]
    public sealed class TerrainColorNoiseLayer
    {
        [Range(0,1),Tooltip("How much this layer changes the painted color. Zero disables the layer.")]
        public float strength;
        [Tooltip("Optional grayscale noise. Empty uses built-in procedural noise. For a reusable pattern, assign Runtime/Terrain/Textures/GrassColorVariationNoise.png from this package. Texture sampling repeats across the terrain.")]
        public Texture2D texture;
        [Min(.01f),Tooltip("Approximate noise feature size in terrain-local units. An assigned texture repeats at this size.")]
        public float patchSize=40;
        public int seed;
        [Range(0,1),Tooltip("Higher thresholds produce fewer colored patches.")]
        public float threshold=.5f;
        [Range(0,1),Tooltip("Transition width around the threshold. Zero gives crisp patch edges.")]
        public float edgeSoftness=.1f;
        [ColorUsage(false,true),Tooltip("Linear RGB multipliers: 1 leaves a channel unchanged, 0.8 darkens it, and 1.2 brightens it. Alpha is unused.")]
        public Color gain=Color.white;
        internal void Apply(MaterialPropertyBlock properties,int layer,bool enabled)
        {
            uint key=unchecked((uint)seed);key^=key>>16;key*=0x7feb352d;key^=key>>15;key*=0x846ca68b;key^=key>>16;
            properties.SetTexture("_ColorNoiseTexture"+layer,texture?texture:Texture2D.grayTexture);
            properties.SetVector("_ColorNoiseParams"+layer,new Vector4(1/Mathf.Max(.01f,patchSize),Mathf.Clamp01(threshold),Mathf.Clamp01(edgeSoftness),enabled?Mathf.Clamp01(strength):0));
            // Gain is already a linear multiplier, unlike an sRGB surface tint.
            properties.SetVector("_ColorNoiseGain"+layer,new Vector4(Mathf.Max(0,gain.r),Mathf.Max(0,gain.g),Mathf.Max(0,gain.b),texture?1:0));
            properties.SetVector("_ColorNoiseOffset"+layer,new Vector4((key&0xffff)/256f,(key>>16)/256f,0,0));
        }
    }
    [Serializable]
    public sealed class TerrainColorNoise
    {
        [Tooltip("Apply color variation to wall faces as well as the ground. Uses the same floor/wall classification as terrain texturing. Off keeps wall colors unchanged.")]
        public bool affectWalls;
        [Tooltip("Apply the same color variation to grass blades at their roots.")]
        public bool affectGrass=true;
        public TerrainColorNoiseLayer layer1=new TerrainColorNoiseLayer{patchSize=40,gain=new Color(.8f,.8f,.8f,1)};
        public TerrainColorNoiseLayer layer2=new TerrainColorNoiseLayer{patchSize=14,seed=1,gain=new Color(1.2f,1.2f,1.2f,1)};
        public void Apply(MaterialPropertyBlock properties,bool grass=false)
        {
            properties.SetFloat("_ColorNoiseAffectWalls",affectWalls?1:0);
            bool enabled=!grass||affectGrass;
            (layer1??new TerrainColorNoiseLayer()).Apply(properties,1,enabled);
            (layer2??new TerrainColorNoiseLayer()).Apply(properties,2,enabled);
        }
    }
}
