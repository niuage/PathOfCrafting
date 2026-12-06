Shader "Hollow/Moonlit cloud volume"
{
    Properties
    {
        [NoScaleOffset] _CloudDensity ("Sculpted density", 3D) = "" {}
        _Extinction ("Density per metre", Range(.1,5)) = 2.05
        _Ambient ("Night sky fill", Color) = (.31,.34,.46,1)
        [HDR] _Moonlight ("Scattered moonlight", Color) = (.54,.50,.46,1)
        _MoonWorld ("Crescent world centre and radius", Vector) = (0,0,0,.7)
    }
    SubShader
    {
        // The ground mist composites depth-blurred opaque colour at +20 and the earth shadow at +39.
        // Composite cloud scattering over that background after both passes.
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+50" "RenderType"="Transparent" }
        Pass
        {
            Cull Front ZWrite Off ZTest Always Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE3D(_CloudDensity);
            SAMPLER(sampler_CloudDensity);
            CBUFFER_START(UnityPerMaterial)
                float _Extinction;
                half4 _Ambient, _Moonlight;
                float4 _MoonWorld;
            CBUFFER_END

            struct Varyings { float4 positionCS:SV_POSITION; float3 positionWS:TEXCOORD0; };
            Varyings Vert(float3 vertex:POSITION)
            {
                Varyings o;
                o.positionWS=TransformObjectToWorld(vertex);
                o.positionCS=TransformWorldToHClip(o.positionWS);
                return o;
            }
            float Density(float3 p)
            {
                // All six outer texture faces contain clear air; clamp sampling keeps it clear outside the box.
                return SAMPLE_TEXTURE3D_LOD(_CloudDensity,sampler_CloudDensity,p+.5,0).r;
            }
            half4 Frag(Varyings i):SV_Target
            {
                float2 uv=GetNormalizedScreenSpaceUV(i.positionCS);
                float raw=SampleSceneDepth(uv);
                #if !UNITY_REVERSED_Z
                    raw=lerp(UNITY_NEAR_CLIP_VALUE,1,raw);
                #endif
                float3 opaqueWS=ComputeWorldSpacePosition(uv,raw,UNITY_MATRIX_I_VP);
                float3 ray=-GetWorldSpaceNormalizeViewDir(i.positionWS);
                float3 nearWS=ComputeWorldSpacePosition(uv,UNITY_NEAR_CLIP_VALUE,UNITY_MATRIX_I_VP);
                float3 origin=TransformWorldToObject(nearWS);
                float3 dir=mul((float3x3)UNITY_MATRIX_I_M,ray);
                float3 reciprocal=lerp(-1.0,1.0,step(0.0,dir))/max(abs(dir),.000001);
                float3 a=(-.5-origin)*reciprocal, b=(.5-origin)*reciprocal;
                float3 lo=min(a,b), hi=max(a,b);
                float enter=max(0,max(lo.x,max(lo.y,lo.z)));
                float leave=min(dot(opaqueWS-nearWS,ray),min(hi.x,min(hi.y,hi.z)));
                clip(leave-enter-.0001);

                const int samples=36;
                float stride=(leave-enter)/samples;
                float3 midWS=nearWS+ray*(.5*(enter+leave));
                float3 toMoon=normalize(_MoonWorld.xyz-midWS);
                float3 lightDir=mul((float3x3)UNITY_MATRIX_I_M,toMoon);
                float3 skyDir=mul((float3x3)UNITY_MATRIX_I_M,normalize(float3(-.36,1,-.30)));
                float alignment=saturate(dot(ray,toMoon));
                float phase=.40+1.02*pow(alignment,5);
                // Broaden the forward-scattering peak around the apparent lunar disc.
                float3 moonOffset=_MoonWorld.xyz-midWS;
                float3 radial=moonOffset-ray*dot(moonOffset,ray);
                float halo=exp(-.58*dot(radial,radial)/max(.01,_MoonWorld.w*_MoonWorld.w))*alignment;
                float transmission=1;
                half3 scattering=0;
                [loop] for (int n=0;n<samples;n++)
                {
                    float3 p=origin+dir*(enter+(n+.5)*stride);
                    float rho=Density(p);
                    if(rho<.003) continue;
                    // Integrate a second, coarser optical path towards the moon.
                    float shadowDepth=0;
                    [unroll] for(int j=0;j<5;j++)
                    {
                        float start=.18*j*j;
                        float end=.18*(j+1)*(j+1);
                        shadowDepth+=Density(p+lightDir*((start+end)*.5))*(end-start);
                    }
                    shadowDepth*=_Extinction;
                    float direct=exp(-shadowDepth);
                    float softFill=exp(-.36*shadowDepth);
                    float skyDepth=.52*Density(p+skyDir*.26)+1.10*Density(p+skyDir*.96)
                        +.80*Density(p+skyDir*1.88);
                    float skyFill=exp(-1.28*skyDepth);
                    half3 light=_Ambient.rgb*(.36+1.24*skyFill)
                        +_Moonlight.rgb*(.58*direct*phase+.11*softFill);
                    light+=half3(.48,.33,.17)*halo*(.72*direct+.28*softFill);
                    float stepTransmission=exp(-rho*_Extinction*stride);
                    scattering+=transmission*(1-stepTransmission)*light;
                    transmission*=stepTransmission;
                    if(transmission<.003) break;
                }
                return half4(scattering,1-transmission);
            }
            ENDHLSL
        }
    }
}
