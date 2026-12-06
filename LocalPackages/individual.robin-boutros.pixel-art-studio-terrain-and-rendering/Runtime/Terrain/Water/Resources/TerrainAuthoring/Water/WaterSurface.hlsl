#ifndef TERRAIN_AUTHORING_WATER_SURFACE_INCLUDED
#define TERRAIN_AUTHORING_WATER_SURFACE_INCLUDED
// Original procedural marks. No image or third-party shader dependency.
float WaterHash(float2 cell)
{
    uint2 u = asuint((int2)cell);
    uint h = u.x * 1597334677u ^ u.y * 3812015801u;
    h ^= h >> 16; h *= 2246822519u; h ^= h >> 13;
    return (h & 65535u) / 65535.0;
}
// Smooth two-channel value noise, analogous to the red/green channels of a
// distortion map. World coordinates keep adjacent water sections seamless.
float2 WaterNoise(float2 position)
{
    float2 cell = floor(position);
    float2 blend = frac(position);
    blend = blend * blend * (3 - 2 * blend);
    float2 a = float2(WaterHash(cell), WaterHash(cell + 47));
    float2 b = float2(WaterHash(cell + float2(1, 0)), WaterHash(cell + float2(1, 0) + 47));
    float2 c = float2(WaterHash(cell + float2(0, 1)), WaterHash(cell + float2(0, 1) + 47));
    float2 d = float2(WaterHash(cell + 1), WaterHash(cell + 48));
    return lerp(lerp(a, b, blend.x), lerp(c, d, blend.x), blend.y) * 2 - 1;
}
float2 WaterDistortion(float2 world, float time, float scale, float speed, float animationRate)
{
    if (animationRate > .01) time = floor(time * animationRate) / animationRate;
    float drift = time * max(0, speed);
    float2 first = WaterNoise((world + float2(.8, .6) * drift) * scale);
    float2 second = WaterNoise((world + float2(-.6, .8) * drift) * scale * 1.93 + 23.7);
    return first * .65 + second * .35;
}
float WaterFoamWidth(float2 world, float time, float4 motion, float animationRate)
{
    if (motion.x <= 0) return 1;
    if (animationRate > .01) time = floor(time * animationRate) / animationRate;
    float drift = time * max(0, motion.z);
    float2 noise = WaterNoise((world + float2(.8, .6) * drift) * motion.y);
    // Retract inside the maximum width, keeping a connected contact edge.
    return lerp(1, .3 + .7 * saturate(noise.x * .5 + .5), motion.x);
}
float2 WaterWaveSlope(float2 world, float time, float4 waves, float2 direction, float animationRate)
{
    if (waves.x <= 0) return 0;
    if (animationRate > .01) time = floor(time * animationRate) / animationRate;
    direction = dot(direction, direction) > .0001 ? normalize(direction) : float2(1, 0);
    float2 crossing = float2(direction.x * .6 - direction.y * .8, direction.x * .8 + direction.y * .6);
    float frequency = 6.2831853 / max(.1, waves.y);
    float phase = time * max(0, waves.z) * frequency;
    // Analytic normals work on both authoring polygons and exported meshes, without
    // tessellation or moving shoreline vertices away from the water level.
    return waves.x / 1.35 * (direction * cos(dot(world, direction) * frequency - phase)
        + .35 * crossing * cos(dot(world, crossing) * frequency * 1.37 - phase * .83 + 1.7));
}
float2 WaterGlintPattern(float2 cell, float time, float4 pattern, float animationRate, float4 style)
{
    if (animationRate > .01) time = floor(time * animationRate) / animationRate;
    float phase = frac(WaterHash(cell) + time * pattern.w);
    float visible = pattern.x > 0 && WaterHash(cell + 71) >= 1 - pattern.x ? 1 : 0;
    float permanent = style.z >= 1 || WaterHash(cell + 139) < style.z ? 1 : 0;
    float size = lerp(1, lerp(.25, 1, WaterHash(cell + 127)), style.x);
    float lengthPhase = frac(WaterHash(cell + 193) + time * max(0, style.w) * lerp(.7, 1.3, WaterHash(cell + 113)));
    float wave = 1 - abs(lengthPhase * 2 - 1);
    float animatedSize = lerp(1, lerp(.25, 1, wave), style.y);
    float pulse = max(permanent, step(.12, phase) * step(phase, .82));
    return float2(pattern.y * size * animatedSize, visible * pulse);
}
float WaterGlintPixels(float2 pixel, float2 center, float length, float height, float cellPixels)
{
    // Snap the rectangle itself, including its size. Thresholding a filtered
    // subpixel band would make it disappear again between camera pixel samples.
    float2 size = max(1, floor(float2(length, height) + .5));
    float2 start = floor(center) - floor(size * .5);
    float2 offset = floor(pixel) - start;
    return cellPixels >= 2 && all(offset >= 0) && all(offset < size) ? 1 : 0;
}
float WaterGlint(float3 world, float2 uv, float time, float4 pattern, float animationRate, float2 pixelGrid, float4 style)
{
    float2 cell = floor(world.xz * pattern.z);
    float2 mark = WaterGlintPattern(cell, time, pattern, animationRate, style);
    if (mark.y == 0) return 0;
    float3 centerWorld = float3((cell.x + .5) / pattern.z, world.y, (cell.y + .5) / pattern.z);
    // Project the world anchor into this camera's final pixel grid. Every
    // fragment in one final pixel therefore evaluates the same solid rectangle.
    float2 right = UNITY_MATRIX_V[0].xz;
    right = dot(right, right) > .0001 ? normalize(right) : float2(1, 0);
    float3 endWorld = centerWorld + float3(right.x, 0, right.y) / pattern.z;
    float2 center = ComputeNormalizedDeviceCoordinates(centerWorld, UNITY_MATRIX_VP) * pixelGrid;
    float2 end = ComputeNormalizedDeviceCoordinates(endWorld, UNITY_MATRIX_VP) * pixelGrid;
    float cellPixels = abs(end.x - center.x);
    return mark.y * WaterGlintPixels(uv * pixelGrid, center, mark.x * cellPixels, 1, cellPixels);
}
float3 WaterWorld(float2 uv, float depth)
{
    #if !UNITY_REVERSED_Z
        depth = lerp(UNITY_NEAR_CLIP_VALUE, 1, depth);
    #endif
    return ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
}
bool WaterHasDepth(float raw)
{
    #if UNITY_REVERSED_Z
        return raw > .000001;
    #else
        return raw < .999999;
    #endif
}
#endif
