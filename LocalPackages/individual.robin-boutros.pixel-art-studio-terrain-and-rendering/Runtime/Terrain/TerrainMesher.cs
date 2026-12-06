using UnityEngine;
namespace TerrainAuthoring
{
    public static class TerrainMesher
    {
        static readonly float[] thresholds={.6f,1.3f,2.1f,5,20};
        public static float Threshold(TerrainShape shape)=>thresholds[(int)shape];
        public static float ScaleThreshold(float threshold,int samplesX,int samplesZ,Vector2 cellSize)
        {
            // GDScript divides the integer sample dimensions by integer 33 before averaging.
            return threshold*Mathf.Clamp((cellSize.x+cellSize.y)/4,.3f,1)*Mathf.Clamp((samplesX/33+samplesZ/33)/2f,.5f,2);
        }
        public static void Build(MeshTerrain terrain,TerrainChunkData chunk,Mesh mesh)
            => TerrainGeneration.Build(terrain,chunk,mesh);
    }
}
