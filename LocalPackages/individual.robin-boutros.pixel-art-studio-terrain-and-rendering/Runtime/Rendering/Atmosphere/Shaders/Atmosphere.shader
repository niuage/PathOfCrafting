Shader "Hidden/PixelDemo/Atmosphere"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
        TEXTURE2D(_AtmosphereLeaves);
        TEXTURE2D(_AtmosphereDepth);
        TEXTURE2D_X_FLOAT(_AtmosphereActualDepth);
        float _AtmosphereActualCoverage;
        TEXTURE2D(_AtmoRainTexture); SAMPLER(sampler_AtmoRainTexture);
        float4 _AtmoRainSettings, _AtmoNightSettings;
        float4 _AtmoNightGrain; // Grain cell size in rendered pixels.
        float4 _AtmoRainStreaks; // Speed multiplier / direction radians / size multiplier.
        float4 _AtmoRainTexture_TexelSize;
        float2 _AtmoRainCameraOffset;
        TEXTURE2D(_SheetPatternTexture); SAMPLER(sampler_SheetPatternTexture);
        TEXTURE2D(_SheetMask);
        float4 _SheetPlane, _SheetBoundsMin, _SheetBoundsMax, _SheetSettings, _SheetFade, _SheetRange;
        float4 _SheetLightRight, _SheetLightUp, _SheetPattern, _SheetMotion, _SheetColor;
        float _SheetPreview;
        float3 AtmosphereWorld(float2 uv, float depth)
        {
            #if !UNITY_REVERSED_Z
                depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
            #endif
            return ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
        }
        float AtmosphereEyeDepth(float2 uv, float raw)
        {
            // Detect an untouched depth buffer before inverse projection. Scene
            // view's long clip range makes reconstructed sky distance imprecise,
            // so comparing that distance with farClip can invent rain receivers.
            // Match the no-hit value used to clear the foliage distance texture.
            #if UNITY_REVERSED_Z
                if (raw <= 0) return 1e20;
            #else
                if (raw >= 1) return 1e20;
            #endif
            return -TransformWorldToView(AtmosphereWorld(uv, raw)).z;
        }
        float2 ResolveDepth(Varyings input) : SV_Target
        {
            float raw = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, input.texcoord).r;
            float scene = AtmosphereEyeDepth(input.texcoord, raw);
            float leaf = SAMPLE_TEXTURE2D(_AtmosphereLeaves, sampler_PointClamp, input.texcoord).r;
            float actual = scene;
            if (_AtmosphereActualCoverage > .5)
            {
                float actualRaw = SAMPLE_TEXTURE2D_X(_AtmosphereActualDepth, sampler_PointClamp, input.texcoord).r;
                actual = AtmosphereEyeDepth(input.texcoord, actualRaw);
            }
            float visible = min(actual, leaf);
            // Actual depth includes forward-only grass. It occludes atmosphere and
            // water, but grass intentionally does not participate in outlines.
            // Only visible leaf cards mask hidden outline geometry; letting grass
            // set this channel erases object silhouettes wherever they meet terrain.
            float visibleLeaf = leaf < scene - .002 && leaf <= actual + .002 ? 1 : 0;
            // Signed coverage: +1 marks visible leaves for outlines; -1 marks
            // forward-only occluders such as grass. Keep their visible distance
            // for rain occlusion without treating every blade as a spatter edge.
            float coverage = actual < min(scene, leaf) - .002 ? -1 : visibleLeaf;
            return float2(min(scene, visible), coverage);
        }
        #include "RainSurfaces.hlsl"
        half4 PixelRain(Varyings input) : SV_Target
        {
            half4 color = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, input.texcoord);
            // Apply compensation before pixel snapping so streaks follow the scene during a pan.
            float2 pixel = floor(input.texcoord * _BlitTexture_TexelSize.zw + _AtmoRainCameraOffset);
            float tick = _AtmoRainSettings.x * _AtmoRainStreaks.x;
            float sine, cosine;
            sincos(_AtmoRainStreaks.y, sine, cosine);
            float2 velocity = float2(2*cosine - 7*sine, 2*sine + 7*cosine);
            float scale = max(.25, _AtmoRainStreaks.z);
            // Scale the pattern and its UV motion together so size does not change fall speed.
            // Sample at native pixel size. Length and brightness variation live in
            // the mask, without a second full-screen pattern adding more strands.
            float streak = SAMPLE_TEXTURE2D(_AtmoRainTexture, sampler_AtmoRainTexture,
                (floor(pixel/scale) + velocity*tick/scale)*_AtmoRainTexture_TexelSize.xy).a;
            float amount = saturate(streak*.46*_AtmoRainSettings.y * (1 - _AtmoRainSettings.w));
            float3 tint=lerp(float3(.75,.87,.95),float3(.36,.57,.71),_AtmoRainSettings.z);
            color.rgb=lerp(color.rgb,tint,amount);
            float2 impacts = RainSurfaceAmounts(input.texcoord);
            color.rgb = lerp(color.rgb, max(color.rgb, tint), impacts.x);
            // A pale crest and a restrained dark trough retain readability on
            // bright water without turning every ring into an emissive decal.
            color.rgb = lerp(color.rgb, max(color.rgb * .85, tint), impacts.y);
            return color;
        }
        float NightGrainHash(float2 pixel, float frame)
        {
            float3 p = frac(float3(pixel, frame) * float3(.1031, .1030, .0973));
            p += dot(p, p.yzx + 33.33);
            return frac((p.x + p.y) * p.z);
        }
        half4 NightFinish(Varyings input) : SV_Target
        {
            half4 color=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_PointClamp,input.texcoord);
            color.rgb*=lerp(float3(1,1,1),float3(.94,1.02,1.04),_AtmoNightSettings.x);
            if (_AtmoNightSettings.y > 0)
            {
                float2 pixel = floor(input.texcoord * _BlitTexture_TexelSize.zw / max(1, _AtmoNightGrain.x));
                // Two independent uniforms give centered triangular noise: many
                // gentle fluctuations and fewer extreme bright/dark speckles.
                float noise = NightGrainHash(pixel, _AtmoNightSettings.z)
                    + NightGrainHash(pixel + float2(19.19, 47.77), _AtmoNightSettings.z + 17) - 1;
                float luminance = dot(max(0, color.rgb), float3(.2126, .7152, .0722));
                float exposure = smoothstep(.001, .015, luminance) * (1 - smoothstep(.5, 1, luminance));
                // Monochrome relative contrast preserves RGB ratios and black.
                // No additive floor or negative-value clipping can lift shadows.
                color.rgb *= 1 + noise * saturate(_AtmoNightSettings.y) * saturate(_AtmoNightSettings.x) * exposure;
            }
            float2 edge = (input.texcoord - .5) * 2;
            float vignette = smoothstep(.2, 1.3, dot(edge, edge));
            color.rgb *= 1 - saturate(_AtmoNightSettings.w) * saturate(_AtmoNightSettings.x) * vignette;
            return color;
        }
        struct SheetVaryings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
            nointerpolation float plane : TEXCOORD1;
        };
        SheetVaryings SheetVertex(uint vertexID : SV_VertexID, uint instanceID : SV_InstanceID)
        {
            uint corner = vertexID < 3 ? vertexID : vertexID == 3 ? 0 : vertexID == 4 ? 2 : 3;
            float2 uv = float2(corner == 1 || corner == 2 ? 1 : 0, corner >= 2 ? 1 : 0);
            SheetVaryings output;
            output.positionCS = float4(uv * 2 - 1, UNITY_NEAR_CLIP_VALUE, 1);
            #if UNITY_UV_STARTS_AT_TOP
                uv.y = 1 - uv.y;
            #endif
            output.uv = uv;
            output.plane = _SheetPlane.w + (instanceID + .5 - _SheetSettings.x * .5) * _SheetSettings.y;
            return output;
        }
        half4 ProjectedSheet(SheetVaryings input) : SV_Target
        {
            #if UNITY_REVERSED_Z
                float3 start = AtmosphereWorld(input.uv, 1);
                float3 end = AtmosphereWorld(input.uv, 0);
            #else
                float3 start = AtmosphereWorld(input.uv, 0);
                float3 end = AtmosphereWorld(input.uv, 1);
            #endif
            float3 direction = normalize(end - start);
            float facing = dot(_SheetPlane.xyz, direction);
            clip(facing - .0001);
            // One analytic projection per quad/pixel.
            float t = (input.plane - dot(_SheetPlane.xyz, start)) / max(facing, .0001);
            clip(t);
            float3 world = start + direction * t;
            float3 edge = min(world - _SheetBoundsMin.xyz, _SheetBoundsMax.xyz - world);
            clip(min(edge.x, min(edge.y, edge.z)));
            float sceneDepth = SAMPLE_TEXTURE2D(_AtmosphereDepth, sampler_PointClamp, input.uv).r;
            float eye = -TransformWorldToView(world).z;
            clip(sceneDepth - eye);
            float attenuation = 0;
            #if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                int cascade = 0;
                #if defined(_MAIN_LIGHT_SHADOWS_CASCADE)
                    cascade = ComputeCascadeIndex(world);
                    clip(3.5 - cascade);
                #endif
                float4 coord = float4(mul(_MainLightWorldToShadow[cascade], float4(world,1)).xyz, 0);
                clip(min(min(coord.x, coord.y), min(1-coord.x, 1-coord.y)));
                if (BEYOND_SHADOW_FAR(coord)) discard;
                // One comparison sample, then a hard mask, independent of surface PCF softness.
                float shadow = SAMPLE_TEXTURE2D_SHADOW(_MainLightShadowmapTexture, sampler_LinearClampCompare, coord.xyz);
                attenuation = lerp(1, step(.5, shadow), _SheetFade.z) * (1 - GetMainLightShadowFade(world));
            #endif
            float opening = 1;
            if (_SheetPattern.w > .5)
            {
                // Coordinates perpendicular to the sun: the mask is constant along
                // its direction, so openings extrude into straight shafts on each sheet.
                float2 uv = float2(dot(world, _SheetLightRight.xyz), dot(world, _SheetLightUp.xyz)) * _SheetPattern.x + _SheetMotion.xy;
                float value = SAMPLE_TEXTURE2D_LOD(_SheetPatternTexture, sampler_SheetPatternTexture, uv, 0).r;
                opening = _SheetPattern.z > 0 ? smoothstep(_SheetPattern.y-_SheetPattern.z, _SheetPattern.y+_SheetPattern.z, value)
                    : step(_SheetPattern.y, value);
            }
            float fade = smoothstep(0, _SheetFade.x, min(edge.x, edge.z)) * smoothstep(0, _SheetFade.y, edge.y);
            if (_SheetSettings.w > 0) fade *= saturate((sceneDepth - eye) / _SheetSettings.w);
            if (_SheetRange.w > .5)
                fade *= 1 - smoothstep(_SheetRange.y - _SheetRange.z, _SheetRange.y, abs(input.plane - _SheetRange.x));
            float alpha = saturate(opening * attenuation * fade * _SheetSettings.z);
            return half4(alpha, 0, 0, alpha);
        }
        half4 CompositeSheets(Varyings input) : SV_Target
        {
            float mask = SAMPLE_TEXTURE2D(_SheetMask, sampler_PointClamp, input.texcoord).r;
            if (_SheetPreview > .5) return half4(mask.xxx, 1);
            half4 color = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, input.texcoord);
            color.rgb = lerp(color.rgb, max(color.rgb, saturate(_SheetColor.rgb)), min(mask, _SheetFade.w));
            return color;
        }
        ENDHLSL
        Pass
        {
            Name "Resolve foliage depth"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment ResolveDepth
            ENDHLSL
        }
        Pass
        {
            Name "Pixel rain overlay"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment PixelRain
            ENDHLSL
        }
        Pass
        {
            Name "Moonlit pixel finish"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment NightFinish
            ENDHLSL
        }
        Pass
        {
            Name "Instanced shadow-map projected sheets"
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex SheetVertex
            #pragma fragment ProjectedSheet
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            ENDHLSL
        }
        Pass
        {
            Name "Crisp sunbeam composite"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment CompositeSheets
            ENDHLSL
        }
    }
}
