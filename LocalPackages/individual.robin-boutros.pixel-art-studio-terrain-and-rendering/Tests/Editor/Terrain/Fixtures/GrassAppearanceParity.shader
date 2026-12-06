Shader "Hidden/Terrain Authoring/Grass Appearance Parity"
{
    SubShader { Pass {
        Cull Off ZWrite Off ZTest Always
        HLSLPROGRAM
        #pragma target 3.5
        #pragma vertex Vertex
        #pragma fragment Fragment
        #include "../../../../Runtime/Terrain/Shaders/TerrainLighting.hlsl"
        #include "../../../../Runtime/Terrain/Shaders/TerrainGrassSurface.hlsl"
        struct Input{float4 position:POSITION;float4 data:COLOR;};
        struct Output{float4 position:SV_POSITION;float4 data:TEXCOORD0;};
        Output Vertex(Input i){Output o;o.position=i.position;
        #if UNITY_UV_STARTS_AT_TOP
            o.position.y=-o.position.y;
        #endif
        o.data=i.data;return o;}
        float4 Fragment(Output i):SV_Target{return float4(TerrainGrassSample(float2(.5,.5),float4(i.data.x,i.data.y,0,i.data.z),float3(0,i.data.w,0),float3(.4,.6,.8)).rgb,1);}
        ENDHLSL
    }}
}
