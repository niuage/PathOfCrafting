#ifndef TERRAIN_AUTHORING_GRASS_ANIMATION_INCLUDED
#define TERRAIN_AUTHORING_GRASS_ANIMATION_INCLUDED
TEXTURE2D(_WindTexture);SAMPLER(sampler_WindTexture);
float _AnimateGrass,_AnimationFps,_WindSpeed,_WindScale;float2 _WindDirection;
float3 TerrainAnimateGrass(float3 vertex,float3 root,float instanceIndex,float time)
{
    if(_AnimateGrass>.5&&vertex.y>0)
    {
        if(_AnimationFps>0)
        {
            float seed=dot(vertex.xz,float2(12.9898,78.233))+instanceIndex;
            float offset=frac(sin(seed)*43758.5453);
            float quantized=floor(time*_AnimationFps*offset)/_AnimationFps;
            vertex.x+=sin(quantized)*.2;
        }
        else
        {
            float2 uv=root.xy*_WindScale+time*_WindSpeed*_WindDirection;
            float value=SAMPLE_TEXTURE2D_LOD(_WindTexture,sampler_WindTexture,float2(uv.x,1-uv.y),0).r;
            vertex.x+=value*.2*saturate(vertex.y);
        }
    }
    return vertex;
}
#endif
