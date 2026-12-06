using System;
using System.Collections.Generic;
using UnityEngine;

namespace TerrainAuthoring
{
    public enum TerrainShape { Cubic, Polyhedron, RoundedPolyhedron, SemiRound, Spherical }
    public enum TerrainStorage { Baked, RegenerateOnLoad }
    public enum TerrainBlend { SmoothedTriangles, HardSquares, HardTriangles, CrispPatches }
    public enum GrassRule : byte { Automatic, Disabled, Forced }

    [Serializable]
    public sealed class TerrainChunkData
    {
        public Vector2Int coordinate;
        public TerrainShape shape = TerrainShape.Polyhedron;
        public float[] heights;
        public byte[] ground, walls;
        public GrassRule[] grass;
        public TerrainChunkData(Vector2Int coordinate, int count, byte wall)
        {
            this.coordinate = coordinate;
            heights = new float[count]; ground = new byte[count]; walls = new byte[count]; grass = new GrassRule[count];
            Array.Fill(walls, wall);
        }
    }
    [Serializable]
    public sealed class TerrainTextureSlot
    {
        public string name = "Surface";
        public Texture2D texture;
        public Color tint = Color.white;
        [Min(.01f), Tooltip("Texture repeats across one terrain chunk. 1 stretches the image across the whole chunk; increase this value for smaller, more detailed tiles.")] public float scale = 1;
        public bool grass;
        public Texture2D grassSprite;
    }



    [Serializable]
    public sealed class TerrainCachedChunk
    {
        public Vector2Int coordinate;
        public Mesh mesh,collisionMesh;
        public bool ownsMesh;
        public string sourceHash, grassHash;
        [NonSerialized] public uint grassRevision;
        [NonSerialized] internal TerrainPickingCache picking;
        internal void ReleasePicking() { picking?.Dispose(); picking=null; }
        public List<TerrainGrassInstance> grass = new List<TerrainGrassInstance>();
    }
    [Serializable]
    public struct TerrainGrassInstance
    {
        public Vector3 position, normal;
        public Vector3 shadingNormal;
        public Color color;
        public int style,index;
        public bool forced;
    }

}
