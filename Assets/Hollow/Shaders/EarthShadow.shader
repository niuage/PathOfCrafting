Shader "Hollow/Earth shadow"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+39" }
        Pass
        {
            Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct V { float4 pos:SV_POSITION; float2 ground:TEXCOORD0; };
            V Vert(float3 v:POSITION) {V o;float3 w=TransformObjectToWorld(v);o.pos=TransformWorldToHClip(w);o.ground=w.xz;return o;}
            float penumbra(float2 p,float2 halfSize,float soften)
            {
                float2 d=abs(p)-halfSize;
                float dist=length(max(d,0))+min(max(d.x,d.y),0);
                return 1-smoothstep(-.55,soften,dist);
            }
            half4 Frag(V i):SV_Target
            {
                float nearShadow=penumbra(i.ground+float2(.37,.34),float2(8.7,7.12),1.25);
                float softShadow=penumbra(i.ground+float2(1.04,.68),float2(8.74,7.0),2.65);
                return half4(.006,.007,.024,.46*nearShadow+.32*softShadow);
            }
            ENDHLSL
        }
    }
}
