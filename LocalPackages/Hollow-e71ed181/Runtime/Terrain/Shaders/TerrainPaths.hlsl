#ifndef TERRAIN_AUTHORING_PATHS_INCLUDED
#define TERRAIN_AUTHORING_PATHS_INCLUDED
TEXTURE2D_ARRAY(_TerrainPathDistances);
TEXTURE2D(_TerrainPathMetadata);
TEXTURE2D_ARRAY(_TerrainPathTextures); SAMPLER(sampler_TerrainPathTextures);
float _TerrainPathEnabled, _TerrainPathWallThreshold, _TerrainPathCount, _TerrainPathDistanceBand;
float4 _TerrainPathMapping, _TerrainPathTiling;
float4x4 _TerrainPathWorldToLocal;
float4 _TerrainPathScales[4], _TerrainPathSurfaceTints[6], _TerrainPathData[64];
float4 TerrainPathData(int path,int part)
{
    // Common chunks use uniforms; larger path counts have no fixed shader-array cap.
    if(_TerrainPathCount<=32)return _TerrainPathData[path*2+part];
    return LOAD_TEXTURE2D(_TerrainPathMetadata,int2(part,path));
}
float TerrainPathCoverage(int path,float softness,float2 uv,float pixelWidth)
{
    float distance=SAMPLE_TEXTURE2D_ARRAY_LOD(_TerrainPathDistances,sampler_LinearClamp,uv,path,0).r;
    if(softness>0)return 1-smoothstep(0,softness,distance);
    // A screen-pixel coverage ramp antialiases the zero crossing. It never becomes
    // a terrain-cell-sized feather, and the curve is not snapped to cache texels.
    return saturate(.5-distance/max(pixelWidth,.00001));
}
float3 TerrainPathColor(int path,int slot,float2 local)
{
    float scale=_TerrainPathScales[slot/4][slot%4];
    float3 paletteTint=slot<6?_TerrainPathSurfaceTints[slot].rgb:1;
    return SAMPLE_TEXTURE2D_ARRAY(_TerrainPathTextures,sampler_TerrainPathTextures,local*_TerrainPathTiling.xy*scale,slot).rgb*paletteTint*TerrainPathData(path,1).rgb;
}
float4 TerrainApplyPaths(float4 color,float3 worldPosition,float3 normalOS)
{
    if(_TerrainPathEnabled<.5)return color;
    float pixelWidth=min(max(length(ddx(worldPosition.xz)),length(ddy(worldPosition.xz))),_TerrainPathDistanceBand);
    if(normalOS.y<=_TerrainPathWallThreshold||color.a<.5)return color;
    float2 local=mul(_TerrainPathWorldToLocal,float4(worldPosition,1)).xz;
    float2 uv=local*_TerrainPathMapping.xy+_TerrainPathMapping.zw;
    float remaining=1,groupRemaining=1;float3 result=0;
    [loop] for(int path=0;path<(int)_TerrainPathCount;path++)
    {
        float4 shape=TerrainPathData(path,0);
        if(path==(int)shape.z)groupRemaining=1;
        float coverage=TerrainPathCoverage(path,shape.x,uv,pixelWidth);
        groupRemaining*=1-coverage;
        if(coverage>0)
        {
            float weight=remaining*coverage;
            // Preserve the existing priority, local coverage, then stable-ID order.
            // Fully covering paths return early; only tied, overlapping feathered
            // edges need comparisons with other paths in the same priority group.
            int end=coverage>=1?path:(int)shape.w;
            [loop] for(int other=(int)shape.z;other<end;other++)
            {
                if(other==path)continue;
                float otherCoverage=TerrainPathCoverage(other,TerrainPathData(other,0).x,uv,pixelWidth);
                if(otherCoverage>coverage||(otherCoverage==coverage&&other<path))weight*=1-otherCoverage;
                if(weight<=0)break;
            }
            if(weight>0)
            {
                float3 paint=TerrainPathColor(path,(int)shape.y,local);
                if(weight>=1)return float4(paint,color.a);
                result+=paint*weight;
            }
        }
        if(path+1==(int)shape.w)
        {
            remaining*=groupRemaining;
            if(remaining<=0)break;
        }
    }
    color.rgb=color.rgb*remaining+result;
    return color;
}
#endif
