Shader "Hidden/Terrain Authoring/Atlas"
{
    Properties
    {
        _TerrainTextures("Surface array",2DArray)=""{}
        _Scales0("Scales 1–4",Vector)=(1,1,1,1) _Scales1("Scales 5–8",Vector)=(1,1,1,1)
        _Scales2("Scales 9–12",Vector)=(1,1,1,1) _Scales3("Scales 13–16",Vector)=(1,1,1,1)
        _BlendMode("Blend mode",Float)=0 _Sharpness("Sharpness",Float)=5 _BlendNoise("Noise",Float)=0
    }
    SubShader
    {
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex BakeVertex
            #pragma fragment BakeFragment
            #include "TerrainSurface.hlsl"
            float4x4 _TerrainLocalToWorld;
            TerrainVaryings BakeVertex(TerrainAttributes i)
            {
                TerrainVaryings o=TerrainVertex(i);o.positionCS=float4(i.positionOS.xy,0,1);
                #if UNITY_UV_STARTS_AT_TOP
                    o.positionCS.y=-o.positionCS.y;
                #endif
                o.localPosition=i.source+_ChunkOffset.xyz;o.positionWS=mul(_TerrainLocalToWorld,float4(o.localPosition,1)).xyz;return o;
            }
            float4 BakeFragment(TerrainVaryings i):SV_Target {float4 c=TerrainSample(i);clip(c.a-.5);c=TerrainApplyPaths(c,i.positionWS,i.normalOS);return float4(c.rgb,1);}
            ENDHLSL
        }
    }
}
