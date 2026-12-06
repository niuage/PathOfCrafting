Shader "Hidden/PixelDemo/Tests/Leaf lightning"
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
            #include "../../../Runtime/Rendering/Atmosphere/Shaders/PixelLeafLightning.hlsl"
            float4 _ProbeNormal, _ProbeLight, _ProbeBase;
            float _ProbeShadow, _ProbeResponse;
            float4 Probe(Varyings input) : SV_Target
            {
                return float4(LeafLightningColor(_ProbeBase.rgb, _ProbeNormal.xyz, _ProbeLight.xyz,
                    input.texcoord.x, _ProbeShadow, _ProbeResponse),1);
            }
            ENDHLSL
        }
    }
}
