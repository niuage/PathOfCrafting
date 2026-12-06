Shader "Terrain Authoring/Grass"
{
    Properties {_GrassTextures("Grass sprite array",2DArray)=""{} _Cutoff("Alpha cutoff",Range(0,1))=.5 [HideInInspector] _ToonLightStrength("Lit strength (terrain component)",Range(0,2))=.3}
    SubShader
    {
        Tags {"RenderPipeline"="UniversalPipeline" "Queue"="AlphaTest" "RenderType"="TransparentCutout"}
        Cull Back
        HLSLINCLUDE
        #pragma target 3.5
        #include "TerrainLighting.hlsl"
        #include "TerrainColorNoise.hlsl"
        #include "TerrainBillboard.hlsl"
        #include "TerrainGrassAnimation.hlsl"
        #include "TerrainGrassSurface.hlsl"
        float3 _GrassCameraBack,_GrassCameraRight;
        float _GrassGroundInset;
        float4x4 _GrassWorldToTerrain;
        UNITY_INSTANCING_BUFFER_START(Grass)
        UNITY_DEFINE_INSTANCED_PROP(float4,_InstanceColor)
        UNITY_DEFINE_INSTANCED_PROP(float4,_InstanceStyle)
        UNITY_DEFINE_INSTANCED_PROP(float4,_InstanceNormal)
        UNITY_INSTANCING_BUFFER_END(Grass)
        struct Attributes {float4 positionOS:POSITION;float3 normalOS:NORMAL;float2 uv:TEXCOORD0;UNITY_VERTEX_INPUT_INSTANCE_ID};
        struct Varyings {float4 positionCS:SV_POSITION;float3 positionWS:TEXCOORD0;float3 normalWS:TEXCOORD1;float2 uv:TEXCOORD2;float4 color:TEXCOORD3;nointerpolation float4 style:TEXCOORD4;float2 terrainRoot:TEXCOORD5;float slopeY:TEXCOORD6;nointerpolation float3 rootWS:TEXCOORD7;};
        Varyings Vertex(Attributes i)
        {
            UNITY_SETUP_INSTANCE_ID(i);Varyings o;
            float3 root=TransformObjectToWorld(float3(0,0,0));
            o.rootWS=root;
            o.terrainRoot=mul(_GrassWorldToTerrain,float4(root,1)).xz;
            float rootScale=length(TransformObjectToWorldDir(float3(0,0,1),false));
            float2 size=float2(length(TransformObjectToWorldDir(float3(1,0,0),false)),length(TransformObjectToWorldDir(float3(0,1,0),false)))/rootScale;
            int accent=TerrainAccentIndex(UNITY_ACCESS_INSTANCED_PROP(Grass,_InstanceStyle));
            float4 accentGeometry=accent>=0?_AccentGeometry[accent]:float4(1,0,0,0);size*=accentGeometry.x;
            float3 vertex=i.positionOS.xyz;vertex.xy*=size;
            vertex=TerrainAnimateGrass(vertex,root,UNITY_ACCESS_INSTANCED_PROP(Grass,_InstanceStyle).z,_Time.y);
            vertex.y-=size.y*_GrassGroundInset;
            vertex.y+=size.y*accentGeometry.y;
            o.positionWS=TerrainBillboard(vertex,root,rootScale.xx,_GrassCameraBack,_GrassCameraRight);o.positionCS=TransformWorldToHClip(o.positionWS);o.normalWS=UNITY_ACCESS_INSTANCED_PROP(Grass,_InstanceNormal).xyz;
            o.slopeY=UNITY_ACCESS_INSTANCED_PROP(Grass,_InstanceNormal).w;
            o.uv=i.uv;o.color=UNITY_ACCESS_INSTANCED_PROP(Grass,_InstanceColor);o.style=UNITY_ACCESS_INSTANCED_PROP(Grass,_InstanceStyle);return o;
        }
        float4 Sample(Varyings i){return TerrainGrassSample(i.uv,i.style,float3(0,i.slopeY,0),i.color.rgb);}
        half4 Forward(Varyings i):SV_Target {half4 c=Sample(i);if(TerrainAccentIndex(i.style)<0||_AccentColorNoise>.5)c.rgb=TerrainColorVariation(c.rgb,i.terrainRoot);return half4(TerrainLit(c.rgb,i.rootWS+float3(0,.15,0),i.normalWS,i.rootWS),1);}
        half4 Depth(Varyings i):SV_Target {Sample(i);return 0;}
        ENDHLSL
        Pass
        {
            Name "ForwardLit" Tags {"LightMode"="UniversalForward"}
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Forward
            #pragma multi_compile_instancing
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            ENDHLSL
        }
        // Match the demo grass: omit camera depth/normal prepasses so blades do
        // not become silhouettes or creases in the screen-space outline pass.
        Pass
        {
            Name "Volume light receiver" Tags {"LightMode"="PixelLightReceiver"}
            ZWrite Off ZTest Equal
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment LightReceiver
            #pragma multi_compile_instancing
            half4 LightReceiver(Varyings i):SV_Target
            {
                Sample(i);
                return half4(normalize(i.normalWS)*.5+.5,1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster" Tags {"LightMode"="ShadowCaster"} ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Depth
            #pragma multi_compile_instancing
            ENDHLSL
        }
    }
}
