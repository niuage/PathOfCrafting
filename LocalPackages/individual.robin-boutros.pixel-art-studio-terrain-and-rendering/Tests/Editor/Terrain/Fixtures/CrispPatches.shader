Shader "Hidden/Terrain Authoring/Crisp Patch Check"
{
    SubShader
    {
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Runtime/Terrain/Shaders/TerrainCrispPatches.hlsl"
            float2 _PackedSlots;float4 _PatchTest;
            struct Attributes {float4 position:POSITION;float2 uv:TEXCOORD0;};
            struct Varyings {float4 position:SV_POSITION;float2 uv:TEXCOORD0;};
            Varyings Vertex(Attributes i)
            {
                Varyings o;o.position=i.position;o.uv=i.uv;
                return o;
            }
            float4 Fragment(Varyings i):SV_Target
            {
                int slot=TerrainPatchSelect(_PackedSlots,i.uv,float2(-3.25,-1.75)+i.uv*2.5,_PatchTest.x,_PatchTest.y);
                return float4(slot/15.0,0,0,1);
            }
            ENDHLSL
        }
    }
}
