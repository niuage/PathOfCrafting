using System;
using System.Collections.Generic;
using UnityEngine;
namespace TerrainAuthoring
{
    // Immutable saved payload index. Authoritative source remains on MeshTerrain.
    public sealed class TerrainBakedData : ScriptableObject
    {
        public string owner;
        public List<TerrainPersistedChunk> chunks=new List<TerrainPersistedChunk>();
    }
    [Serializable]
    public sealed class TerrainPersistedChunk
    {
        public Vector2Int coordinate;
        public string sourceHash,grassHash;
        public Mesh surface,collision;
        public TerrainGrassPayload grass;
    }
}
