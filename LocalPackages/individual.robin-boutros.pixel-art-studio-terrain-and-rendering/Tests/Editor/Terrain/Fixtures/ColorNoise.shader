Shader "Hidden/Terrain Authoring/Color Noise Checks"
{
    SubShader {Pass {
        Cull Off ZWrite Off ZTest Always
        HLSLPROGRAM
        #pragma target 3.5
        #pragma vertex Vertex
        #pragma fragment Fragment
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Runtime/Terrain/Shaders/TerrainColorNoise.hlsl"
        float4 _TestSourceOrigin,_TestChunkOffset;
        struct Input {float4 position:POSITION;};
        struct Output {float4 position:SV_POSITION;float2 terrainPosition:TEXCOORD0;};
        Output Vertex(Input i)
        {
            Output o;o.position=i.position;o.terrainPosition=(i.position.xy*.5+.5)*4+_TestSourceOrigin.xy+_TestChunkOffset.xy;
            #if UNITY_UV_STARTS_AT_TOP
                o.position.y=-o.position.y;
            #endif
            return o;
        }
        float4 Fragment(Output i):SV_Target{return float4(TerrainColorVariation(float3(.2,.4,.6),i.terrainPosition),.37);}
        ENDHLSL
    }}
}
