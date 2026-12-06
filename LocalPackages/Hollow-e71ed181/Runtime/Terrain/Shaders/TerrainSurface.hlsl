#ifndef TERRAIN_AUTHORING_SURFACE_INCLUDED
#define TERRAIN_AUTHORING_SURFACE_INCLUDED
#include "TerrainLighting.hlsl"
#include "TerrainColorNoise.hlsl"
#include "TerrainCrispPatches.hlsl"
#include "TerrainPaths.hlsl"
TEXTURE2D_ARRAY(_TerrainTextures); SAMPLER(sampler_TerrainTextures);
CBUFFER_START(UnityPerMaterial)
float4 _Scales0,_Scales1,_Scales2,_Scales3;
float4 _Tint1,_Tint2,_Tint3,_Tint4,_Tint5,_Tint6,_Tint7,_Tint8,_Tint9,_Tint10,_Tint11,_Tint12,_Tint13,_Tint14,_Tint15;
float _BlendMode,_Sharpness,_BlendNoise,_BlendNoiseScale,_WallThreshold,_DefaultWall;
int _BareSoilGrassSlots;
CBUFFER_END
float4 _ChunkOffset,_CellSize,_ChunkDimensions;
TEXTURE2D(_RidgeNoise);
float _RidgeThreshold,_LedgeThreshold,_UseRidge,_UseLedge,_RidgeNoiseTileSize,_RidgeNoiseStrength;
float SlotScale(int id)
{
    switch(id)
    {
        case 0: return _Scales0.x;
        case 1: return _Scales0.y;
        case 2: return _Scales0.z;
        case 3: return _Scales0.w;
        case 4: return _Scales1.x;
        case 5: return _Scales1.y;
        case 6: return _Scales1.z;
        case 7: return _Scales1.w;
        case 8: return _Scales2.x;
        case 9: return _Scales2.y;
        case 10: return _Scales2.z;
        case 11: return _Scales2.w;
        case 12: return _Scales3.x;
        case 13: return _Scales3.y;
        case 14: return _Scales3.z;
        default:return 1;
    }
}
float TerrainHash(float2 p){return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453);}
float TerrainNoise(float2 p)
{
    float2 i=floor(p),f=frac(p);f=f*f*(3-2*f);
    return lerp(lerp(TerrainHash(i),TerrainHash(i+float2(1,0)),f.x),lerp(TerrainHash(i+float2(0,1)),TerrainHash(i+1),f.x),f.y);
}
float4 TerrainTex(int id,float2 uv,bool tintOnly=false)
{
    if(id==15)return 0;
    float4 tint=id==0?_Tint1:id==1?_Tint2:id==2?_Tint3:id==3?_Tint4:id==4?_Tint5:id==5?_Tint6:id==6?_Tint7:id==7?_Tint8:id==8?_Tint9:id==9?_Tint10:id==10?_Tint11:id==11?_Tint12:id==12?_Tint13:id==13?_Tint14:id==14?_Tint15:1;
    if(tintOnly)return tint;
    return SAMPLE_TEXTURE2D_ARRAY(_TerrainTextures,sampler_TerrainTextures,uv*SlotScale(id),id)*tint;
}
float4 TerrainSnap(float4 c)
{
    float m=max(max(c.x,c.y),max(c.z,c.w));
    if(m<.001)return float4(1,0,0,0);
    return c.x>=m-.001?float4(1,0,0,0):c.y>=m-.001?float4(0,1,0,0):c.z>=m-.001?float4(0,0,1,0):float4(0,0,0,1);
}
void TerrainColorWeights(float4 c0,float4 c1,float sharpness,out float weights[16])
{
    float total=0,maxRaw=0;int best=0;
    [unroll] for(int i=0;i<16;i++)
    {
        float raw=c0[i/4]*c1[i%4];if(raw>maxRaw){maxRaw=raw;best=i;}
        weights[i]=pow(max(raw,0),2+sharpness*2);total+=weights[i];
    }
    [unroll] for(int j=0;j<16;j++)weights[j]=total>.001?weights[j]/total:(j==best?1:0);
}
float4 TerrainColors(float2 uv,float4 c0,float4 c1,float sharpness,bool wall,bool tintOnly=false)
{
    if(wall){c0=TerrainSnap(c0);c1=TerrainSnap(c1);}
    float weights[16];TerrainColorWeights(c0,c1,sharpness,weights);float4 color=0;float total=0;
    [unroll] for(int i=0;i<16;i++)if(weights[i]>.01){color+=TerrainTex(i,uv,tintOnly)*weights[i];total+=weights[i];}
    return wall&&total>.001?color/total:color;
}
struct TerrainAttributes
{
    float4 positionOS:POSITION;float3 normalOS:NORMAL;float4 color0:COLOR;
    float2 edge:TEXCOORD0;float2 uv2:TEXCOORD1;float4 color1:TEXCOORD2;
    float4 geometry:TEXCOORD3;float4 blend:TEXCOORD4;float4 masks:TEXCOORD5;float3 source:TEXCOORD6;
};
struct TerrainVaryings
{
    float4 positionCS:SV_POSITION;float3 positionWS:TEXCOORD0;float3 normalWS:TEXCOORD1;
    float3 localPosition:TEXCOORD2;float2 edge:TEXCOORD3;float4 color0:TEXCOORD4;float4 color1:TEXCOORD5;
    float4 geometry:TEXCOORD6;float2 uv2:TEXCOORD7; // w: disabled (0), automatic (1), forced (2)
    nointerpolation float4 flatData:TEXCOORD8; // packed materials, mat C, hard-triangle ID, nearest wall ID
    float2 transition:TEXCOORD12;float2 weights:TEXCOORD9;float boundary:TEXCOORD10;float3 normalOS:TEXCOORD11;
};
TerrainVaryings TerrainVertex(TerrainAttributes i)
{
    TerrainVaryings o=(TerrainVaryings)0;
    o.positionWS=TransformObjectToWorld(i.positionOS.xyz);o.positionCS=TransformWorldToHClip(o.positionWS);
    o.normalWS=TransformObjectToWorldNormal(i.normalOS);o.normalOS=i.normalOS;o.localPosition=i.positionOS.xyz+_ChunkOffset.xyz;
    o.transition=step(float2(_RidgeThreshold,_LedgeThreshold),max(i.edge.x,i.edge.y));o.edge=i.edge;o.color0=i.color0;o.color1=i.color1;o.geometry=float4(i.geometry.xyz,i.masks.x+i.masks.y);o.uv2=i.uv2;
    o.flatData=float4(i.blend.xy,i.masks.z,i.geometry.w);o.weights=i.blend.zw;o.boundary=i.blend.w>=1.5?1:0;return o;
}
int TerrainDominantChannel(float4 color)
{
    float largest=max(max(color.x,color.y),max(color.z,color.w));
    return color.x==largest?0:color.y==largest?1:color.z==largest?2:3;
}
bool TerrainGroundTintOnly(TerrainVaryings i,bool crisp,int patchSlot)
{
    // Match GrassJob's floor, edge and authored slot tests before density or camera culling.
    if(_BareSoilGrassSlots==0 || i.geometry.x<.5 || i.geometry.w<.5 || i.edge.y>0 || i.edge.x>.5)return false;
    if(i.geometry.w>1.5)return true;
    int slot=crisp?patchSlot:TerrainDominantChannel(i.color0)*4+TerrainDominantChannel(i.color1);
    return (_BareSoilGrassSlots & (1<<slot))!=0;
}
float4 TerrainSample(TerrainVaryings i)
{
    bool isFloor=i.normalOS.y>_WallThreshold;
    float2 floorTiling=1/_ChunkDimensions.xz,wallTiling=1/_ChunkDimensions.xy;
    float2 uv=i.uv2*floorTiling;
    bool hard=_BlendMode>.5&&_BlendMode<2.5;bool crisp=_BlendMode>2.5;float sharpness=_Sharpness;
    if(!hard&&_BlendNoise>0)sharpness=lerp(_Sharpness,_Sharpness*(.5+TerrainNoise(i.positionWS.xz*_BlendNoiseScale)),_BlendNoise);
    float4 color;
    int patchSlot=0;
    if(isFloor&&crisp)patchSlot=TerrainPatchSelect(i.flatData.xy,i.weights,i.localPosition.xz,_BlendNoise,_BlendNoiseScale);
    bool tintOnly=isFloor&&TerrainGroundTintOnly(i,crisp,patchSlot);
    if(!isFloor)
    {
        // Original dual wall projections, in terrain-local space so moving or
        // rotating a terrain does not slide its texture coordinates.
        float2 uvX=(i.localPosition.zy/_CellSize.yx)*wallTiling;
        float2 uvZ=(i.localPosition.xy/_CellSize.xy)*wallTiling;
        float2 normal=abs(i.normalOS.xz);float total=normal.x+normal.y;
        float2 projection=total>0?normal/total:float2(0,1);
        float4 x=TerrainColors(uvX,i.color0,i.color1,sharpness,true),z=TerrainColors(uvZ,i.color0,i.color1,sharpness,true);
        color=float4(x.rgb*projection.x+z.rgb*projection.y,x.a);
    }
    else if(crisp)
        color=TerrainTex(patchSlot,uv,tintOnly);
    else if(hard)
    {
        int id=_BlendMode>1.5?(int)i.flatData.z:(int)round(fmod(i.flatData.x*255,16));color=TerrainTex(id,uv,tintOnly);
    }
    else if(i.boundary>.5)color=TerrainColors(uv,i.color0,i.color1,sharpness,false,tintOnly);
    else
    {
        int a=(int)round(fmod(i.flatData.x*255,16)),b=(int)floor(i.flatData.x*255/16),c=(int)round(i.flatData.y*15);
        float3 weights=max(float3(i.weights,1-i.weights.x-i.weights.y),0);float total=dot(weights,1);if(total>.001)weights/=total;
        if(_BlendNoise>0)
        {float offset=(TerrainNoise(i.positionWS.xz*_BlendNoiseScale)-.5)*_BlendNoise;weights=saturate(weights+float3(offset,-offset*.5,-offset*.5));total=dot(weights,1);if(total>.001)weights/=total;}
        if(_Sharpness>0){weights=pow(max(weights,0),1+_Sharpness);total=dot(weights,1);if(total>.001)weights/=total;}
        color=TerrainTex(a,uv,tintOnly)*weights.x+TerrainTex(b,uv,tintOnly)*weights.y+TerrainTex(c,uv,tintOnly)*weights.z;
    }
    if(isFloor)
    {
        // Vary the ground before applying wall-colored ridge/ledge strips, so
        // those strips also retain the wall color when walls are excluded.
        if(_ColorNoiseAffectWalls<=.5)color.rgb=TerrainColorVariation(color.rgb,i.localPosition.xz);
        // Ledges take precedence; nearest painted wall is flat per triangle.
        bool ledge=_UseLedge>.5&&i.geometry.z>.5;
        bool ridge=_UseRidge>.5&&i.geometry.y>.5;
        if(ledge||ridge)
        {
            float threshold=ledge?_LedgeThreshold:_RidgeThreshold;
            float factor=ledge?i.transition.y:i.transition.x;
            if(_RidgeNoiseStrength>0)
            {
                float2 noiseUV=i.positionWS.xz*_RidgeNoiseTileSize;
                uint width,height;_RidgeNoise.GetDimensions(width,height);
                // Native point sampling starts at the image's top row. Address
                // that texel's center explicitly, including exact row boundaries.
                noiseUV.y=(height-floor(frac(noiseUV.y)*height)-.5)/height;
                float noise=SAMPLE_TEXTURE2D(_RidgeNoise,sampler_PointRepeat,noiseUV).r;
                factor=step(threshold+(noise-.5)*_RidgeNoiseStrength,max(i.edge.x,i.edge.y));
            }
            float3 wall=TerrainTex((int)i.flatData.w,i.uv2*wallTiling).rgb;
            color.rgb=lerp(color.rgb,wall,factor);
        }
    }
    // Opting walls in restores variation over the complete composited surface.
    // This shared path also controls runtime and exported albedo atlases.
    if(_ColorNoiseAffectWalls>.5)color.rgb=TerrainColorVariation(color.rgb,i.localPosition.xz);
    return color;
}
#endif
