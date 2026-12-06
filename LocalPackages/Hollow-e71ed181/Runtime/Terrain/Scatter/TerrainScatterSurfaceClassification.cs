using UnityEngine;
using Unity.Mathematics;

namespace TerrainAuthoring
{
    /// <summary>Authored mesh-channel material classification, independent of grass and decorative textures.</summary>
    public static class TerrainScatterSurfaceClassification
    {
        public static int MaterialSlot(MeshTerrain terrain,Vector2 localXZ,Vector4 color0,Vector4 color1,Vector4 flatBlend,Vector4 interpolatedBlend,Vector4 flatMasks)
        {
            if(terrain.blendMode==TerrainBlend.CrispPatches)
                return TerrainCrispPatches.Select(TerrainCrispPatches.Unpack(flatBlend.x,flatBlend.y),
                    new float2(interpolatedBlend.z,interpolatedBlend.w),new float2(localXZ.x,localXZ.y),terrain.blendNoiseStrength,terrain.blendNoiseScale);
            if(terrain.blendMode==TerrainBlend.HardTriangles)return Mathf.RoundToInt(flatMasks.z);
            int packed=Mathf.RoundToInt(flatBlend.x*255),a=packed%16;
            if(terrain.blendMode==TerrainBlend.HardSquares)return a;
            // Boundary triangles use the dual authored color channels. Other smooth floors use A/B/C weights.
            if(flatBlend.w>=1.5f)return TerrainMaterialAssignment.Decode(color0,color1);
            int b=packed/16,c=Mathf.RoundToInt(flatBlend.y*15);
            float wa=Mathf.Max(0,interpolatedBlend.z),wb=Mathf.Max(0,interpolatedBlend.w),wc=Mathf.Max(0,1-interpolatedBlend.z-interpolatedBlend.w);
            return wa>=wb&&wa>=wc?a:wb>=wc?b:c;
        }
    }
}
