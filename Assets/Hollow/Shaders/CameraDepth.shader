Shader "Hidden/Hollow/Camera depth blur and haze"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float4 _FocusSettings; // pivot depth, zoom-scaled range, softness, haze
            half3 _HazeTint;

            float EyeDepth(float2 uv)
            {
                float raw = SampleSceneDepth(uv);
                if (unity_OrthoParams.w > .5)
                    return LinearDepthToEyeDepth(raw);
                return LinearEyeDepth(raw, _ZBufferParams);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                half4 color = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, 0);
                float depth = EyeDepth(uv);
                // The sky and moon have no surface depth.
                if (depth >= _ProjectionParams.z * .9999)
                    return color;

                float offset = (depth - _FocusSettings.x) / _FocusSettings.y;
                float softness = max(smoothstep(.35, 1.10, -offset), smoothstep(.28, 1.0, offset))
                    * _FocusSettings.z;
                if (softness > .01)
                {
                    float2 radius = softness * .007 * float2(_ScaledScreenParams.y / _ScaledScreenParams.x, 1);
                    float2 dir = float2(.92, .392);
                    half3 sum = color.rgb;
                    float weights = 1;
                    [unroll] for (int k = 0; k < 12; ++k)
                    {
                        float2 tap = saturate(uv + radius * dir * sqrt((k + .5) / 12));
                        // Keep a nearer silhouette from bleeding across the background.
                        float w = smoothstep(-.30, -.03, (EyeDepth(tap) - depth) / _FocusSettings.y);
                        sum += w * SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, tap, 0).rgb;
                        weights += w;
                        dir = float2(-.73737 * dir.x - .67549 * dir.y, .67549 * dir.x - .73737 * dir.y);
                    }
                    color.rgb = lerp(color.rgb, sum / weights, softness);
                }
                color.rgb = lerp(color.rgb, _HazeTint, smoothstep(.45, 2.0, offset) * _FocusSettings.w);
                return color;
            }
            ENDHLSL
        }
    }
}
