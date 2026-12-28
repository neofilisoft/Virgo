#include "Common.hlsli"

cbuffer PbrCamera : register(b0)
{
    float4x4 ViewProjection;
    float4x4 Model;
    float4x4 NormalMatrix;
    float4 CameraPosition;
};

cbuffer PbrLight : register(b1)
{
    float4 Direction;
    float4 ColorIntensity;
};

cbuffer PbrMaterial : register(b2)
{
    float4 BaseColorFactor;
    float4 EmissiveFactor;
    float4 Factors;
};

Texture2D BaseColorTexture : register(t3);
Texture2D MetallicRoughnessTexture : register(t4);
Texture2D NormalTexture : register(t5);
Texture2D OcclusionTexture : register(t6);
Texture2D EmissiveTexture : register(t7);
TextureCube DiffuseIrradiance : register(t8);
TextureCube PrefilteredEnvironment : register(t9);
Texture2D BrdfLut : register(t10);
SamplerState LinearSampler : register(s0);

struct VertexOutput
{
    float4 Position : SV_Position;
    float3 WorldPosition : TEXCOORD0;
    float3 WorldNormal : TEXCOORD1;
    float2 TexCoord : TEXCOORD2;
    float4 WorldTangent : TEXCOORD3;
    float3 ViewNormal : TEXCOORD4;
    float4 ShadowPosition : TEXCOORD5;
};

float DistributionGgx(float3 n, float3 h, float roughness)
{
    float a = roughness * roughness;
    float a2 = a * a;
    float nDotH = max(dot(n, h), 0.0);
    float d = nDotH * nDotH * (a2 - 1.0) + 1.0;
    return a2 / max(VIRGO_PI * d * d, 0.000001);
}

float GeometrySchlickGgx(float nDotV, float roughness)
{
    float r = roughness + 1.0;
    float k = r * r / 8.0;
    return nDotV / max(nDotV * (1.0 - k) + k, 0.000001);
}

float GeometrySmith(float3 n, float3 v, float3 l, float roughness)
{
    return GeometrySchlickGgx(max(dot(n, v), 0.0), roughness) *
           GeometrySchlickGgx(max(dot(n, l), 0.0), roughness);
}

float3 FresnelSchlick(float cosine, float3 f0)
{
    return f0 + (1.0 - f0) * pow(saturate(1.0 - cosine), 5.0);
}

float4 PSMain(VertexOutput input) : SV_Target
{
    float4 base = BaseColorTexture.Sample(LinearSampler, input.TexCoord) * BaseColorFactor;
    float4 mr = MetallicRoughnessTexture.Sample(LinearSampler, input.TexCoord);
    float metallic = saturate(Factors.x * mr.b);
    float roughness = clamp(Factors.y * mr.g, 0.045, 1.0);
    float aoStrength = saturate(Factors.z);

    float3 n = VirgoSafeNormalize(input.WorldNormal);
    float3 t = VirgoSafeNormalize(input.WorldTangent.xyz - n * dot(n, input.WorldTangent.xyz));
    float3 b = normalize(cross(n, t)) * input.WorldTangent.w;
    float3 sampledNormal = NormalTexture.Sample(LinearSampler, input.TexCoord).xyz * 2.0 - 1.0;
    n = VirgoSafeNormalize(mul(sampledNormal, float3x3(t, b, n)));

    float3 v = VirgoSafeNormalize(CameraPosition.xyz - input.WorldPosition);
    float3 l = VirgoSafeNormalize(-Direction.xyz);
    float3 h = VirgoSafeNormalize(v + l);

    float3 f0 = lerp(float3(0.04, 0.04, 0.04), base.rgb, metallic);
    float3 f = FresnelSchlick(max(dot(h, v), 0.0), f0);
    float ndf = DistributionGgx(n, h, roughness);
    float g = GeometrySmith(n, v, l, roughness);
    float3 specular = (ndf * g * f) / max(4.0 * max(dot(n, v), 0.0) * max(dot(n, l), 0.0), 0.0001);
    float3 kd = (1.0 - f) * (1.0 - metallic);
    float nDotL = max(dot(n, l), 0.0);
    float3 direct = (kd * base.rgb / VIRGO_PI + specular) * nDotL * ColorIntensity.rgb * ColorIntensity.w;

    float3 reflected = reflect(-v, n);
    float2 brdf = BrdfLut.Sample(LinearSampler, float2(max(dot(n, v), 0.0), roughness)).rg;
    float3 ambientDiffuse = DiffuseIrradiance.Sample(LinearSampler, n).rgb * base.rgb * (1.0 - metallic);
    float3 ambientSpecular = PrefilteredEnvironment.SampleLevel(LinearSampler, reflected, roughness * Factors.w).rgb * (f * brdf.x + brdf.y);

    float ao = lerp(1.0, OcclusionTexture.Sample(LinearSampler, input.TexCoord).r, aoStrength);
    float3 emissive = EmissiveTexture.Sample(LinearSampler, input.TexCoord).rgb * EmissiveFactor.rgb;
    float3 hdr = direct + (ambientDiffuse + ambientSpecular) * ao + emissive;
    return float4(hdr, base.a);
}
