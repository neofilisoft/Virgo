#include "Common.hlsli"

cbuffer MToonCamera : register(b0)
{
    float4x4 ViewProjection;
    float4x4 Model;
    float4x4 NormalMatrix;
    float4x4 LightViewProjection;
    float4 CameraPosition;
    float4 ViewportAndOutline;
};

cbuffer MToonLight : register(b1)
{
    float4 LightDirection;
    float4 LightColorIntensity;
};

cbuffer MToonMaterial : register(b3)
{
    float4 BaseColorFactor;
    float4 ShadeColorFactor;
    float4 EmissiveFactor;
    float4 RimColorFactor;
    float4 ShadingParameters;
    float4 RimParameters;
};

Texture2D ShadowMap : register(t2);
Texture2D BaseColorTexture : register(t4);
Texture2D ShadeColorTexture : register(t5);
Texture2D MatcapTexture : register(t6);
SamplerState LinearSampler : register(s0);
SamplerState ShadowSampler : register(s1);

struct VertexOutput
{
    float4 Position : SV_Position;
    float3 WorldPosition : TEXCOORD0;
    float3 WorldNormal : TEXCOORD1;
    float2 TexCoord : TEXCOORD2;
    float4 ShadowPosition : TEXCOORD3;
};

float Visibility(float4 shadowPosition, float3 n, float3 l)
{
    if (shadowPosition.w <= 0.0)
        return 1.0;

    float3 p = shadowPosition.xyz / shadowPosition.w;
    float2 suv = p.xy * 0.5 + 0.5;
    if (any(suv < 0.0) || any(suv > 1.0) || p.z < 0.0 || p.z > 1.0)
        return 1.0;

    float bias = max(0.0005 * (1.0 - dot(n, l)), 0.00005);
    uint shadowWidth, shadowHeight;
    ShadowMap.GetDimensions(shadowWidth, shadowHeight);
    float2 texel = 1.0 / float2(max(shadowWidth, 1), max(shadowHeight, 1));

    float result = 0.0;
    [unroll]
    for (int y = -1; y <= 1; y++)
    {
        [unroll]
        for (int x = -1; x <= 1; x++)
        {
            float depth = ShadowMap.SampleLevel(ShadowSampler, suv + float2(x, y) * texel, 0).r;
            result += (p.z - bias <= depth) ? 1.0 : 0.0;
        }
    }
    return result / 9.0;
}

float4 PSMain(VertexOutput input) : SV_Target
{
    float4 base = BaseColorTexture.Sample(LinearSampler, input.TexCoord) * BaseColorFactor;
    float3 shade = ShadeColorTexture.Sample(LinearSampler, input.TexCoord).rgb * ShadeColorFactor.rgb;
    float3 n = VirgoSafeNormalize(input.WorldNormal);
    float3 l = VirgoSafeNormalize(-LightDirection.xyz);
    float3 v = VirgoSafeNormalize(CameraPosition.xyz - input.WorldPosition);
    float nDotL = max(dot(n, l), 0.0);
    float shadow = Visibility(input.ShadowPosition, n, l);
    float shift = ShadingParameters.x;
    float toony = saturate(ShadingParameters.y);
    float threshold = saturate(0.5 - shift * 0.5);
    float softness = max((1.0 - toony) * 0.25, 0.002);
    float lit = smoothstep(threshold - softness, threshold + softness, nDotL * shadow);
    float3 color = lerp(shade, base.rgb, lit) * LightColorIntensity.rgb * LightColorIntensity.w;
    float rim = pow(saturate(1.0 - max(dot(n, v), 0.0) + RimParameters.x), max(ShadingParameters.w, 0.01));
    color = lerp(color, color + MatcapTexture.Sample(LinearSampler, n.xy * 0.5 + 0.5).rgb, saturate(RimParameters.z));
    color += RimColorFactor.rgb * rim * saturate(RimParameters.y) + EmissiveFactor.rgb;
    return float4(color, base.a);
}
