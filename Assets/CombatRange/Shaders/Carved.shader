Shader "Combat Range/Carved"
{
    Properties { _Flash ("Contact flash", Range(0,1)) = 0
        _Pigment ("Pigment tint", Color) = (1,1,1,1) }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Input { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 color : TEXCOORD0; };
            CBUFFER_START(UnityPerMaterial)
                float _Flash;
                float4 _Pigment;
            CBUFFER_END
            Varyings Vert(Input v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                float light = saturate(dot(TransformObjectToWorldNormal(v.normalOS), normalize(float3(-0.5,0.9,-0.6))));
                o.color = v.color.rgb * lerp(float3(.55,.59,.74), float3(1.16,1.08,1.01), light);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target { return half4(lerp(i.color*_Pigment.rgb,float3(1,.98,.86),_Flash),1); }
            ENDHLSL
        }
    }
}
