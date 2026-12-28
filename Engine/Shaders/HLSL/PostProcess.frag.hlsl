#include "Common.hlsli"

cbuffer PostProcessConstants : register(b0)
{
    float2 InvResolution;
    float BloomThreshold;
    float BloomIntensity;
    float Exposure;
    float VignetteStrength;
    int EnableFxaa;
    int EnableBloom;
    int EnableToneMapping;
    float3 PostPadding;
};

Texture2D SceneTexture : register(t0);
SamplerState LinearSampler : register(s0);

struct PSInput
{
    float4 Position : SV_Position;
    float2 TexCoord : TEXCOORD0;
};

float3 SampleFxaa(float2 uv)
{
    float3 rgbM = SceneTexture.SampleLevel(LinearSampler, uv, 0).rgb;
    if (EnableFxaa == 0)
        return rgbM;

    float3 rgbNW = SceneTexture.SampleLevel(LinearSampler, uv + float2(-1.0, -1.0) * InvResolution, 0).rgb;
    float3 rgbNE = SceneTexture.SampleLevel(LinearSampler, uv + float2(1.0, -1.0) * InvResolution, 0).rgb;
    float3 rgbSW = SceneTexture.SampleLevel(LinearSampler, uv + float2(-1.0, 1.0) * InvResolution, 0).rgb;
    float3 rgbSE = SceneTexture.SampleLevel(LinearSampler, uv + float2(1.0, 1.0) * InvResolution, 0).rgb;

    float lumaM = VirgoLuma(rgbM);
    float lumaNW = VirgoLuma(rgbNW);
    float lumaNE = VirgoLuma(rgbNE);
    float lumaSW = VirgoLuma(rgbSW);
    float lumaSE = VirgoLuma(rgbSE);

    float lumaMin = min(lumaM, min(min(lumaNW, lumaNE), min(lumaSW, lumaSE)));
    float lumaMax = max(lumaM, max(max(lumaNW, lumaNE), max(lumaSW, lumaSE)));

    float2 dir;
    dir.x = -((lumaNW + lumaNE) - (lumaSW + lumaSE));
    dir.y = ((lumaNW + lumaSW) - (lumaNE + lumaSE));

    float dirReduce = max((lumaNW + lumaNE + lumaSW + lumaSE) * 0.03125, 1.0 / 128.0);
    float rcpDirMin = 1.0 / (min(abs(dir.x), abs(dir.y)) + dirReduce);
    dir = clamp(dir * rcpDirMin, -8.0, 8.0) * InvResolution;

    float3 rgbA = 0.5 * (
        SceneTexture.SampleLevel(LinearSampler, uv + dir * (1.0 / 3.0 - 0.5), 0).rgb +
        SceneTexture.SampleLevel(LinearSampler, uv + dir * (2.0 / 3.0 - 0.5), 0).rgb);
    float3 rgbB = rgbA * 0.5 + 0.25 * (
        SceneTexture.SampleLevel(LinearSampler, uv + dir * -0.5, 0).rgb +
        SceneTexture.SampleLevel(LinearSampler, uv + dir * 0.5, 0).rgb);

    float lumaB = VirgoLuma(rgbB);
    return (lumaB < lumaMin || lumaB > lumaMax) ? rgbA : rgbB;
}

float3 SampleBloom(float2 uv)
{
    if (EnableBloom == 0 || BloomIntensity <= 0.0)
        return 0.0;

    static const float2 offsets[8] =
    {
        float2(-2.0, -2.0), float2(0.0, -2.5), float2(2.0, -2.0),
        float2(-2.5, 0.0), float2(2.5, 0.0),
        float2(-2.0, 2.0), float2(0.0, 2.5), float2(2.0, 2.0)
    };

    float3 bloom = 0.0;
    [unroll]
    for (int i = 0; i < 8; i++)
    {
        float3 s = SceneTexture.SampleLevel(LinearSampler, uv + offsets[i] * InvResolution * 2.0, 0).rgb;
        float brightness = max(s.r, max(s.g, s.b));
        float soft = saturate((brightness - BloomThreshold) / max(BloomThreshold, 0.001));
        bloom += s * soft;
    }
    return (bloom / 8.0) * BloomIntensity;
}

float4 PSMain(PSInput input) : SV_Target
{
    float3 color = SampleFxaa(input.TexCoord) + SampleBloom(input.TexCoord);

    if (EnableToneMapping != 0)
        color = VirgoAcesToneMap(color * max(Exposure, 0.01));

    float2 centered = input.TexCoord - 0.5;
    float vignette = 1.0 - dot(centered, centered) * clamp(VignetteStrength, 0.0, 1.5);
    return float4(color * max(vignette, 0.0), 1.0);
}
