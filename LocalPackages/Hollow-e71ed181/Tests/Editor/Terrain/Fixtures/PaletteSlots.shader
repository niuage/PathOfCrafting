Shader "Hidden/Terrain Authoring/Palette Slots"
{
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        HLSLINCLUDE
        #pragma target 3.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        float _TestSlot,_TestU;
        struct Input { float4 position:POSITION; };
        float4 Vertex(Input input):SV_POSITION { return input.position; }
        ENDHLSL
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "../../../../Runtime/Terrain/Shaders/TerrainSurface.hlsl"
            float4 Fragment():SV_Target { return TerrainTex((int)_TestSlot,float2(_TestU,.5)); }
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "../../../../Runtime/Terrain/Shaders/TerrainGrassSurface.hlsl"
            float4 Fragment():SV_Target { return TerrainGrassSample(float2(.5,.5),float4(_TestSlot,0,0,0),float3(0,1,0),1); }
            ENDHLSL
        }
    }
}
