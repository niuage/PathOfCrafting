#ifndef PIXEL_RAIN_SURFACES_INCLUDED
#define PIXEL_RAIN_SURFACES_INCLUDED

TEXTURE2D(_RainWaterCoverage);
// Strengths: ground / upper edges / water; minimum upward normal.
float4 _RainSurface;
// Sites per m² / ground radius / water radius / edge height in render pixels.
float4 _RainImpact;
// Stepped seconds / water coverage available / far clip / reserved.
float4 _RainClock;

float RainHash(float2 p)
{
    float3 q = frac(float3(p.xyx) * .1031);
    q += dot(q, q.yzx + 33.33);
    return frac((q.x + q.y) * q.z);
}

// The atmosphere texture stores linear eye distance, including alpha-tested
// foliage and visible water. Interpolation along this ray supports ortho and
// perspective cameras without interpreting eye distance as hardware depth.
float3 RainWorldAtEye(float2 uv, float eye)
{
    #if UNITY_REVERSED_Z
        float3 a = AtmosphereWorld(uv, 1), b = AtmosphereWorld(uv, 0);
    #else
        float3 a = AtmosphereWorld(uv, 0), b = AtmosphereWorld(uv, 1);
    #endif
    float za = -TransformWorldToView(a).z, zb = -TransformWorldToView(b).z;
    return a + (b - a) * ((eye - za) / max(zb - za, .0001));
}

float RainEye(float2 uv)
{
    return SAMPLE_TEXTURE2D_LOD(_AtmosphereDepth, sampler_PointClamp, uv, 0).r;
}

float3 RainSurfaceNormal(float2 uv, float eye, float3 world)
{
    float2 texel = _BlitTexture_TexelSize.xy;
    if (any(uv < texel * 2) || any(uv > 1 - texel * 2)) return 0;
    float l = RainEye(uv - float2(texel.x, 0)), r = RainEye(uv + float2(texel.x, 0));
    float d = RainEye(uv - float2(0, texel.y)), u = RainEye(uv + float2(0, texel.y));
    float ll = RainEye(uv - float2(texel.x * 2, 0)), rr = RainEye(uv + float2(texel.x * 2, 0));
    float dd = RainEye(uv - float2(0, texel.y * 2)), uu = RainEye(uv + float2(0, texel.y * 2));
    // Extrapolate each side's depth slope back to this pixel. Merely choosing
    // the nearest neighbor misclassifies the front rim of a tilted prop as flat.
    float el = abs(2 * l - ll - eye), er = abs(2 * r - rr - eye);
    float ed = abs(2 * d - dd - eye), eu = abs(2 * u - uu - eye);
    if (max(min(el, er), min(ed, eu)) > max(.01, eye * .0005)) return 0;
    float3 dx = el < er
        ? world - RainWorldAtEye(uv - float2(texel.x, 0), l)
        : RainWorldAtEye(uv + float2(texel.x, 0), r) - world;
    float3 dy = ed < eu
        ? world - RainWorldAtEye(uv - float2(0, texel.y), d)
        : RainWorldAtEye(uv + float2(0, texel.y), u) - world;
    float3 n = cross(dx, dy);
    n *= rsqrt(max(dot(n, n), 1e-12));
    float3 towardCamera = RainWorldAtEye(uv, 0) - world;
    return dot(n, towardCamera) < 0 ? -n : n;
}

// Random impacts on a fixed world lattice. Event positions change only at the
// birth of a new impact; no screen coordinates or camera history enter the hash.
float RainImpactPattern(float2 world, float clock, float density, float radius, float water, float footprint)
{
    float grid = sqrt(max(density, .01));
    float2 cell = floor(world * grid);
    float result = 0;
    // Neighboring cells keep expanding rings intact across lattice boundaries.
    [unroll] for (int y = -1; y <= 1; y++)
    [unroll] for (int x = -1; x <= 1; x++)
    {
        float2 site = cell + float2(x, y);
        float seed = RainHash(site);
        float eventTime = clock * lerp(1.1, 1.8, seed) + seed * 17;
        float cycle = floor(eventTime), age = frac(eventTime) / lerp(.38, .85, water);
        if (age >= 1) continue;
        float2 event = site + cycle * float2(13.7, 29.3);
        float2 center = (site + .15 + .7 * float2(RainHash(event + 7), RainHash(event + 31))) / grid;
        float2 delta = world - center;
        float distance = length(delta);
        float alive = step(RainHash(event + 67), lerp(.15, 1, _AtmoRainSettings.y));
        float expansion = radius * lerp(.08, 1, saturate(age));
        float width = max(radius * .075, footprint * .65);
        float ring = 1 - smoothstep(width * .35, width * 1.35, abs(distance - expansion));
        // Ground crowns break into short lobes; water receives a full ring with
        // a weaker second wave behind it, rather than stationary noise speckles.
        float lobes = step(.05, sin(atan2(delta.y, delta.x) * 5 + seed * 20));
        float secondary = 1 - smoothstep(width * .35, width * 1.35, abs(distance - expansion * .58));
        float shape = lerp(ring * lobes, max(ring, secondary * .35), water);
        float fade = (1 - smoothstep(.45, 1, age)) * smoothstep(0, .08, age);
        result = max(result, shape * fade * alive);
    }
    return result;
}

float RainUpperEdgeSpatter(float2 uv, float eye)
{
    float result = 0;
    float2 up = float2(0, _BlitTexture_TexelSize.y);
    // Blit's normalized coordinates already account for the render-target
    // orientation. Applying a second platform/projection flip selects bottoms.
    [unroll] for (int i = 1; i <= 6; i++)
    {
        if (i > _RainImpact.w) break;
        float2 anchorUV = uv - up * i;
        if (any(anchorUV < _BlitTexture_TexelSize.xy) || any(anchorUV > 1 - _BlitTexture_TexelSize.xy)) continue;
        float2 receiver = SAMPLE_TEXTURE2D_LOD(_AtmosphereDepth, sampler_PointClamp, anchorUV, 0).rg;
        // Forward-only grass still occludes droplets, but its dense blade tips
        // are not the object/foliage silhouettes that emit airborne spatter.
        if (receiver.y < -.5) continue;
        float hit = receiver.x, above = RainEye(anchorUV + up);
        // Only the upper boundary of a nearer object can emit spatter. An
        // undirected depth edge would also illuminate its sides and underside.
        float below = RainEye(anchorUV - up);
        float gap = max(max(.08, hit * .005), abs(hit - below) * 3 + .05);
        if (hit >= _RainClock.z * .999 || above < hit + gap || eye < hit + gap) continue;
        if (_RainClock.y > .5)
        {
            float2 water = SAMPLE_TEXTURE2D_LOD(_RainWaterCoverage, sampler_PointClamp, anchorUV, 0).rg;
            if (water.y > .001 && water.x <= hit + .025) continue;
        }
        float3 world = RainWorldAtEye(anchorUV, hit);
        float2 site = floor(world.xz * 8);
        float seed = RainHash(site);
        float event = _RainClock.x * 2.8 + seed * 19;
        float cycle = floor(event);
        float chance = step(RainHash(site + cycle * 17 + 43), .55 * _AtmoRainSettings.y);
        if (chance == 0) continue;

        // Keep every column in an impact band. Fine world-space seeds stagger
        // neighboring pixels instead of thinning each band to a single emitter.
        float2 column = floor(world.xz * 64) + cycle * float2(11, 23);
        float delay = RainHash(column + 7) * .12;
        float lifetime = lerp(.42, .55, RainHash(column + 31));
        float age = (frac(event) - delay) / lifetime;
        if (age < 0 || age >= 1) continue;
        float peak = max(1, _RainImpact.w - step(.7, RainHash(column + 59)));
        float height = 1 + floor(4 * age * (1 - age) * (peak - .001));
        float fade = 1 - smoothstep(.7, 1, age);
        result = max(result, step(abs(i - height), .1) * fade);
    }
    return result;
}

float2 RainSurfaceAmounts(float2 uv)
{
    if (max(_RainSurface.x, max(_RainSurface.y, _RainSurface.z)) <= 0) return 0;
    float eye = RainEye(uv);
    float ground = 0, ripple = 0;
    if (eye > 0 && eye < _RainClock.z * .999)
    {
        float3 world = RainWorldAtEye(uv, eye);
        float2 coverage = _RainClock.y > .5 ? SAMPLE_TEXTURE2D_LOD(_RainWaterCoverage, sampler_PointClamp, uv, 0).rg : 0;
        float water = coverage.y > .001 && coverage.x <= eye + .025 ? 1 : 0;
        float3 n = RainSurfaceNormal(uv, eye, world);
        float upward = smoothstep(_RainSurface.w - .08, _RainSurface.w, n.y);
        // Estimate a world pixel footprint independently of surface derivatives,
        // which are discontinuous around props and alpha-tested foliage.
        float footprint = length(RainWorldAtEye(uv + float2(_BlitTexture_TexelSize.x, 0), eye) - world);
        if (water > .5 && _RainSurface.z > 0)
            ripple = RainImpactPattern(world.xz, _RainClock.x * .65, _RainImpact.x, _RainImpact.z, 1, footprint) * _RainSurface.z;
        else if (water < .5 && _RainSurface.x > 0 && upward > 0)
            ground = RainImpactPattern(world.xz, _RainClock.x, _RainImpact.x, _RainImpact.y, 0, footprint) * upward * _RainSurface.x;
    }
    if (_RainSurface.y > 0) ground = max(ground, RainUpperEdgeSpatter(uv, eye) * _RainSurface.y);
    return saturate(float2(ground, ripple) * _AtmoRainSettings.y);
}
#endif
