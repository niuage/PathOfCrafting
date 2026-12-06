using UnityEngine;
namespace TerrainAuthoring
{
    public sealed class TerrainRenderingResources : ScriptableObject
    {
        public Shader atlasShader,bakedShader;
        static TerrainRenderingResources current;
        public static TerrainRenderingResources Load()
        {
            if(!current)current=Resources.Load<TerrainRenderingResources>("TerrainAuthoring/Rendering");
            if(!current||!current.atlasShader||!current.bakedShader)throw new System.InvalidOperationException("Terrain rendering resources are missing. Reimport the Terrain Authoring Resources folder.");
            return current;
        }
    }
}
