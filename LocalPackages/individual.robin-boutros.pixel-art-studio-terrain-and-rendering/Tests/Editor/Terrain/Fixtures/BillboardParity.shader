Shader "Hidden/Terrain Authoring/Billboard Parity"
{
    SubShader { Pass {
        Cull Off ZWrite Off ZTest Always
        HLSLPROGRAM
        #pragma vertex Vertex
        #pragma fragment Fragment
        #include "../../Shaders/TerrainLighting.hlsl"
        #include "../../Shaders/TerrainBillboard.hlsl"
        float3 _CameraBack,_CameraRight,_Origin;float2 _Size;
        struct Input{float4 position:POSITION;float4 source:COLOR;};
        struct Output{float4 position:SV_POSITION;float3 world:TEXCOORD0;};
        Output Vertex(Input i){Output o;o.position=i.position;
        #if UNITY_UV_STARTS_AT_TOP
            o.position.y=-o.position.y;
        #endif
        o.world=TerrainBillboard(i.source.xyz,_Origin,_Size,_CameraBack,_CameraRight);return o;}
        float4 Fragment(Output i):SV_Target{return float4(i.world*.1+.5,1);}
        ENDHLSL
    }}
}
