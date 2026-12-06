#ifndef TERRAIN_AUTHORING_LIGHTING_INCLUDED
#define TERRAIN_AUTHORING_LIGHTING_INCLUDED
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
TEXTURE2D(_CloudNoise); SAMPLER(sampler_CloudNoise);
float _CloudScale, _CloudWorldY, _CloudTime, _CloudContrast, _CloudThreshold, _CloudShadowMin, _CloudDivergeAngle, _CloudPower;
float4 _CloudDirection, _CloudLightDirection, _GlobalAmbientColor;
float2 TerrainRotate(float2 v,float degrees) {float a=radians(degrees);return float2(v.x*cos(a)-v.y*sin(a),v.x*sin(a)+v.y*cos(a));}
float TerrainCloud(float3 p)
{
    if(abs(_CloudLightDirection.y)<.05 || abs(_CloudScale)<.001)return 1;
    float3 hit=p+((_CloudWorldY-p.y)/_CloudLightDirection.y)*_CloudLightDirection.xyz;
    float2 dir=length(_CloudDirection.xy)>.001?normalize(_CloudDirection.xy):float2(1,0);
    float2 a=TerrainRotate(dir,_CloudDivergeAngle),b=TerrainRotate(dir,-_CloudDivergeAngle);
    float x=SAMPLE_TEXTURE2D(_CloudNoise,sampler_CloudNoise,hit.xz/_CloudScale+_CloudTime*a).r;
    float y=SAMPLE_TEXTURE2D(_CloudNoise,sampler_CloudNoise,hit.xz*.8/_CloudScale+_CloudTime*b*.89*1.047).r;
    float value=saturate(x*y+_CloudThreshold);
    return pow(max(0,clamp((value-.5)*_CloudContrast+.5+_CloudThreshold,_CloudShadowMin,1)),max(.001,_CloudPower));
}
float _ToonBands,_ToonBandSoftness,_ToonShadowIntensity,_ToonLightStrength,_ToonAmbientStrength,_UseCloudShadows;
float4 _ToonShadowColor;
float3 TerrainToon(float ndotl,float3 lightColor,float attenuation,float bands,float3 shadowColor,float intensity,float lightStrength)
{
    float stepped=ceil(saturate(ndotl)*bands)/bands;
    if(_ToonBandSoftness>0)
    {
        float cut=1/bands,threshold=floor(saturate(ndotl)/cut+.5)*cut;
        float halfWidth=.5*cut*_ToonBandSoftness;
        float low=max(0,threshold-halfWidth),high=min(1,threshold+halfWidth);
        float blend=high>low?smoothstep(low,high,ndotl):step(threshold,ndotl);
        stepped=saturate(lerp(threshold,min(threshold+cut,1),blend));
    }
    float toon=lerp(intensity,lightStrength,stepped)*attenuation;
    return lerp(shadowColor,lightColor,toon);
}
float3 TerrainLight(Light light,float3 normalWS,float cloud)
{
    float attenuation=light.shadowAttenuation*light.distanceAttenuation;
    // Match the original pixel shaders: clouds limit main-light exposure before
    // toon quantization. They do not dim local lights or environment ambient.
    return TerrainToon(min(dot(normalize(normalWS),light.direction),cloud),light.color,attenuation,max(1,_ToonBands),_ToonShadowColor.rgb,_ToonShadowIntensity,_ToonLightStrength);
}
half3 TerrainLit(half3 albedo,float3 positionWS,float3 normalWS,float3 cloudPositionWS,float ambientStrength)
{
    float cloud=_UseCloudShadows>.5?TerrainCloud(cloudPositionWS):1;
    float3 lighting=TerrainLight(GetMainLight(TransformWorldToShadowCoord(positionWS)),normalWS,cloud);
    #if defined(_ADDITIONAL_LIGHTS)
        uint count=GetAdditionalLightsCount();
        for(uint index=0;index<count;index++)lighting+=TerrainLight(GetAdditionalLight(index,positionWS),normalWS,1);
    #endif
    // The pixel pipeline adds ambient after direct-light shadows. Keep this
    // opt-in so palettes authored with the native lighting retain their look.
    if(ambientStrength>0)
        lighting+=(_GlobalAmbientColor.a>0?_GlobalAmbientColor.rgb:SampleSH(normalize(normalWS)))*ambientStrength;
    return albedo*lighting;
}
half3 TerrainLit(half3 albedo,float3 positionWS,float3 normalWS,float3 cloudPositionWS)
{
    return TerrainLit(albedo,positionWS,normalWS,cloudPositionWS,_ToonAmbientStrength);
}
half3 TerrainLit(half3 albedo,float3 positionWS,float3 normalWS)
{
    return TerrainLit(albedo,positionWS,normalWS,positionWS);
}
float _WallAmbientStrength;
half3 TerrainSurfaceLit(half3 albedo,float3 positionWS,float3 normalWS,bool isWall)
{
    float ambient=isWall?max(_ToonAmbientStrength,_WallAmbientStrength):_ToonAmbientStrength;
    return TerrainLit(albedo,positionWS,normalWS,positionWS,ambient);
}
#endif
