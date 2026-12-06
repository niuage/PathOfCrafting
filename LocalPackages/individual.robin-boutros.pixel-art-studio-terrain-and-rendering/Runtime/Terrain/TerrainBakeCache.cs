using System.Collections.Generic;
using UnityEngine;
namespace TerrainAuthoring
{
    // A private working set, never a scene/prefab asset. Saved payloads are separate.
    public sealed class TerrainBakeCache : ScriptableObject
    {
        public string owner;
        public MeshTerrain ownerTerrain;
        public List<TerrainCachedChunk> chunks=new List<TerrainCachedChunk>();
        void OnDisable() { foreach(var chunk in chunks)chunk.ReleasePicking(); }
        public void Release()
        {
            foreach(var chunk in chunks)chunk.ReleasePicking();
            foreach(var chunk in chunks)if(chunk.ownsMesh&&chunk.mesh)Dispose(chunk.mesh);
            chunks.Clear();Dispose(this);
        }
        static void Dispose(Object value){if(Application.isPlaying)Destroy(value);else DestroyImmediate(value);}
    }
}
