Shader "Eloise/Instanced Grass"
{
    Properties
    {
        _GrassSprite("Tuft sprite", 2D) = "white" {}
        _Gradient("Root to tip gradient", 2D) = "white" {}
        [HideInInspector] _GradientCount("Gradient count", Int) = 1
        _Cutoff("Alpha cutoff", Range(0,1)) = .65
        // Keep cached style uniforms through Editor material serialization (painting/Undo).
        [HideInInspector] _SizeRange("Size range", Vector) = (.18, .32, .2, .4)
        [HideInInspector] _ColourSettings("Colour settings", Vector) = (.14, 3, .45, 1)
        [HideInInspector] _Wind("Wind", Vector) = (1, 0, .045, 1.2)
        [HideInInspector] _WindWavelength("Wind wavelength", Float) = 3
        [HideInInspector] _GroundInset("Ground inset", Float) = .015
        [HideInInspector] _BendStrength("Bend strength", Float) = .8
        [HideInInspector] _RecoverySeconds("Recovery seconds", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="AlphaTest" "RenderType"="TransparentCutout" }
        Cull Off
        ZWrite On
        HLSLINCLUDE
        #pragma target 4.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        struct GrassInstance { float4 root; float4 normal; float4 variation; };
        StructuredBuffer<GrassInstance> _GrassInstances;
        StructuredBuffer<float4> _GradientSettings;
        TEXTURE2D(_GrassSprite); SAMPLER(sampler_GrassSprite);
        TEXTURE2D(_Gradient); SAMPLER(sampler_Gradient);
        CBUFFER_START(UnityPerMaterial)
        float4 _SizeRange, _ColourSettings, _Wind;
        float _Cutoff, _WindWavelength, _GroundInset, _BendStrength, _RecoverySeconds;
        int _GradientCount;
        CBUFFER_END
        float4x4 _GrassLocalToWorld, _GrassNormalToWorld;
        float3 _GrassRight;
        float _InstanceBudget, _DistanceFade;
        // Populated by GrassInteractor; zero until an interactor registers.
        float4 _GrassTrailStart[16], _GrassTrailEnd[16];
        int _GrassTrailCount;
        struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; uint id : SV_InstanceID; };
        struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1;
            float3 normalWS : TEXCOORD2; float variation : TEXCOORD3; float coverage : TEXCOORD4; float fog : TEXCOORD5;
            nointerpolation uint gradientRow : TEXCOORD6; };
        Varyings Vert(Attributes input)
        {
            GrassInstance grass = _GrassInstances[input.id];
            float3 root = mul(_GrassLocalToWorld, float4(grass.root.xyz,1)).xyz;
            float width = lerp(_SizeRange.x, _SizeRange.y, grass.variation.x);
            float height = lerp(_SizeRange.z, _SizeRange.w, grass.variation.y);
            float t = input.uv.y;
            float3 windDir = float3(_Wind.x, 0, _Wind.y);
            float phase = dot(root.xz, _Wind.xy) / _WindWavelength + _Time.y * _Wind.w;
            float wave = sin(phase * 2 + grass.root.w * 2) * .65 + sin(phase * .73) * .35;
            float3 offset = windDir * wave * _Wind.z;
            float flatten = 0;
            [loop] for (int i = 0; i < _GrassTrailCount; i++)
            {
                float3 a = _GrassTrailStart[i].xyz, b = _GrassTrailEnd[i].xyz;
                float radius = max(.01, _GrassTrailStart[i].w);
                float2 ab = b.xz - a.xz;
                float along = saturate(dot(root.xz - a.xz, ab) / max(.00001, dot(ab,ab)));
                float3 nearest = lerp(a,b,along);
                float2 delta = root.xz - nearest.xz;
                float dist = length(delta);
                float age = max(0, _Time.y - _GrassTrailEnd[i].w);
                float force = saturate(1 - dist / radius) * saturate(1 - age / max(.1,_RecoverySeconds));
                force *= saturate(1 - abs(root.y - nearest.y) / .45);
                if (force > flatten)
                {
                    flatten = force;
                    float2 direction = dist > .001 ? delta / dist : (dot(ab,ab) > .00001 ? normalize(ab) : float2(1,0));
                    offset = windDir * wave * _Wind.z + float3(direction.x,0,direction.y) * force * height * _BendStrength;
                }
            }
            float3 world = root + _GrassRight * input.positionOS.x * width;
            world.y += t * height - _GroundInset - flatten * _BendStrength * height * t * t * .65;
            world += offset * t * t;
            Varyings o;
            o.gradientRow = 0;
            [loop] for (int row = 0; row < _GradientCount; row++)
            {
                if (grass.normal.w < _GradientSettings[row].x) { o.gradientRow = row; break; }
            }
            o.positionCS = TransformWorldToHClip(world);
            o.uv = float2(grass.variation.w > .5 ? 1-input.uv.x : input.uv.x, t);
            o.positionWS = world; o.normalWS = normalize(mul((float3x3)_GrassNormalToWorld,grass.normal.xyz));
            float patch = sin(root.x / _ColourSettings.y + sin(root.z / _ColourSettings.y)) * .5;
            o.variation = (grass.variation.z * 2 - 1) * .6 + patch * .4;
            o.coverage = saturate(_InstanceBudget - input.id) * _DistanceFade;
            o.fog = ComputeFogFactor(o.positionCS.z); return o;
        }
        void ClipGrass(Varyings input)
        {
            clip(SAMPLE_TEXTURE2D(_GrassSprite,sampler_GrassSprite,input.uv).a - _Cutoff);
            float dither = frac(52.9829189 * frac(dot(floor(input.positionCS.xy), float2(.06711056,.00583715))));
            clip(input.coverage - dither - .00001);
        }
        half4 Forward(Varyings input) : SV_Target
        {
            ClipGrass(input);
            // Explicit texel loads keep palette rows separate and Fixed gradients sharp.
            float position = saturate(input.uv.y) * 255;
            uint left = (uint)floor(position);
            half3 colour = LOAD_TEXTURE2D(_Gradient, uint2(left, input.gradientRow)).rgb;
            if (_GradientSettings[input.gradientRow].y < .5)
                colour = lerp(colour, LOAD_TEXTURE2D(_Gradient, uint2(min(left + 1, 255u), input.gradientRow)).rgb, frac(position));
            colour *= 1 + input.variation * _ColourSettings.x * input.uv.y * input.uv.y;
            // Sample the deformed surface per pixel so a shadow can cross a single blade.
            // Screen-space shadows use camera coordinates, while shadow maps select a cascade here.
            #if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
                float4 shadowCoord = ComputeScreenPos(TransformWorldToHClip(input.positionWS));
            #else
                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
            #endif
            Light mainLight = GetMainLight(shadowCoord);
            half shadow = lerp(1, mainLight.shadowAttenuation, _ColourSettings.w);
            half3 lighting = SampleSH(input.normalWS) + mainLight.color * (.35 + .65 * saturate(dot(input.normalWS,mainLight.direction))) * shadow;
            colour *= lerp(half3(1,1,1),lighting,_ColourSettings.z);
            return half4(MixFog(colour,input.fog),1);
        }
        half4 Depth(Varyings input) : SV_Target { ClipGrass(input); return 0; }
        half4 Normals(Varyings input) : SV_Target
        {
            ClipGrass(input);
            float3 normal = normalize(input.normalWS);
            #if defined(_GBUFFER_NORMALS_OCT)
                float2 oct = PackNormalOctQuadEncode(normal);
                return half4(PackFloat2To888(saturate(oct*.5+.5)),0);
            #else
                return half4(normal,0);
            #endif
        }
        ENDHLSL
        Pass
        {
            Name "Forward" Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Forward
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly" Tags { "LightMode"="DepthOnly" } ColorMask R
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Depth
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals" Tags { "LightMode"="DepthNormalsOnly" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Normals
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            ENDHLSL
        }
    }
}
