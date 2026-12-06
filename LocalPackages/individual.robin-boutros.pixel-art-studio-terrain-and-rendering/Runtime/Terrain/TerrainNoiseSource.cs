using UnityEngine;

namespace TerrainAuthoring
{
    public interface ITerrainNoiseSampler
    {
        float Sample(float x,float y);
        float Sample(float x,float y,float z);
    }
    // Custom noise resources supply an immutable sampler for each generation pass.
    public abstract class TerrainNoiseSource : ScriptableObject
    {
        public abstract ITerrainNoiseSampler CreateSampler();
        public float Sample(float x,float y)=>CreateSampler().Sample(x,y);
        public float Sample(float x,float y,float z)=>CreateSampler().Sample(x,y,z);
    }
}
