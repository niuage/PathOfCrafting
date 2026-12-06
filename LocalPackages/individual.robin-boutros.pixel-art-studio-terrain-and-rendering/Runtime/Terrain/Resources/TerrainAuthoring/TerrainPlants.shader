Shader "Terrain Authoring/Painted Plants"
{
    Properties { _PlantSprites("Plant textures", 2DArray)=""{} _Cutoff("Alpha cutoff", Range(0,1))=.5 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="AlphaTest" "RenderType"="TransparentCutout" }
        Cull Back
        HLSLINCLUDE
        #pragma target 3.5
        #include "../../Shaders/TerrainLighting.hlsl"
        #include "../../Shaders/TerrainBillboard.hlsl"
        #include "../../Shaders/TerrainGrassAnimation.hlsl"
        TEXTURE2D_ARRAY(_PlantSprites); SAMPLER(sampler_PlantSprites);
        float3 _GrassCameraBack, _GrassCameraRight;
        float _Cutoff, _PlantWindScale;
        UNITY_INSTANCING_BUFFER_START(Plants)
        UNITY_DEFINE_INSTANCED_PROP(float4, _InstanceColor)
        UNITY_DEFINE_INSTANCED_PROP(float4, _InstanceStyle)
        UNITY_DEFINE_INSTANCED_PROP(float4, _InstanceNormal)
        UNITY_INSTANCING_BUFFER_END(Plants)
        struct Attributes { float4 positionOS:POSITION; float2 uv:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
        struct Varyings { float4 positionCS:SV_POSITION; float2 uv:TEXCOORD0; nointerpolation float4 color:TEXCOORD1; nointerpolation float4 style:TEXCOORD2; nointerpolation float3 normalWS:TEXCOORD3; nointerpolation float3 root:TEXCOORD4; };
        Varyings Vertex(Attributes i)
        {
            UNITY_SETUP_INSTANCE_ID(i); Varyings o;
            float3 root = TransformObjectToWorld(float3(0,0,0));
            float2 size = float2(UNITY_ACCESS_INSTANCED_PROP(Plants,_InstanceNormal).w, UNITY_ACCESS_INSTANCED_PROP(Plants,_InstanceStyle).w);
            float3 vertex = i.positionOS.xyz; vertex.xy *= size;
            o.style = UNITY_ACCESS_INSTANCED_PROP(Plants,_InstanceStyle);
            float3 animated = TerrainAnimateGrass(vertex, root, o.style.z, _Time.y);
            vertex.x += (animated.x - vertex.x) * _PlantWindScale;
            float3 world = TerrainBillboard(vertex, root, float2(1,1), _GrassCameraBack, _GrassCameraRight);
            o.positionCS = TransformWorldToHClip(world); o.uv = i.uv; o.root = root;
            o.color = UNITY_ACCESS_INSTANCED_PROP(Plants,_InstanceColor);
            o.normalWS = UNITY_ACCESS_INSTANCED_PROP(Plants,_InstanceNormal).xyz;
            return o;
        }
        half4 PlantSample(Varyings i)
        {
            half4 sprite = SAMPLE_TEXTURE2D_ARRAY(_PlantSprites,sampler_PlantSprites,i.uv,i.style.x);
            clip(sprite.a-_Cutoff);
            return half4(i.color.rgb * lerp(half3(1,1,1),sprite.rgb,i.style.y),1);
        }
        half4 Forward(Varyings i):SV_Target { half4 c=PlantSample(i); return half4(TerrainLit(c.rgb,i.root+float3(0,.15,0),i.normalWS,i.root),1); }
        half4 Receiver(Varyings i):SV_Target { PlantSample(i); return half4(normalize(i.normalWS)*.5+.5,1); }
        ENDHLSL
        Pass
        {
            Name "ForwardLit" Tags { "LightMode"="UniversalForward" }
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
        Pass
        {
            Name "Volume light receiver" Tags { "LightMode"="PixelLightReceiver" } ZWrite Off ZTest Equal
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Receiver
            #pragma multi_compile_instancing
            ENDHLSL
        }
    }
}
