#include "Common.hlsli"

cbuffer MaterialConstants : register(b0)
{
    float4 AlbedoColor;
    float3 EmissiveColor;
    float Metallic;
    float Roughness;
    float4 MaterialPadding;
};

cbuffer LightConstants : register(b1)
{
    float3 LightDirections[VIRGO_MAX_LIGHTS];
    float3 LightColors[VIRGO_MAX_LIGHTS];
    int LightCount;
    float3 LightPadding;
};

cbuffer LightingConstants : register(b2)
{
    float4 CameraPosition;
    float4 AmbientColor;
    float4 ShadowParams;
    int HasShadowMap;
    int HasTexture;
    float2 LightingPadding;
};

Texture2D AlbedoTexture : register(t0);
Texture2D ShadowMap : register(t1);
SamplerState LinearSampler : register(s0);
SamplerState ShadowSampler : register(s1);

struct VertexOutput
{
    float4 Position : SV_Position;
    float3 WorldPos : TEXCOORD0;
    float3 Normal : TEXCOORD1;
    float2 TexCoord : TEXCOORD2;
    float4 LightSpacePos : TEXCOORD3;
};

float ComputeShadowFactor(float4 lightSpacePos, float3 n, float3 l)
{
    if (HasShadowMap == 0)
        return 0.0;

    float3 projCoords = lightSpacePos.xyz / max(lightSpacePos.w, 0.0001);
    projCoords = projCoords * 0.5 + 0.5;
    if (projCoords.z > 1.0 || projCoords.x < 0.0 || projCoords.x > 1.0 || projCoords.y < 0.0 || projCoords.y > 1.0)
        return 0.0;

    float bias = max(ShadowParams.x * (1.0 - dot(n, l)), ShadowParams.x * 0.25);
    float2 texelSize;
    uint shadowWidth, shadowHeight;
    ShadowMap.GetDimensions(shadowWidth, shadowHeight);
    texelSize = 1.0 / float2(max(shadowWidth, 1), max(shadowHeight, 1));

    float shadow = 0.0;
    [unroll]
    for (int x = -1; x <= 1; x++)
    {
        [unroll]
        for (int y = -1; y <= 1; y++)
        {
            float pcfDepth = ShadowMap.SampleLevel(ShadowSampler, projCoords.xy + float2(x, y) * texelSize, 0).r;
            shadow += (projCoords.z - bias > pcfDepth) ? 1.0 : 0.0;
        }
    }
    return shadow / 9.0;
}

float4 PSMain(VertexOutput input) : SV_Target
{
    float4 baseColor = AlbedoColor;
    if (HasTexture != 0)
        baseColor *= AlbedoTexture.Sample(LinearSampler, input.TexCoord);

    float3 n = VirgoSafeNormalize(input.Normal);
    float3 v = VirgoSafeNormalize(CameraPosition.xyz - input.WorldPos);
    float3 lit = AmbientColor.rgb * baseColor.rgb;

    float shininess = lerp(128.0, 8.0, saturate(Roughness));
    float specStrength = lerp(0.08, 0.9, saturate(Metallic));
    int count = clamp(LightCount, 0, VIRGO_MAX_LIGHTS);

    [loop]
    for (int i = 0; i < count; i++)
    {
        float3 l = VirgoSafeNormalize(-LightDirections[i]);
        float nDotL = max(dot(n, l), 0.0);
        float3 diffuse = baseColor.rgb * LightColors[i] * nDotL;
        float3 h = VirgoSafeNormalize(l + v);
        float spec = pow(max(dot(n, h), 0.0), shininess) * specStrength * nDotL;
        float3 specular = lerp(1.0, baseColor.rgb, Metallic) * LightColors[i] * spec;
        float shadow = (i == 0) ? ComputeShadowFactor(input.LightSpacePos, n, l) : 0.0;
        lit += (1.0 - shadow) * (diffuse + specular);
    }

    lit += EmissiveColor;
    return float4(lit, baseColor.a);
}
