using System;
using System.Collections.Generic;
using UnityEngine;
using Fnl=TerrainAuthoring.Noise.FastNoiseLite;
namespace TerrainAuthoring
{
    [CreateAssetMenu(menuName="Terrain Authoring/Noise Settings")]
    public sealed class TerrainNoiseSettings : TerrainNoiseSource
    {
        public enum Fractal { None, FBm, Ridged, PingPong }
        public enum WarpFractal { None, Progressive, Independent }
        [Serializable]
        public struct Configuration : IEquatable<Configuration>
        {
            [Tooltip("OpenSimplex2 is Godot Simplex; OpenSimplex2S is Godot Simplex Smooth.")]
            public Fnl.NoiseType generator;
            public int seed;
            public float frequency;
            [Tooltip("Applied before domain warp. 2D terrain sampling uses X/Y, matching Godot.")]
            public Vector3 offset;
            [Header("Fractal")]
            public Fractal fractal;
            [Range(1,10)] public int octaves;
            public float lacunarity,gain;
            [Range(0,1)] public float weightedStrength;
            public float pingPongStrength;
            [Header("Cellular")]
            public Fnl.CellularDistanceFunction distance;
            public Fnl.CellularReturnType cellularReturn;
            public float jitter;
            [Header("Domain warp (independent generator)")]
            public bool warpEnabled;
            public Fnl.DomainWarpType warpType;
            public float warpAmplitude,warpFrequency;
            public WarpFractal warpFractal;
            [Range(1,10)] public int warpOctaves;
            public float warpLacunarity,warpGain;
            public static Configuration NativeDefaults=>new Configuration{
                generator=Fnl.NoiseType.OpenSimplex2S,seed=0,frequency=.01f,fractal=Fractal.FBm,octaves=5,lacunarity=2,gain=.5f,pingPongStrength=2,
                distance=Fnl.CellularDistanceFunction.Euclidean,cellularReturn=Fnl.CellularReturnType.Distance,jitter=1,
                warpType=Fnl.DomainWarpType.OpenSimplex2,warpAmplitude=30,warpFrequency=.05f,warpFractal=WarpFractal.Progressive,warpOctaves=5,warpLacunarity=6,warpGain=.5f};
            public bool Equals(Configuration b)=>generator==b.generator&&seed==b.seed&&frequency==b.frequency&&offset.Equals(b.offset)&&fractal==b.fractal&&octaves==b.octaves&&lacunarity==b.lacunarity&&gain==b.gain&&weightedStrength==b.weightedStrength&&pingPongStrength==b.pingPongStrength&&distance==b.distance&&cellularReturn==b.cellularReturn&&jitter==b.jitter&&warpEnabled==b.warpEnabled&&warpType==b.warpType&&warpAmplitude==b.warpAmplitude&&warpFrequency==b.warpFrequency&&warpFractal==b.warpFractal&&warpOctaves==b.warpOctaves&&warpLacunarity==b.warpLacunarity&&warpGain==b.warpGain;
        }
        [Tooltip("Godot 4.6 defaults. Raw samples are not normalized or clamped; terrain vertical dimension supplies height amplitude.")]
        public Configuration settings=Configuration.NativeDefaults;
        [NonSerialized] Sampler cached;
        [NonSerialized] Configuration cachedSettings;
        public override ITerrainNoiseSampler CreateSampler()
        {
            if(cached==null||!settings.Equals(cachedSettings)){cachedSettings=settings;cached=new Sampler(settings);}
            return cached;
        }
        sealed class Sampler : ITerrainNoiseSampler
        {
            readonly Fnl noise,warp;
            readonly Vector3 offset;
            readonly bool warpEnabled;
            public Sampler(Configuration s)
            {
                offset=s.offset;warpEnabled=s.warpEnabled;
                noise=new Fnl(s.seed);noise.SetNoiseType(s.generator);noise.SetFrequency(s.frequency);
                noise.SetFractalType((Fnl.FractalType)s.fractal);noise.SetFractalOctaves(s.octaves);noise.SetFractalLacunarity(s.lacunarity);noise.SetFractalGain(s.gain);noise.SetFractalWeightedStrength(s.weightedStrength);noise.SetFractalPingPongStrength(s.pingPongStrength);
                noise.SetCellularDistanceFunction(s.distance);noise.SetCellularReturnType(s.cellularReturn);noise.SetCellularJitter(s.jitter);
                warp=new Fnl(s.seed);warp.SetDomainWarpType(s.warpType);warp.SetDomainWarpAmp(s.warpAmplitude);warp.SetFrequency(s.warpFrequency);
                warp.SetFractalType(s.warpFractal==WarpFractal.None?Fnl.FractalType.None:s.warpFractal==WarpFractal.Progressive?Fnl.FractalType.DomainWarpProgressive:Fnl.FractalType.DomainWarpIndependent);
                warp.SetFractalOctaves(s.warpOctaves);warp.SetFractalLacunarity(s.warpLacunarity);warp.SetFractalGain(s.warpGain);
            }
            public float Sample(float x,float y)
            {x+=offset.x;y+=offset.y;if(warpEnabled)warp.DomainWarp(ref x,ref y);return noise.GetNoise(x,y);}
            public float Sample(float x,float y,float z)
            {x+=offset.x;y+=offset.y;z+=offset.z;if(warpEnabled)warp.DomainWarp(ref x,ref y,ref z);return noise.GetNoise(x,y,z);}
        }
    }
}
