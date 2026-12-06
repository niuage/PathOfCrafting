Shader "Hidden/PixelDemo/Tests/Leaf rain"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Probe
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "../../../Runtime/Rendering/Atmosphere/Shaders/PixelLeafRain.hlsl"
            float4 _ProbeNormal;
            float _ProbeDip;
            float4 Probe(Varyings input) : SV_Target
            {
                float3 center = float3(input.texcoord.x * 9, input.texcoord.y * 5, input.texcoord.y * 7);
                float offset = LeafRainOffset(center, _ProbeNormal.xyz, frac(input.texcoord.x * 13), _ProbeDip);
                return float4(offset, 0, 0, 1);
            }
            ENDHLSL
        }
    }
}
