#ifndef PIXEL_DEMO_ENVIRONMENT_CLOUD
#define PIXEL_DEMO_ENVIRONMENT_CLOUD
sampler2D _CloudNoise;
float _CloudScale;
float _CloudWorldY;
float _CloudSpeed;
float _CloudTime;
float _CloudContrast;
float _CloudThreshold;
float4 _CloudDirection;
float _CloudShadowMin;
float _CloudDivergeAngle;
float4 _CloudLightDirection;
float _CloudPower;

float4 _GlobalAmbientColor;


float2 RotateVec2(float2 v, float angleDeg)
{
 float s = sin(radians(angleDeg)), c = cos(radians(angleDeg));
 return float2(v.x*c-v.y*s, v.x*s+v.y*c);
}
float GetCloudNoise(float3 worldPos)
{
    // Guard: previne divisão por zero quando luz está no horizonte
    if (abs(_CloudLightDirection.y) < 0.05f) return 1.0f;

    float t = (_CloudWorldY - worldPos.y) / _CloudLightDirection.y;
    float3 hitPos = worldPos + t * _CloudLightDirection.xyz;
    float invScale = 1.0 / max(.001, _CloudScale);

    float2 cloudDir1 = RotateVec2(_CloudDirection.xy, _CloudDivergeAngle);
    float2 cloudDir2 = RotateVec2(_CloudDirection.xy, -_CloudDivergeAngle);

    float2 cloudTimeDir1 = _CloudTime * cloudDir1 / max(length(cloudDir1), .0001);
    float2 cloudTimeDir2 = _CloudTime * cloudDir2 / max(length(cloudDir2), .0001);

    float sample1 = tex2D(_CloudNoise, hitPos.xz * invScale + cloudTimeDir1).r;
    float sample2 = tex2D(_CloudNoise, hitPos.xz * (invScale * 0.8) + (cloudTimeDir2 * 0.89 * 1.047)).r;
    float cloudSample = sample1 * sample2;
    float lightValue = saturate(cloudSample + _CloudThreshold);
    lightValue = (lightValue - 0.5) * _CloudContrast + 0.5;
    lightValue = clamp(lightValue + _CloudThreshold, _CloudShadowMin, 1.0);
    lightValue = pow(lightValue, _CloudPower);
    return lightValue;
}

#endif
