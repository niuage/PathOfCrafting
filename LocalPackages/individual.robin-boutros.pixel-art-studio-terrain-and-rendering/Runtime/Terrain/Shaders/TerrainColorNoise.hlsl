#ifndef TERRAIN_AUTHORING_COLOR_NOISE_INCLUDED
#define TERRAIN_AUTHORING_COLOR_NOISE_INCLUDED
TEXTURE2D(_ColorNoiseTexture1);TEXTURE2D(_ColorNoiseTexture2);
float _ColorNoiseAffectWalls;
float4 _ColorNoiseParams1,_ColorNoiseParams2,_ColorNoiseGain1,_ColorNoiseGain2;
float4 _ColorNoiseOffset1,_ColorNoiseOffset2;
float ColorNoiseHash(float2 p){return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453);}
float ColorNoiseValue(float2 p)
{
    float2 i=floor(p),f=frac(p);f=f*f*(3-2*f);
    return lerp(lerp(ColorNoiseHash(i),ColorNoiseHash(i+float2(1,0)),f.x),lerp(ColorNoiseHash(i+float2(0,1)),ColorNoiseHash(i+1),f.x),f.y);
}
float ColorNoiseBuiltin(float2 uv)
{return (ColorNoiseValue(uv)+.5*ColorNoiseValue(uv*2.03+17.1)+.25*ColorNoiseValue(uv*4.07+43.7))/1.75;}
float ColorNoiseMask(float noise,float threshold,float softness)
{
    if(softness<=0)return noise>threshold?1:0;
    return smoothstep(threshold-softness*.5,threshold+softness*.5,noise);
}
float3 TerrainColorVariation(float3 color,float2 terrainPosition)
{
    if(_ColorNoiseParams1.w<=0&&_ColorNoiseParams2.w<=0)return color;
    float3 gain=1;
    if(_ColorNoiseParams1.w>0)
    {
        float2 uv=terrainPosition*_ColorNoiseParams1.x+_ColorNoiseOffset1.xy;
        float noise=_ColorNoiseGain1.w>.5?SAMPLE_TEXTURE2D_LOD(_ColorNoiseTexture1,sampler_LinearRepeat,uv,0).r:ColorNoiseBuiltin(uv);
        gain*=lerp(1,_ColorNoiseGain1.rgb,ColorNoiseMask(noise,_ColorNoiseParams1.y,_ColorNoiseParams1.z)*_ColorNoiseParams1.w);
    }
    if(_ColorNoiseParams2.w>0)
    {
        float2 uv=terrainPosition*_ColorNoiseParams2.x+_ColorNoiseOffset2.xy;
        float noise=_ColorNoiseGain2.w>.5?SAMPLE_TEXTURE2D_LOD(_ColorNoiseTexture2,sampler_LinearRepeat,uv,0).r:ColorNoiseBuiltin(uv);
        gain*=lerp(1,_ColorNoiseGain2.rgb,ColorNoiseMask(noise,_ColorNoiseParams2.y,_ColorNoiseParams2.z)*_ColorNoiseParams2.w);
    }
    // Albedo stays in the same 0..1 range as exported RGBA32 atlases.
    return saturate(color*gain);
}
#endif
