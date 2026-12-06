Shader "Hidden/PixelDemo/Tests/Outline foliage coverage"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="AlphaTest" }
        Cull Off
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        struct Attributes { float3 positionOS : POSITION; };
        struct Varyings { float4 positionCS : SV_POSITION; float eye : TEXCOORD0; };
        Varyings Vertex(Attributes input)
        {
            Varyings output;
            float3 world = TransformObjectToWorld(input.positionOS);
            output.positionCS = TransformWorldToHClip(world);
            output.eye = -TransformWorldToView(world).z;
            return output;
        }
        half4 Forward(Varyings input) : SV_Target { return half4(0, 1, 0, 1); }
        float Depth(Varyings input) : SV_Target { return input.eye; }
        ENDHLSL
        Pass
        {
            Name "Forward" Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Forward
            ENDHLSL
        }
        Pass
        {
            Name "Foliage distance" Tags { "LightMode"="PixelFoliageDepth" }
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Depth
            ENDHLSL
        }
    }
}
