Shader "Hollow/October sky"
{
    Properties
    {
        _MoonWorld ("Crescent world centre and radius", Vector) = (0,0,0,.70)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Background+5" }
        Pass
        {
            Cull Off ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct A { float4 pos:POSITION; float2 uv:TEXCOORD0; };
            struct V { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; };
            CBUFFER_START(UnityPerMaterial)
            float4 _MoonWorld;
            CBUFFER_END
            V Vert(A i)
            {
                V o;
                o.pos=TransformObjectToHClip(i.pos.xyz);
                float2 extent=float2(length(TransformObjectToWorldDir(float3(1,0,0),false)),
                                     length(TransformObjectToWorldDir(float3(0,1,0),false)));
                o.uv=(i.uv-.5)*extent;
                return o;
            }
            float hash(float2 p) { return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453); }
            float noise(float2 p)
            {
                float2 f=frac(p), c=floor(p); f=f*f*(3-2*f);
                return lerp(lerp(hash(c),hash(c+float2(1,0)),f.x),lerp(hash(c+float2(0,1)),hash(c+1),f.x),f.y);
            }
            float grain(float2 p) { return .54*noise(p)+.29*noise(p*2.13+17)+.17*noise(p*4.27+34); }
            float ember(float2 p,float2 centre,float r)
            {
                float d=length(p-centre)/r;
                return (1-smoothstep(.35,1.1,d))+.17*exp(-d*1.55);
            }
            half4 Frag(V i):SV_Target
            {
                float2 p=i.uv;
                float mist=exp(-pow((p.y+3.4)/3.4,2));
                float3 sky=lerp(float3(.012,.023,.075),float3(.047,.061,.139),mist);
                sky+=.005*(grain(p*.30)-.5);
                // The pool of shadow beneath the clearing keeps the cut earth grounded.
                float2 footprint=(p-float2(.05,-5.7))/float2(9.6,1.53);
                sky*=1-.67*exp(-dot(footprint,footprint)*1.9);
                float2 cell=floor(p*1.31), local=frac(p*1.31);
                float chance=hash(cell+7);
                float2 starPos=.16+.67*float2(hash(cell+52),hash(cell+71));
                float2 star=local-starPos; float radius=lerp(.015,.046,hash(cell+3));
                float starMask=1-smoothstep(radius*.4,radius+.010,length(star));
                sky+=float3(.65,.49,.38)*step(.77,chance)*starMask*smoothstep(1,3.5,p.y)*(.3+hash(cell+24));
                // Project the fixed moon onto the backdrop, keeping its world-space radius.
                float3 moonVS=TransformWorldToView(_MoonWorld.xyz);
                float backdropDepth=-TransformWorldToView(TransformObjectToWorld(float3(0,0,0))).z;
                float scale=lerp(backdropDepth/max(.001,-moonVS.z),1,unity_OrthoParams.w);
                float2 m=(p/scale-moonVS.xy)/_MoonWorld.w;
                float visible=step(_ProjectionParams.y,-moonVS.z);
                float disk=1-smoothstep(.983,1.008,length(m));
                float cut=smoothstep(.76,.79,length(m+float2(.48,.06)));
                sky+=visible*float3(.115,.061,.034)*exp(-dot(m,m)*.80);
                sky=lerp(sky,float3(2.7,1.98,.96),visible*disk*cut);
                float cinders=ember(p,float2(-5.16,5.44),.037)+ember(p,float2(-4.78,5.77),.023)
                    +ember(p,float2(-4.43,6.04),.040)+ember(p,float2(-3.35,6.87),.026)
                    +ember(p,float2(-2.88,7.15),.017)+ember(p,float2(-.49,6.28),.052)
                    +ember(p,float2(.56,6.91),.038)+ember(p,float2(1.02,7.17),.021)
                    +ember(p,float2(2.14,7.04),.048)+ember(p,float2(1.89,7.39),.021);
                sky+=cinders*float3(.91,.64,.49);
                return half4(sky,1);
            }
            ENDHLSL
        }
    }
}
