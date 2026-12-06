Shader "Hidden/Terrain Authoring/Lighting Parity"
{
    Properties {_ToonLightStrength("Lit strength",Float)=.3}
    SubShader { Pass {
        Cull Off ZWrite Off ZTest Always
        HLSLPROGRAM
        #pragma vertex Vertex
        #pragma fragment Fragment
        #include "../../Shaders/TerrainLighting.hlsl"
        struct Input {float4 position:POSITION;float4 color:COLOR;};
        struct Output {float4 position:SV_POSITION;float4 color:COLOR;};
        Output Vertex(Input i){Output o;o.position=i.position;
        #if UNITY_UV_STARTS_AT_TOP
            o.position.y=-o.position.y;
        #endif
        o.color=i.color;return o;}
        float4 Fragment(Output i):SV_Target{return float4(TerrainToon(i.color.r,float3(.8,.6,.4),i.color.g,i.color.a*10,float3(.1,.2,.3),i.color.b,_ToonLightStrength),1);}
        ENDHLSL
    }}
}
