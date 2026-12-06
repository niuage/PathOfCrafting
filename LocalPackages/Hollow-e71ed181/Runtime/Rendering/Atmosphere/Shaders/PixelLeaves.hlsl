#ifndef PIXEL_DEMO_LEAVES_INCLUDED
#define PIXEL_DEMO_LEAVES_INCLUDED
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "PixelLeafRain.hlsl"
TEXTURE2D(_LeafTexture); SAMPLER(sampler_LeafTexture);
CBUFFER_START(UnityPerMaterial)
    half4 _BaseColor;
    float _Cutoff, _CardSize, _WindStrength, _WindSpeed, _RainBobbing;
    float _RotationVariation, _MirrorChance, _SizeVariation, _ColorVariation, _LightningResponse;
CBUFFER_END
struct LeafAttributes
{
    float3 center : POSITION;
    float3 normal : NORMAL;
    float2 uv : TEXCOORD0;
    float2 corner : TEXCOORD1;
    float4 color : COLOR;
};
struct LeafVaryings
{
    float4 positionCS : SV_POSITION;
    float2 uv : TEXCOORD0;
    float3 normalWS : TEXCOORD1;
    float3 positionWS : TEXCOORD2;
    float variation : TEXCOORD3;
};
// Derive separate channels from the existing baked seed, including old leaf meshes.
// This stays in object data so camera movement, wind and rain cannot reshuffle leaves.
float3 LeafVariationChannels(float seed)
{
    float3 p = frac(seed * float3(443.897, 441.423, 437.195));
    p += dot(p, p.yzx + 19.19);
    return frac((p.xxy + p.yzz) * p.zyx);
}
LeafVaryings LeafVertex(LeafAttributes input)
{
    LeafVaryings output;
    float3 centerWS = TransformObjectToWorld(input.center);
    float3 normalWS = TransformObjectToWorldNormal(input.normal);
    float scale = length(GetObjectToWorldMatrix()._m00_m10_m20);
    float rain = LeafRainOffset(centerWS, normalWS, input.color.r, _RainBobbing * scale);
    float wave = sin(_Time.y * _WindSpeed + centerWS.x * .65 + centerWS.z * .42);
    centerWS.xz += float2(1, .38) * wave * _WindStrength * saturate(input.center.y * .3) * scale;
    centerWS.y += rain;
    float3 variation = LeafVariationChannels(input.color.r);
    float size = _CardSize * (1 + (input.color.r * 2 - 1) * saturate(_SizeVariation)) * scale;
    float angle = radians((variation.y * 2 - 1) * clamp(_RotationVariation, 0, 180));
    float sine, cosine;
    sincos(angle, sine, cosine);
    float2 corner = float2(cosine * input.corner.x - sine * input.corner.y,
                          sine * input.corner.x + cosine * input.corner.y);
    output.positionWS = centerWS + (UNITY_MATRIX_V[0].xyz * corner.x + UNITY_MATRIX_V[1].xyz * corner.y) * size;
    output.positionCS = TransformWorldToHClip(output.positionWS);
    output.uv = input.uv; output.normalWS = normalWS;
    if (variation.z < saturate(_MirrorChance)) output.uv.x = 1 - output.uv.x;
    output.variation = variation.x;
    return output;
}
void LeafClip(float2 uv) { clip(SAMPLE_TEXTURE2D(_LeafTexture, sampler_LeafTexture, uv).a - _Cutoff); }
#endif
