Shader "Terrain Authoring/Terrain"
{
    Properties
    {
        _TerrainTextures("Surface array",2DArray)=""{}
        [HideInInspector] _ToonLightStrength("Lit strength (terrain component)",Range(0,2))=.3
        _Scales0("Scales 1–4",Vector)=(1,1,1,1)
        _Scales1("Scales 5–8",Vector)=(1,1,1,1)
        _Scales2("Scales 9–12",Vector)=(1,1,1,1)
        _Scales3("Scales 13–16",Vector)=(1,1,1,1)
        [HideInInspector] _BlendMode("Blend mode (terrain component)",Float)=0
        [HideInInspector] _Sharpness("Blend sharpness (terrain component)",Float)=5
        [HideInInspector] _BlendNoise("Noise blending (terrain component)",Float)=0
    }
    SubShader
    {
        Tags {"RenderPipeline"="UniversalPipeline" "RenderType"="TransparentCutout" "Queue"="AlphaTest"}
        Cull Back
        HLSLINCLUDE
        #pragma target 3.5
        #include "TerrainSurface.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"
        half4 Forward(TerrainVaryings i):SV_Target {half4 c=TerrainSample(i);clip(c.a-.5);c=TerrainApplyPaths(c,i.positionWS,i.normalOS);return half4(TerrainSurfaceLit(c.rgb,i.positionWS,i.normalWS,i.normalOS.y<=_WallThreshold),1);}
        half4 Depth(TerrainVaryings i):SV_Target {clip(TerrainSample(i).a-.5);return 0;}
        half4 Normals(TerrainVaryings i):SV_Target
        {
            clip(TerrainSample(i).a-.5);float3 n=normalize(i.normalWS);
            #if defined(_GBUFFER_NORMALS_OCT)
                float2 oct=PackNormalOctQuadEncode(n);return half4(PackFloat2To888(saturate(oct*.5+.5)),0);
            #else
                return half4(n,0);
            #endif
        }
        float3 _LightDirection,_LightPosition;
        TerrainVaryings ShadowVertex(TerrainAttributes i)
        {
            TerrainVaryings o=TerrainVertex(i);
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
            #pragma vertex TerrainVertex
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
            #pragma vertex TerrainVertex
            #pragma fragment Depth
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals" Tags {"LightMode"="DepthNormals"}
            HLSLPROGRAM
            #pragma vertex TerrainVertex
            #pragma fragment Normals
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            ENDHLSL
        }
    }
}
