Shader "Hidden/PixelDemo/Tests/Water glints"
{
    SubShader { Pass {
        Cull Off ZWrite Off ZTest Always
        HLSLPROGRAM
        #pragma target 3.5
        #pragma vertex Vertex
        #pragma fragment Fragment
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "../../../Runtime/Terrain/Water/Resources/TerrainAuthoring/Water/WaterSurface.hlsl"
        float4 _WorldRect, _Pattern, _PixelScale, _GlintStyle;
        float _TargetSize, _OutputPattern;
        float _Clock;
        float4 _Distortion;
        float _OutputDistortion;
        float4 _FoamMotion, _Waves, _WaveDirection;
        float _OutputFoam, _OutputWaves, _AnimationRate;
        struct Input { float4 position : POSITION; float2 uv : TEXCOORD0; };
        struct Output { float4 position : SV_POSITION; float2 uv : TEXCOORD0; };
        Output Vertex(Input input)
        {
            Output output; output.position = input.position; output.uv = input.uv;
            return output;
        }
        float4 Fragment(Output input) : SV_Target
        {
            float2 world = _WorldRect.xy + input.uv * _WorldRect.zw;
            if (_OutputFoam > .5) return WaterFoamWidth(world, _Clock, _FoamMotion, _AnimationRate).xxxx;
            if (_OutputWaves > .5) return float4(WaterWaveSlope(world, _Clock, _Waves, _WaveDirection.xy, _AnimationRate), 0, 1);
            if (_OutputDistortion > .5)
                return float4(WaterDistortion(world, _Clock, _Distortion.x, _Distortion.y, _Distortion.z), 0, 1);
            float2 cell = floor(world * _Pattern.z);
            float2 mark = WaterGlintPattern(cell, _Clock, _Pattern, _AnimationRate, _GlintStyle);
            if (_OutputPattern > .5) return float4(mark, 0, 1);
            float2 grid = _TargetSize / max(1, _PixelScale.xy);
            float2 center = ((cell + .5) / _Pattern.z - _WorldRect.xy) / _WorldRect.zw * grid;
            float cellPixels = grid.x / (_WorldRect.z * _Pattern.z);
            float glint = mark.y * WaterGlintPixels(input.uv * grid, center, mark.x * cellPixels, 1, cellPixels);
            return float4(glint, glint, glint, 1);
        }
        ENDHLSL
    }}
}
