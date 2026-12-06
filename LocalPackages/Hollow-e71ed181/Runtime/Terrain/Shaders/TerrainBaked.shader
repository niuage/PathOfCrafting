Shader "Terrain Authoring/Baked"
{
    Properties
    {
        [MainTexture] _BaseMap("Surface atlas",2D)="white"{}
        _Cutoff("Alpha cutoff",Range(0,1))=.5
        _ToonBands("Toon bands",Range(1,10))=5
        _ToonBandSoftness("Band softness",Range(0,1))=0
        _ToonLightStrength("Lit strength",Range(0,2))=.3
        _ToonAmbientStrength("Ambient strength",Range(0,1))=0
        _WallAmbientStrength("Wall ambient strength",Range(0,1))=0
        _WallThreshold("Wall threshold",Range(0,.5))=0
        [Toggle] _UseCloudShadows("Receive cloud shadows",Float)=0
        _ToonShadowColor("Shadow color",Color)=(0,0,0,1)
        _ToonShadowIntensity("Shadow intensity",Range(-1,.5))=0
    }
    SubShader
    {
        Tags {"RenderPipeline"="UniversalPipeline" "RenderType"="TransparentCutout" "Queue"="AlphaTest"}
        Cull Back
        HLSLINCLUDE
        #pragma target 3.5
        #include "TerrainLighting.hlsl"
        #include "TerrainPaths.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"
        TEXTURE2D(_BaseMap);SAMPLER(sampler_BaseMap);
        float _Cutoff,_WallThreshold;
        struct Attributes{float4 positionOS:POSITION;float3 normalOS:NORMAL;float2 uv:TEXCOORD0;};
        struct Varyings{float4 positionCS:SV_POSITION;float3 positionWS:TEXCOORD0;float3 normalWS:TEXCOORD1;float2 uv:TEXCOORD2;float3 normalOS:TEXCOORD3;};
        Varyings Vertex(Attributes i){Varyings o;o.positionWS=TransformObjectToWorld(i.positionOS.xyz);o.positionCS=TransformWorldToHClip(o.positionWS);o.normalWS=TransformObjectToWorldNormal(i.normalOS);o.uv=i.uv;o.normalOS=i.normalOS;return o;}
        float4 Surface(Varyings i){float4 color=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv);clip(color.a-_Cutoff);return color;}
        half4 Forward(Varyings i):SV_Target {return half4(TerrainSurfaceLit(TerrainApplyPaths(Surface(i),i.positionWS,i.normalOS).rgb,i.positionWS,i.normalWS,i.normalOS.y<=_WallThreshold),1);}
        half4 Depth(Varyings i):SV_Target {Surface(i);return 0;}
        half4 Normals(Varyings i):SV_Target
        {
            Surface(i);float3 n=normalize(i.normalWS);
            #if defined(_GBUFFER_NORMALS_OCT)
                return half4(PackFloat2To888(saturate(PackNormalOctQuadEncode(n)*.5+.5)),0);
            #else
                return half4(n,0);
            #endif
        }
        float3 _LightDirection,_LightPosition;
        Varyings ShadowVertex(Attributes i)
        {
            Varyings o=Vertex(i);
            #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 direction=normalize(_LightPosition-o.positionWS);
            #else
                float3 direction=_LightDirection;
            #endif
            o.positionCS=TransformWorldToHClip(ApplyShadowBias(o.positionWS,o.normalWS,direction));
            #if UNITY_REVERSED_Z
                o.positionCS.z=min(o.positionCS.z,UNITY_NEAR_CLIP_VALUE*o.positionCS.w);
            #else
                o.positionCS.z=max(o.positionCS.z,UNITY_NEAR_CLIP_VALUE*o.positionCS.w);
            #endif
            return o;
        }
        ENDHLSL
        Pass
        {
            Name "ForwardLit" Tags {"LightMode"="UniversalForward"}
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Forward
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster" Tags {"LightMode"="ShadowCaster"} ColorMask 0
            HLSLPROGRAM
            #pragma vertex ShadowVertex
            #pragma fragment Depth
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly" Tags {"LightMode"="DepthOnly"} ColorMask R
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Depth
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals" Tags {"LightMode"="DepthNormals"}
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Normals
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            ENDHLSL
        }
    }
}
