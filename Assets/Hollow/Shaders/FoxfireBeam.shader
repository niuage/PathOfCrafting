Shader "Hollow/Foxfire beam"
{
    Properties
    {
        [HDR] _BeamColor ("Light color", Color) = (.67,.96,.48,1)
        _Strength ("Glow strength", Range(0,2)) = .84
        _Falloff ("Distance falloff", Range(.5,4)) = 1.5
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent+25" }
        Pass
        {
            Cull Back ZWrite Off ZTest LEqual Blend SrcAlpha One
            ColorMask RGB
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BeamColor;
                half _Strength, _Falloff;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; float distanceAlong : TEXCOORD2; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.distanceAlong = v.uv.y;
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                half facing = saturate(dot(normalize(i.normalWS), GetWorldSpaceNormalizeViewDir(i.positionWS)));
                half softEdge = facing * facing;
                half fade = pow(saturate(1-i.distanceAlong), _Falloff);
                return half4(_BeamColor.rgb, saturate(_Strength * fade * softEdge));
            }
            ENDHLSL
        }
    }
}
