#ifndef VIRGO_COMMON_HLSLI
#define VIRGO_COMMON_HLSLI

#define VIRGO_PI 3.14159265359
#define VIRGO_MAX_LIGHTS 4
#define VIRGO_MAX_BONES 64

float3 VirgoSafeNormalize(float3 v)
{
    float lenSq = dot(v, v);
    return lenSq > 1e-12 ? v * rsqrt(lenSq) : float3(0.0, 1.0, 0.0);
}

float VirgoLuma(float3 rgb)
{
    return dot(rgb, float3(0.299, 0.587, 0.114));
}

float3 VirgoAcesToneMap(float3 x)
{
    const float a = 2.51;
    const float b = 0.03;
    const float c = 2.43;
    const float d = 0.59;
    const float e = 0.14;
    return saturate((x * (a * x + b)) / (x * (c * x + d) + e));
}

#endif
