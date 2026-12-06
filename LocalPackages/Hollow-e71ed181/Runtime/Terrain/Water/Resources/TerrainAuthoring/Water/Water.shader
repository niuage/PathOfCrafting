Shader "TerrainAuthoring/Water"
{
    Properties
    {
        _ShallowColor("Shallow", Color) = (.22,.64,.67,1)
        _DeepColor("Deep", Color) = (.06,.26,.38,1)
        _WaterShadowColor("Shadow", Color) = (.32,.44,.57,1)
        _FoamColor("Foam", Color) = (.83,.94,.88,1)
        _ReflectionTint("Reflection fallback", Color) = (.47,.65,.70,1)
        _WaterDepth("Depth, bands, opacity, shore width", Vector) = (3,4,.76,.16)
        _WaterPattern("Density, length, scale, speed", Vector) = (.08,.52,1.2,.12)
        _WaterGlintStyle("Length variation, animation, permanent fraction, length speed", Vector) = (0,0,0,0.12)
        _WaterSurface("Refraction, reflection, contact width, fps", Vector) = (.008,.26,.1,8)
        _WaterDistortion("Ripple scale, speed, reflection distortion", Vector) = (.65,.18,.008,0)
        _WaterFoamMotion("Foam motion, scale, speed, max contact distance", Vector) = (.4,1.5,.2,.5)
        _WaterWaves("Wave strength, length, speed", Vector) = (.08,3,.35,0)
        _WaterWaveDirection("Wave direction XZ", Vector) = (.9063078,.4226183,0,0)
        _WaterLight("Bands, shadow, ambient, clouds", Vector) = (3,.65,.25,1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-50" "RenderType"="Transparent" }
        Pass
        {
            Name "Water surface"
            // Explicit feature routing prevents normal transparent and custom water double drawing.
            Tags { "LightMode"="TerrainWaterForward" }
            Cull Off ZWrite On ZTest LEqual
            Blend 0 One Zero
            Blend 1 One Zero
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex WaterVertex
            #pragma fragment WaterFragment
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "../../../../Shaders/TerrainLighting.hlsl"
            #include "WaterSurface.hlsl"
            TEXTURE2D_X(_WaterSceneColor);
            TEXTURE2D_X_FLOAT(_WaterOpaqueDepth);
            TEXTURE2D_X_FLOAT(_WaterFoamDepth);
            TEXTURE2D_X_FLOAT(_WaterFoamBackDepth);
            TEXTURE2D(_WaterReflectionTexture);
            CBUFFER_START(UnityPerMaterial)
                float4 _ShallowColor, _DeepColor, _WaterShadowColor, _FoamColor, _ReflectionTint;
                float4 _WaterDepth, _WaterPattern, _WaterSurface, _WaterLight, _WaterGlintStyle, _WaterDistortion;
                float4 _WaterFoamMotion, _WaterWaves, _WaterWaveDirection;
            CBUFFER_END
            float4x4 _WaterReflectionVP;
            float4 _WaterInputState; // opaque color/depth available, reflection available, capture uv flip, solid foam depth available
            float4 _WaterCameraClock;
            float4 _WaterPixelGrid;
            // Search only inside the requested horizontal width. A depth slope
            // is not evidence of a shore: each hit must occlude the water plane
            // and reconstruct above its level. Submerged ledges cannot seed foam.
            float WaterSceneFoam(float3 world, float radius)
            {
                if (radius <= 0 || _WaterInputState.w < .5) return 0;
                const float2 directions[8] = {
                    float2(1,0), float2(-1,0), float2(0,1), float2(0,-1),
                    float2(.70710678,.70710678), float2(-.70710678,.70710678),
                    float2(.70710678,-.70710678), float2(-.70710678,-.70710678)
                };
                [unroll] for (int i = 0; i < 8; i++)
                {
                    float3 probe = world + float3(directions[i].x, 0, directions[i].y) * radius;
                    float4 clip = TransformWorldToHClip(probe);
                    float2 sampleUV = ComputeNormalizedDeviceCoordinates(probe, UNITY_MATRIX_VP);
                    // Clamping off-screen probes would turn the screen border
                    // into a false shore. Sky is never a foam source either.
                    if (clip.w <= 0 || any(sampleUV <= 0) || any(sampleUV >= 1)) continue;
                    float raw = SAMPLE_TEXTURE2D_X_LOD(_WaterFoamDepth, sampler_PointClamp, sampleUV, 0).r;
                    if (!WaterHasDepth(raw)) continue;
                    float3 land = WaterWorld(sampleUV, raw);
                    if (land.y <= world.y + .001) continue;
                    float backRaw = SAMPLE_TEXTURE2D_X_LOD(_WaterFoamBackDepth, sampler_PointClamp, sampleUV, 0).r;
                    if (WaterHasDepth(backRaw))
                    {
                        float3 back = WaterWorld(sampleUV, backRaw);
                        // Compare along the probe's view ray, supporting both
                        // perspective and orthographic cameras. A solid that
                        // ends before the probe is wholly above the water here.
                        if (-TransformWorldToView(back).z < -TransformWorldToView(probe).z) continue;
                    }
                    return 1;
                }
                return 0;
            }
            struct Attributes { float4 positionOS : POSITION; };
            struct WaterVaryings { float4 positionCS : SV_POSITION; float3 world : TEXCOORD0; };
            WaterVaryings WaterVertex(Attributes input)
            {
                WaterVaryings output;
                output.world = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.world);
                return output;
            }
            struct WaterOutput { half4 color : SV_Target0; float2 coverage : SV_Target1; };
            WaterOutput WaterFragment(WaterVaryings input)
            {
                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                float eye = -TransformWorldToView(input.world).z;
                float thickness = _WaterDepth.x;
                float sceneBed = _WaterDepth.x;
                float contact = 0;
                float hasFoamBed = 0;
                float foamWidth = WaterFoamWidth(input.world.xz, _WaterCameraClock.x, _WaterFoamMotion, _WaterSurface.w);
                float2 waveSlope = WaterWaveSlope(input.world.xz, _WaterCameraClock.x, _WaterWaves, _WaterWaveDirection.xy, _WaterSurface.w);
                float2 waveFootprint = fwidth(input.world.xz * (1.37 / max(.1, _WaterWaves.y)));
                waveSlope *= saturate(2 - max(waveFootprint.x, waveFootprint.y));
                float3 normal = normalize(float3(-waveSlope.x, 1, -waveSlope.y));
                float2 refractedUV = uv;
                float2 ripple = 0;
                if (_WaterSurface.x > 0 || _WaterDistortion.z > 0)
                {
                    ripple = WaterDistortion(input.world.xz, _WaterCameraClock.x, _WaterDistortion.x, _WaterDistortion.y, _WaterSurface.w);
                    // Add broad wave normals to the finer procedural ripples. Each
                    // optical strength still independently controls its own effect.
                    float3 viewSlope = TransformWorldToViewDir(float3(waveSlope.x, 0, waveSlope.y), false);
                    ripple += viewSlope.xy * 4;
                    // UV strength is measured relative to image height, so wide
                    // cameras don't stretch horizontal ripples.
                    ripple.x *= _ScaledScreenParams.y / max(1, _ScaledScreenParams.x);
                    // Suppress unresolved noise at a distance to avoid shimmer.
                    float2 footprint = fwidth(input.world.xz * _WaterDistortion.x * 1.93);
                    ripple *= saturate(2 - max(footprint.x, footprint.y));
                }
                if (_WaterInputState.x > .5)
                {
                    float raw = SAMPLE_TEXTURE2D_X(_WaterOpaqueDepth, sampler_PointClamp, uv).r;
                    if (WaterHasDepth(raw))
                    {
                        float3 sceneWorld = WaterWorld(uv, raw);
                        thickness = max(0, distance(sceneWorld, input.world));
                        sceneBed = input.world.y - sceneWorld.y;
                    }
                    float2 candidate = clamp(uv + ripple * _WaterSurface.x * saturate(thickness), .001, .999);
                    float candidateRaw = SAMPLE_TEXTURE2D_X(_WaterOpaqueDepth, sampler_PointClamp, candidate).r;
                    float3 candidateWorld = WaterWorld(candidate, candidateRaw);
                    float candidateEye = -TransformWorldToView(candidateWorld).z;
                    // Never pull foreground foliage/props under the surface through distortion.
                    if (!WaterHasDepth(candidateRaw) || candidateEye > eye + .01) refractedUV = candidate;
                }
                if (_WaterInputState.w > .5)
                {
                    float raw = SAMPLE_TEXTURE2D_X(_WaterFoamDepth, sampler_PointClamp, uv).r;
                    if (WaterHasDepth(raw))
                    {
                        float3 solidWorld = WaterWorld(uv, raw);
                        hasFoamBed = step(eye, -TransformWorldToView(solidWorld).z);
                        contact = (1 - step(_WaterSurface.z * foamWidth, distance(solidWorld, input.world))) * hasFoamBed;
                    }
                }
                // Authoring polygons and exported meshes share scene-depth shading.
                float bed = max(0, sceneBed);
                float amount = saturate(bed / max(.01, _WaterDepth.x));
                amount = floor(amount * (_WaterDepth.y - 1) + .5) / max(1, _WaterDepth.y - 1);
                float3 water = lerp(_ShallowColor.rgb, _DeepColor.rgb, amount);
                Light main = GetMainLight(TransformWorldToShadowCoord(input.world));
                float cloud = _WaterLight.w > .5 ? TerrainCloud(input.world) : 1;
                float lightBand = ceil(saturate(min(dot(main.direction, normal), cloud)) * _WaterLight.x) / max(1, _WaterLight.x);
                float lit = lightBand * lerp(1, main.shadowAttenuation, _WaterLight.y);
                float3 lighting = lerp(_WaterShadowColor.rgb, main.color, saturate(lit));
                lighting += SampleSH(float3(0,1,0)) * _WaterLight.z;
                water *= lighting;
                float3 background = _WaterInputState.x > .5 ? SAMPLE_TEXTURE2D_X(_WaterSceneColor, sampler_PointClamp, refractedUV).rgb : water;
                float3 color = lerp(background, water, _WaterDepth.z);
                float3 reflected = _ReflectionTint.rgb * max(lighting, .15);
                if (_WaterInputState.y > .5)
                {
                    float4 clip = mul(_WaterReflectionVP, float4(input.world, 1));
                    float2 reflectUV = clip.xy / max(.0001, clip.w) * .5 + .5;
                    if (_WaterInputState.z > .5) reflectUV.y = 1 - reflectUV.y;
                    reflectUV += ripple * _WaterDistortion.z;
                    if (clip.w > 0 && all(reflectUV > 0) && all(reflectUV < 1))
                        reflected = SAMPLE_TEXTURE2D(_WaterReflectionTexture, sampler_PointClamp, reflectUV).rgb * _ReflectionTint.rgb * 1.4;
                }
                float3 view = GetWorldSpaceNormalizeViewDir(input.world);
                float fresnel = .25 + .75 * pow(1 - saturate(dot(view, normal)), 3);
                color = lerp(color, reflected, _WaterSurface.y * fresnel);
                float contactRadius = contact > 0 ? _WaterFoamMotion.w : 0;
                float foam = hasFoamBed * WaterSceneFoam(input.world, max(_WaterDepth.w, contactRadius) * foamWidth);
                float glint = WaterGlint(input.world, uv, _WaterCameraClock.x, _WaterPattern, _WaterSurface.w, _WaterPixelGrid.xy, _WaterGlintStyle) * step(.001, lit);
                color = lerp(color, _FoamColor.rgb * max(lighting, .4), max(foam, glint));
                WaterOutput output;
                output.color = half4(color, 1);
                output.coverage = float2(eye, 1);
                return output;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
