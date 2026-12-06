Shader "Hidden/TerrainAuthoring/WaterResources"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        TEXTURE2D_X_FLOAT(_WaterDepthSource);
        TEXTURE2D(_WaterCoverage);
        float CopyVisibleDepth(Varyings input) : SV_Target
        {
            return SAMPLE_TEXTURE2D_X(_WaterDepthSource, sampler_PointClamp, input.texcoord).r;
        }
        float2 ResolveWaterDepth(Varyings input) : SV_Target
        {
            float2 scene = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, input.texcoord).rg;
            float2 water = SAMPLE_TEXTURE2D(_WaterCoverage, sampler_PointClamp, input.texcoord).rg;
            return water.y > .5 && water.x < scene.x ? float2(water.x, 0) : scene;
        }
        ENDHLSL
        Pass
        {
            Name "Copy actual visible opaque depth"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment CopyVisibleDepth
            ENDHLSL
        }
        Pass
        {
            Name "Resolve atmosphere visible depth"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment ResolveWaterDepth
            ENDHLSL
        }
    }
}
