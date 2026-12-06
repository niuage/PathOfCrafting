Shader "Hollow/Low drifting mist"
{
    Properties
    {
        _Tint ("Scattered moonlight", Color) = (.40,.46,.64,1)
        _Density ("Density per metre", Range(0,.4)) = .108
        _Height ("Falloff height", Range(.1,4)) = 1.0
        [ToggleUI] _WorldSpaceFog ("World Space Fog", Float) = 1
        _WorldGroundY ("World Ground Height (m)", Float) = 0
        _Focus ("Near and far softness", Range(0,2)) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+20" "DisableBatching"="True" }
        Pass
        {
            Cull Front ZWrite Off ZTest Always Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            struct V {float4 pos:SV_POSITION; float3 world:TEXCOORD0;};
            CBUFFER_START(UnityPerMaterial)
            half4 _Tint;
            float _Density, _Height, _Focus, _WorldSpaceFog, _WorldGroundY;
            CBUFFER_END
            V Vert(float4 p:POSITION) { V o; o.world=TransformObjectToWorld(p.xyz);o.pos=TransformWorldToHClip(o.world);return o; }
            float random2(float2 p) { return frac(sin(dot(p,float2(71.8,219.1)))*43758.5453); }
            float veil(float2 p) {
                float2 c=floor(p), t=frac(p);t=t*t*(3-2*t);
                return lerp(lerp(random2(c),random2(c+float2(1,0)),t.x),lerp(random2(c+float2(0,1)),random2(c+1),t.x),t.y);
            }
            half4 Frag(V i):SV_Target
            {
                float2 uv=GetNormalizedScreenSpaceUV(i.pos);
                float depth=SampleSceneDepth(uv);
                #if !UNITY_REVERSED_Z
                depth=lerp(UNITY_NEAR_CLIP_VALUE,1,depth);
                #endif
                float3 surface=ComputeWorldSpacePosition(uv,depth,UNITY_MATRIX_I_VP);
                float3 ray=normalize(lerp(i.world-_WorldSpaceCameraPos,-UNITY_MATRIX_V[2].xyz,unity_OrthoParams.w));
                float3 start=ComputeWorldSpacePosition(uv,UNITY_NEAR_CLIP_VALUE,UNITY_MATRIX_I_VP);
                float3 o=TransformWorldToObject(start);
                float3 d=mul((float3x3)UNITY_MATRIX_I_M,ray);
                float3 inv=sign(d+1e-8)/max(abs(d),.00001);
                float3 t1=(-.5-o)*inv, t2=(.5-o)*inv;
                float3 lo=min(t1,t2), hi=max(t1,t2);
                float enter=max(0,max(lo.x,max(lo.y,lo.z)));
                float leave=min(dot(surface-start,ray),min(hi.x,min(hi.y,hi.z)));
                float stepSize=max(0,leave-enter)/12;
                // The authored 25 x 13 x 22 box has its pivot 4.2 m above the mist layer.
                const float groundYOS = -4.2 / 13.0;
                const float2 footprintRadiiOS = float2(10.8 / 25.0, 9.0 / 22.0);
                float3 metresPerUnit = float3(
                    length(TransformObjectToWorldDir(float3(1,0,0), false)),
                    length(TransformObjectToWorldDir(float3(0,1,0), false)),
                    length(TransformObjectToWorldDir(float3(0,0,1), false)));
                // Clip and feather in the box's space. Sample the mist in the selected space.
                float3 mistOrigin = (o - float3(0, groundYOS, 0)) * metresPerUnit;
                float3 mistDirection = d * metresPerUnit;
                if (_WorldSpaceFog > .5) {
                    mistOrigin = start - float3(0, _WorldGroundY, 0);
                    mistDirection = ray;
                }
                float optical=0;
                [unroll] for(int j=0;j<12;j++) {
                    float distanceAlongRay = enter + (j + .5) * stepSize;
                    float3 sampleOS = o + d * distanceAlongRay;
                    float edge = 1 - smoothstep(.73, 1, length(sampleOS.xz / footprintRadiiOS));
                    float3 mistPosition = mistOrigin + mistDirection * distanceAlongRay;
                    float billow = veil(mistPosition.xz * .39 + float2(_Time.y * .035, 0));
                    float height = mistPosition.y;
                    float density = exp(-max(0, height - .20) / _Height) * smoothstep(-.40, .13, height);
                    optical+=stepSize*density*edge*(.13+billow*billow*1.6);
                }
                float opacity=1-exp(-optical*_Density);
                float3 focusWS = TransformObjectToWorld(float3(0, groundYOS + 3.0 / max(metresPerUnit.y, 1e-5), 0));
                float focusZ = -TransformWorldToView(focusWS).z;
                float sceneZ=-TransformWorldToView(surface).z;
                float nearAmount=smoothstep(2.9,9.5,focusZ-sceneZ);
                float farAmount=smoothstep(2.1,8.8,sceneZ-focusZ);
                bool skyPixel=sceneZ>_ProjectionParams.z-.3;
                float blur=saturate(max(nearAmount,farAmount)*_Focus);
                half3 outColour=_Tint.rgb*opacity;
                if (blur>.008)
                {
                    float2 radius=blur*float2(1/_ScaledScreenParams.x,1/_ScaledScreenParams.y)
                        *_ScaledScreenParams.y*.0065;
                    float2 dir=float2(.92,.37);
                    half3 blurred=0;
                    float contributions=0;
                    [unroll] for(int k=0;k<12;k++)
                    {
                        float2 sampleUV=uv+radius*dir*sqrt((k+.5)/12);
                        float weight=1;
                        if(skyPixel) {
                            float neighbour=SampleSceneDepth(sampleUV);
                            #if UNITY_REVERSED_Z
                            weight=step(.0001,neighbour);
                            #else
                            weight=step(neighbour,.9999);
                            #endif
                        }
                        blurred+=weight*SampleSceneColor(sampleUV);
                        contributions+=weight;
                        dir=float2(-.73737*dir.x-.67549*dir.y,.67549*dir.x-.73737*dir.y);
                    }
                    float mixWeight=(1-opacity)*blur*contributions/12;
                    outColour+=blurred*(mixWeight/max(1,contributions));
                    opacity+=mixWeight;
                }
                return half4(outColour/max(opacity,.0001),opacity);
            }
            ENDHLSL
        }
    }
}
