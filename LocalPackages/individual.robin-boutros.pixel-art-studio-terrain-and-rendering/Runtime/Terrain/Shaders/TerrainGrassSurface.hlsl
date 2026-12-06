#ifndef TERRAIN_AUTHORING_GRASS_SURFACE_INCLUDED
#define TERRAIN_AUTHORING_GRASS_SURFACE_INCLUDED
TEXTURE2D_ARRAY(_GrassTextures);SAMPLER(sampler_GrassTextures);
TEXTURE2D_ARRAY(_AccentSprites);SAMPLER(sampler_AccentSprites);
float4 _AccentGeometry[32];
float _AccentCount,_AccentColorNoise;
int TerrainAccentIndex(float4 style){int id=(int)floor(style.w*.5)-1;return id>=0&&id<(int)_AccentCount?id:-1;}
float4 _GrassTint1,_GrassTint2,_GrassTint3,_GrassTint4,_GrassTint5,_GrassTint6,_GrassTint7,_GrassTint8,_GrassTint9,_GrassTint10,_GrassTint11,_GrassTint12,_GrassTint13,_GrassTint14,_GrassTint15;
float4 _GrassBase0,_GrassBase1,_GrassBase2,_GrassBase3,_GrassEnabled0,_GrassEnabled1,_GrassEnabled2,_GrassEnabled3;
float _WallThreshold,_Cutoff;
float4 TerrainGrassSample(float2 uv,float4 style,float3 normal,float3 instanceColor)
{
    int id=(int)style.x;float4 tint=id==0?_GrassTint1:id==1?_GrassTint2:id==2?_GrassTint3:id==3?_GrassTint4:id==4?_GrassTint5:id==5?_GrassTint6:id==6?_GrassTint7:id==7?_GrassTint8:id==8?_GrassTint9:id==9?_GrassTint10:id==10?_GrassTint11:id==11?_GrassTint12:id==12?_GrassTint13:id==13?_GrassTint14:_GrassTint15;
    float baseColor=id<4?_GrassBase0[id]:id<8?_GrassBase1[id-4]:id<12?_GrassBase2[id-8]:_GrassBase3[id-12];float enabled=id<4?_GrassEnabled0[id]:id<8?_GrassEnabled1[id-4]:id<12?_GrassEnabled2[id-8]:_GrassEnabled3[id-12];
    float threshold=_WallThreshold;if(style.y>.5&&threshold<=0)threshold-=1.5;
    clip(normal.y>threshold?1:-1);
    clip(id==0||enabled>.5||fmod(style.w,2)>.5?1:-1);
    int accent=TerrainAccentIndex(style);
    [branch] if(accent>=0)
    {
        float4 sprite=SAMPLE_TEXTURE2D_ARRAY(_AccentSprites,sampler_AccentSprites,uv,accent);clip(sprite.a-_Cutoff);
        return float4(instanceColor*lerp(float3(1,1,1),sprite.rgb,_AccentGeometry[accent].z),sprite.a);
    }
    float alpha=SAMPLE_TEXTURE2D_ARRAY(_GrassTextures,sampler_GrassTextures,uv,id).a;clip(alpha-_Cutoff);
    return float4(tint.rgb*(baseColor>.5?float3(1,1,1):instanceColor),alpha);
}
#endif
