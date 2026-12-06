Shader "Pixel Art/Volume Light"
{
    Properties
    {
        [Header(Surface Lighting)]
        [HDR] _LightColor("Light Color", Color) = (1, 0.65, 0.18, 1)
        _Intensity("Light Intensity", Range(0, 8)) = 1.5
        [Enum(Additive,1,ModulateScene,2)] _LightBlend("Light Blending", Float) = 1
        _LightSteps("Light Bands (0 = smooth)", Range(0, 16)) = 4
        _Falloff("Falloff", Range(0.25, 4)) = 1.5
        _NormalWrap("Normal Wrap", Range(0, 1)) = 0.15
        _OutlineBoost("Edge Highlight", Range(0, 2)) = 0.3
        [Header(Halo)]
        [Enum(Additive,1,Screen,4)] _HaloBlend("Halo Blending", Float) = 1
        _HaloIntensity("Halo Intensity", Range(0, 4)) = 0.65
        _HaloSize("Halo Radius / Light Radius", Range(0.001, 1)) = 0.13
        _HaloSteps("Halo Bands (0 = smooth)", Range(0, 16)) = 3
        _HaloFalloff("Halo Falloff", Range(0.25, 4)) = 1
        [Header(Screen Space Shadows)]
        [Toggle(_SCREEN_SHADOWS)] _ScreenShadows("Enable Depth Ray March", Float) = 0
        _ShadowSteps("Ray Samples", Range(4, 32)) = 12
        _ShadowBias("Surface Bias (world units)", Range(0.001, 0.2)) = 0.025
        _ShadowThickness("Occluder Thickness (world units)", Range(0.01, 2)) = 0.3
        [Header(Particles)]
        [Toggle(_PARTICLE_STREAMS)] _ParticleStreams("Particle Center + Size Streams", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" "DisableBatching"="True" }
        Cull Front ZWrite Off ZTest Always
        HLSLINCLUDE
        #pragma never_use_dxc
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareNormalsTexture.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ParticlesInstancing.hlsl"
        TEXTURE2D_X_FLOAT(_PixelLightVisibleDepth);
        TEXTURE2D_X(_PixelLightFoliageNormals);
        CBUFFER_START(UnityPerMaterial)
            half4 _LightColor;
            float _Intensity, _LightBlend, _LightSteps, _Falloff, _NormalWrap, _OutlineBoost;
            float _HaloIntensity, _HaloSize, _HaloSteps, _HaloFalloff, _HaloBlend;
            float _ScreenShadows, _ShadowSteps, _ShadowBias, _ShadowThickness, _ParticleStreams;
        CBUFFER_END
        struct Attributes
        {
            float4 positionOS : POSITION;
            half4 color : COLOR;
            // CPU mesh particles: Position, Color, Center, SizeX. No UV stream.
            float4 centerSize : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            nointerpolation float4 centerRadius : TEXCOORD0;
            nointerpolation half4 color : TEXCOORD1;
            UNITY_VERTEX_OUTPUT_STEREO
        };
        Varyings Vert(Attributes input)
        {
            UNITY_SETUP_INSTANCE_ID(input);
            Varyings output = (Varyings)0;
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
            output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
            float3 center = TransformObjectToWorld(float3(0,0,0));
            float radius = 0.5 * max(length(unity_ObjectToWorld._m00_m10_m20),
                max(length(unity_ObjectToWorld._m01_m11_m21), length(unity_ObjectToWorld._m02_m12_m22)));
            output.color = _LightColor;
            #if defined(UNITY_PARTICLE_INSTANCING_ENABLED)
                uint packed = unity_ParticleInstanceData[unity_InstanceID].color;
                half4 particleColor = half4(packed & 255, (packed >> 8) & 255, (packed >> 16) & 255, (packed >> 24) & 255) / 255.0h;
                output.color *= particleColor;
            #elif defined(_PARTICLE_STREAMS)
                // Unity supplies mesh particle positions and Center in world space.
                center = input.centerSize.xyz;
                radius = input.centerSize.w * 0.5;
                output.color *= input.color;
            #endif
            output.centerRadius = float4(center, max(radius, 1e-5));
            return output;
        }
        float Bands(float value, float count)
        {
            count = floor(count + 0.5);
            return count < 1 ? saturate(value) : floor(saturate(value) * count + 1e-5) / count;
        }
        float DeviceDepth(float depth)
        {
            #if !UNITY_REVERSED_Z
                depth = lerp(UNITY_NEAR_CLIP_VALUE, 1, depth);
            #endif
            return depth;
        }
        bool IsSky(float depth)
        {
            #if UNITY_REVERSED_Z
                return depth < 1e-6;
            #else
                return depth > 0.999999;
            #endif
        }
        float3 WorldAt(float2 uv, float depth) { return ComputeWorldSpacePosition(uv, DeviceDepth(depth), UNITY_MATRIX_I_VP); }
        float VisibleDepth(float2 uv)
        {
            return SAMPLE_TEXTURE2D_X_LOD(_PixelLightVisibleDepth, sampler_PointClamp, UnityStereoTransformScreenSpaceTex(uv), 0).r;
        }
        float4 FoliageReceiver(float2 uv)
        {
            return SAMPLE_TEXTURE2D_X_LOD(_PixelLightFoliageNormals, sampler_PointClamp, UnityStereoTransformScreenSpaceTex(uv), 0);
        }
        float3 ReceiverNormal(float2 uv)
        {
            float4 foliage = FoliageReceiver(uv);
            return foliage.a > .99 ? normalize(foliage.xyz * 2 - 1) : SampleSceneNormals(uv);
        }
        float Visibility(float3 surface, float3 normal, float3 center)
        {
            #if defined(_SCREEN_SHADOWS)
                float3 start = surface + normal * _ShadowBias;
                int steps = clamp((int)_ShadowSteps, 4, 32);
                [loop] for (int i = 1; i <= steps; i++)
                {
                    float3 p = lerp(start, center, (float)i / steps);
                    float4 clipPosition = TransformWorldToHClip(p);
                    if (clipPosition.w <= 0) break;
                    float2 uv = ComputeScreenPos(clipPosition).xy / clipPosition.w;
                    if (any(uv <= 0) || any(uv >= 1)) break;
                    // Explicit mip avoids undefined screen derivatives inside the
                    // divergent ray-march loop (the depth texture has only mip zero).
                    float depth = VisibleDepth(uv);
                    if (IsSky(depth)) continue;
                    float3 hit = WorldAt(uv, depth);
                    float behind = -TransformWorldToView(p).z + TransformWorldToView(hit).z;
                    if (behind > _ShadowBias && behind < _ShadowThickness) return 0;
                }
            #endif
            return 1;
        }
        half4 Surface(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            if (_Intensity <= 0 || input.color.a <= 0) discard;
            float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
            float actualDepth = VisibleDepth(uv);
            bool foliage = FoliageReceiver(uv).a > .99;
            float depth = foliage ? actualDepth : SampleSceneDepth(uv);
            if (IsSky(depth)) discard;
            float3 surface = WorldAt(uv, depth);
            if (!foliage && !IsSky(actualDepth))
            {
                float surfaceEye = -TransformWorldToView(surface).z;
                float visibleEye = -TransformWorldToView(WorldAt(uv, actualDepth)).z;
                // Unsupported forward-only shaders still occlude hidden receivers.
                if (surfaceEye - visibleEye > max(.001, surfaceEye * 1e-5)) discard;
            }
            float3 toLight = input.centerRadius.xyz - surface;
            float distanceToLight = length(toLight);
            float attenuation = saturate(1 - distanceToLight / input.centerRadius.w);
            if (attenuation <= 0) discard;
            float3 normal = ReceiverNormal(uv);
            float diffuse = saturate((dot(normal, toLight / max(distanceToLight, 1e-5)) + _NormalWrap) / (1 + _NormalWrap));
            float lighting = Bands(pow(attenuation, _Falloff) * diffuse, _LightSteps);
            if (lighting <= 0) discard;
            float edge = 0;
            if (_OutlineBoost > 0)
            {
                float2 texel = rcp(_ScaledScreenParams.xy);
                edge = max(1 - dot(normal, ReceiverNormal(uv + float2(texel.x, 0))),
                           1 - dot(normal, ReceiverNormal(uv + float2(0, texel.y))));
            }
            lighting *= Visibility(surface, normal, input.centerRadius.xyz);
            return half4(input.color.rgb * input.color.a * _Intensity * lighting * (1 + saturate(edge) * _OutlineBoost), 0);
        }
        half4 Halo(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            if (_HaloIntensity <= 0 || input.color.a <= 0) discard;
            float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
            float depth = VisibleDepth(uv);
            float3 nearPoint = ComputeWorldSpacePosition(uv, UNITY_NEAR_CLIP_VALUE, UNITY_MATRIX_I_VP);
            float3 farPoint = ComputeWorldSpacePosition(uv, UNITY_RAW_FAR_CLIP_VALUE, UNITY_MATRIX_I_VP);
            float3 ray = normalize(farPoint - nearPoint);
            float3 toCenter = input.centerRadius.xyz - nearPoint;
            float t = dot(toCenter, ray);
            float radius = input.centerRadius.w * _HaloSize;
            float perpendicular = length(toCenter - ray * t);
            if (perpendicular >= radius) discard;
            float halfChord = sqrt(max(0, radius * radius - perpendicular * perpendicular));
            float start = max(0, t - halfChord), end = t + halfChord;
            if (!IsSky(depth)) end = min(end, dot(WorldAt(uv, depth) - nearPoint, ray));
            float visible = saturate((end - start) / max(2 * halfChord, 1e-5));
            float halo = Bands(pow(saturate(1 - perpendicular / radius), _HaloFalloff), _HaloSteps) * visible;
            return half4(input.color.rgb * input.color.a * _HaloIntensity * halo, 0);
        }
        ENDHLSL
        Pass
        {
            Name "Surface" Tags { "LightMode"="PixelVolumeLight" }
            Blend [_LightBlend] One
            ColorMask RGB
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Surface
            #pragma multi_compile_instancing
            #pragma instancing_options procedural:ParticleInstancingSetup
            #pragma shader_feature_local _PARTICLE_STREAMS
            #pragma shader_feature_local_fragment _SCREEN_SHADOWS
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            ENDHLSL
        }
        Pass
        {
            Name "Halo" Tags { "LightMode"="PixelVolumeHalo" }
            Blend [_HaloBlend] One
            ColorMask RGB
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Halo
            #pragma multi_compile_instancing
            #pragma instancing_options procedural:ParticleInstancingSetup
            #pragma shader_feature_local _PARTICLE_STREAMS
            ENDHLSL
        }
    }
    FallBack Off
    CustomEditor "PixelWorld.Editor.PixelLightShaderGUI"
}
