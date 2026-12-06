using UnityEditor;
namespace TerrainAuthoring.Editor
{
    public static class TerrainAtlasBaker
    {
        public static TerrainAtlasResult Bake(MeshTerrain terrain,TerrainCachedChunk chunk,int polygonResolution=32,bool progress=true)
        {
            try{return TerrainAtlasGpu.Bake(terrain,chunk,polygonResolution,includePaths:true,cancel:progress?(System.Func<int,int,bool>)((done,total)=>EditorUtility.DisplayCancelableProgressBar("Bake terrain surface",chunk.coordinate.ToString(),(float)done/total)):null);}
            finally{if(progress)EditorUtility.ClearProgressBar();}
        }
    }
}
