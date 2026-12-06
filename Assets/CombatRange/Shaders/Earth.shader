Shader "Combat Range/Forest Floor"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Varyings { float4 positionCS : SV_POSITION; float2 ground : TEXCOORD0; };
            Varyings Vert(float4 positionOS : POSITION)
            {
                Varyings o;
                float3 world = TransformObjectToWorld(positionOS.xyz);
                o.positionCS = TransformWorldToHClip(world);
                o.ground = world.xz;
                return o;
            }
            float Hash(float2 p) { return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453); }
            float Noise(float2 p)
            {
                float2 cell=floor(p), f=frac(p); f=f*f*(3-2*f);
                return lerp(lerp(Hash(cell),Hash(cell+float2(1,0)),f.x),
                            lerp(Hash(cell+float2(0,1)),Hash(cell+1),f.x),f.y);
            }
            half4 Frag(Varyings i) : SV_Target
            {
                float2 p=floor(i.ground*16)/16;
                float n=Noise(p*.6);
                float trail=1-smoothstep(1,4,abs(p.y-.24*p.x-sin(p.x*.4)*.6)+n*1.3);
                float3 soil=lerp(float3(.070,.059,.078),float3(.138,.092,.086),trail);
                soil*=.80+.36*n+.12*floor(Noise(p*2.8)*4)/3;
                float fleck=step(.82,Noise(p*float2(3,6)));
                soil+=fleck*float3(.014,.010,.010);
                float edge=smoothstep(.85,1.55,length(p/float2(12,8)));
                return half4(soil*(1-.48*edge),1);
            }
            ENDHLSL
        }
    }
}
