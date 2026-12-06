#ifndef PIXEL_LEAF_LIGHTNING_INCLUDED
#define PIXEL_LEAF_LIGHTNING_INCLUDED
// Envelope / highlight strength / facing threshold / per-cluster threshold variation.
float4 _PixelLightning;
float _PixelLightningLeafWrap;
float4 _PixelLightningLeafColor, _PixelLightningBaseColor, _PixelLightningBaseDirection;
// Shade alpha holds tone variation; bright alpha holds coverage.
float4 _PixelLightningLeafShade, _PixelLightningLeafMid;
float LeafLightningSeed(float variation)
{
    float3 p = frac(variation * float3(443.897, 441.423, 437.195));
    p += dot(p, p.yzx + 19.19);
    return frac((p.x + p.y) * p.z);
}

float LeafLightningFacing(float3 normal, float3 lightDirection)
{
    float facing = dot(normalize(normal), normalize(lightDirection));
    float wrap = saturate(_PixelLightningLeafWrap);
    return (facing + wrap) / (1 + wrap);
}

float LeafLightningMask(float facing, float variation, float shadow)
{
    float threshold = clamp(_PixelLightning.z + (variation * 2 - 1) * _PixelLightning.w, 0, .98);
    float band = smoothstep(threshold, threshold + .14, facing);
    band = floor(band * 2 + .5) * .5;
    float selected = step(LeafLightningSeed(variation), _PixelLightningLeafColor.a);
    return band * saturate(shadow) * selected;
}

float3 LeafLightningColor(float3 baseColor, float3 normal, float3 lightDirection, float variation, float shadow, float response)
{
    float facing = LeafLightningFacing(normal, lightDirection);
    float amount = saturate(_PixelLightning.x * _PixelLightning.y * response)
        * LeafLightningMask(facing, variation, shadow);
    // Use a separate stable seed for tone so coverage and facing thresholds
    // cannot select only one end of the palette. No time or camera input.
    float tone = lerp(saturate(facing), LeafLightningSeed(variation + 1.618034), saturate(_PixelLightningLeafShade.a));
    float3 tint = tone < 1.0/3.0 ? _PixelLightningLeafShade.rgb
        : tone < 2.0/3.0 ? _PixelLightningLeafMid.rgb : _PixelLightningLeafColor.rgb;
    // Apply the chosen color directly instead of clipping it against green.
    // Unselected and shadowed clusters retain their original canopy shading.
    return lerp(baseColor, tint, amount);
}
#endif
