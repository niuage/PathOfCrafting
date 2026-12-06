Shader "Hidden/Terrain Authoring/Accent Checks"
{
    SubShader { Pass {
        Cull Off ZWrite Off ZTest Always
        HLSLPROGRAM
        #pragma target 3.5
        #pragma vertex Vert
        #pragma fragment Fragment
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "Packages/individual.robin-boutros.pixel-art-studio-terrain-and-rendering/Runtime/Terrain/Shaders/TerrainGrassSurface.hlsl"
        float4 _TestStyle,_TestColor;
        half4 Fragment(Varyings i):SV_Target
        {return TerrainGrassSample(i.texcoord,_TestStyle,float3(0,1,0),_TestColor.rgb);}
        ENDHLSL
    }}
}
