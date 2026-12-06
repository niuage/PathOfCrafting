#ifndef PIXEL_OUTLINE_MATH_INCLUDED
#define PIXEL_OUTLINE_MATH_INCLUDED

float PixelSmoothstep(float low, float high, float value)
{
    // HLSL smoothstep divides by high-low; equal/reversed bounds mean a hard threshold.
    if (high <= low) return step(low, value);
    return smoothstep(low, high, value);
}

float PixelAngleThreshold(float facing, float cutoff, float depthCutoff, float scale)
{
    float adaptation = saturate((facing - cutoff) / max(1.0 - cutoff, 1e-5));
    return max(0.0, depthCutoff) * (adaptation * scale + 1.0);
}

float PixelDepthStep(float3 center, float3 neighbor, float3 normalVS)
{
    float3 delta = neighbor - center;
    // Remove the depth change predicted by the center surface's tangent plane.
    // Raw view-depth differences grow with distance on a perspective ground plane,
    // eventually turning every pixel into a silhouette (with stripes at the cutoff).
    if (abs(normalVS.z) < 1e-4) return delta.z;
    return dot(delta, normalVS) / normalVS.z;
}
#endif
