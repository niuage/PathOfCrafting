#ifndef PIXEL_LEAF_RAIN_INCLUDED
#define PIXEL_LEAF_RAIN_INCLUDED
// Seconds / rain intensity times response strength / event rate / recovery time.
float4 _PixelLeafRain;

float LeafRainHash(float3 p)
{
    p = frac(p * .1031);
    p += dot(p, p.yzx + 33.33);
    return frac((p.x + p.y) * p.z);
}

float LeafRainOffset(float3 restCenterWS, float3 normalWS, float variation, float maximumDip)
{
    if (_PixelLeafRain.y <= 0 || maximumDip <= 0) return 0;
    // Use the baked canopy normal, never the camera-facing billboard normal.
    float exposure = smoothstep(.25, .85, normalWS.y);
    if (exposure <= 0) return 0;
    // Seed before wind displacement. Camera motion and the wind cannot reshuffle
    // which clusters are responding or restart their recovery.
    float seed = LeafRainHash(restCenterWS + variation * float3(17.3, 31.7, 11.9));
    float rate = max(.01, _PixelLeafRain.z) * lerp(.75, 1.25, seed);
    float eventTime = _PixelLeafRain.x * rate + seed * 19;
    float cycle = floor(eventTime);
    float duration = min(max(.01, _PixelLeafRain.w), .65 / rate);
    float age = frac(eventTime) / (rate * duration);
    if (age >= 1 || LeafRainHash(float3(seed * 71, cycle, 43)) >= saturate(_PixelLeafRain.y) * .85) return 0;
    // Bounded damped impulse: a fast downward dip, a much smaller upward
    // rebound, then zero displacement. At least 35% of each interval is quiet.
    float impulse = -1.8 * sin(age * 6.2831853) * exp(-3 * age);
    impulse *= 1 - smoothstep(.75, 1, age);
    // Strength above 1 amplifies movement without removing missed impacts or
    // quiet gaps. Cap matches AtmosphereRainSettings.MaximumLeafResponseStrength
    // and the displacement reserved by PixelTreeBounds.
    float amplitude = maximumDip * min(_PixelLeafRain.y, 5) * exposure * lerp(.65, 1, seed);
    return impulse * amplitude;
}
#endif
