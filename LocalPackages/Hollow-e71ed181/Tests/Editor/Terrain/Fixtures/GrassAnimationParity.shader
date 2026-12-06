Shader "Hidden/Terrain Authoring/Grass Animation Parity"
{
    SubShader { Pass {
        Cull Off ZWrite Off ZTest Always
        HLSLPROGRAM
        #pragma target 3.5
        #pragma vertex Vertex
        #pragma fragment Fragment
        #include "../../../../Runtime/Terrain/Shaders/TerrainLighting.hlsl"
        #include "../../../../Runtime/Terrain/Shaders/TerrainGrassAnimation.hlsl"
        struct Input{float4 position:POSITION;float4 source:COLOR;float4 root:TEXCOORD0;};
        struct Output{float4 position:SV_POSITION;float sway:TEXCOORD0;};
        Output Vertex(Input i){Output o;o.position=i.position;
        #if UNITY_UV_STARTS_AT_TOP
            o.position.y=-o.position.y;
        #endif
        o.sway=TerrainAnimateGrass(i.source.xyz,i.root.xyz,i.source.w,i.root.w).x-i.source.x;return o;}
        float4 Fragment(Output i):SV_Target{return float4(.5+i.sway,.5,.5,1);}
        ENDHLSL
    }}
}
