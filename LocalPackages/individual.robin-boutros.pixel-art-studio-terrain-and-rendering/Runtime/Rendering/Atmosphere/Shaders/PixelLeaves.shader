Shader "PixelDemo/Leaf Cards"
{
    Properties
    {
        _LeafTexture("Leaf cluster", 2D) = "white" {}
        _BaseColor("Canopy green", Color) = (.26,.55,.23,1)
        _Cutoff("Alpha cutoff", Range(0,1)) = .5
        _CardSize("Card size", Float) = .5
        [Header(Leaf Variation)]
        _RotationVariation("Rotation variation (degrees)", Range(0,180)) = 25
        _MirrorChance("Horizontal mirror chance", Range(0,1)) = .5
        _SizeVariation("Size variation", Range(0,1)) = .2
        _ColorVariation("Color brightness variation", Range(0,1)) = .12
        [Header(Motion)]
        _WindStrength("Maximum wind displacement", Range(0,.5)) = .12
        _WindSpeed("Wind speed", Float) = 1.4
        _RainBobbing("Rain Dip at Strength 1", Range(0,.2)) = .08
        [Header(Lightning)]
        _LightningResponse("Directional highlight response", Range(0,1)) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="AlphaTest" "RenderType"="TransparentCutout" "DisableBatching"="True" }
        Cull Off ZWrite On
        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex LeafVertex
            #pragma fragment LeafColor
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "PixelLeaves.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "EnvironmentCloud.hlsl"
            #include "PixelLeafLightning.hlsl"
            half4 LeafColor(LeafVaryings input) : SV_Target
            {
                LeafClip(input.uv);
                Light light = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                float3 baseDirection = _PixelLightning.x > 0 ? _PixelLightningBaseDirection.xyz : light.direction;
                float3 baseLight = _PixelLightning.x > 0 ? _PixelLightningBaseColor.rgb : light.color;
                float lighting = saturate(dot(normalize(input.normalWS), baseDirection) * .65 + .35);
                lighting = floor(lighting * 2.99) / 3 + .24;
                lighting = min(lighting, GetCloudNoise(input.positionWS));
                float mottle = 1 + (input.variation * 2 - 1) * saturate(_ColorVariation);
                float3 color = _BaseColor.rgb * mottle * (_GlobalAmbientColor.rgb + baseLight * lighting * lerp(.45, 1, light.shadowAttenuation));
                if (_PixelLightning.x > 0)
                    color = LeafLightningColor(color, input.normalWS, light.direction, input.variation, light.shadowAttenuation, _LightningResponse);
                return half4(color, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "Volume light receiver"
            Tags { "LightMode"="PixelLightReceiver" }
            ZWrite Off ZTest Equal
            HLSLPROGRAM
            #pragma vertex LeafVertex
            #pragma fragment LeafReceiver
            #include "PixelLeaves.hlsl"
            half4 LeafReceiver(LeafVaryings input) : SV_Target
            {
                LeafClip(input.uv);
                return half4(normalize(input.normalWS) * .5 + .5, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "Foliage distance"
            Tags { "LightMode"="PixelFoliageDepth" }
            HLSLPROGRAM
            #pragma vertex LeafVertex
            #pragma fragment LeafDepth
            #include "PixelLeaves.hlsl"
            float LeafDepth(LeafVaryings input) : SV_Target
            {
                LeafClip(input.uv);
                return -TransformWorldToView(input.positionWS).z;
            }
            ENDHLSL
        }
    }
}
