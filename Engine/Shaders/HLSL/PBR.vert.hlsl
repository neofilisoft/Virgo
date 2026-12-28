#include "Common.hlsli"

cbuffer PbrCamera : register(b0)
{
    float4x4 ViewProjection;
    float4x4 Model;
    float4x4 NormalMatrix;
    float4x4 View;
    float4 CameraPosition;
    float4 ViewportOutlineWidth;
};

cbuffer PbrShadowCamera : register(b1)
{
    float4x4 LightViewProjection;
};

struct VertexInput
{
    float3 Position : POSITION;
    float3 Normal : NORMAL;
    float2 TexCoord : TEXCOORD0;
    float4 Tangent : TANGENT;
};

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

VertexOutput VSMain(VertexInput input)
{
    VertexOutput output;
    float4 world = mul(Model, float4(input.Position, 1.0));
    output.WorldPosition = world.xyz;
    output.WorldNormal = VirgoSafeNormalize(mul((float3x3)NormalMatrix, input.Normal));
    output.WorldTangent = float4(VirgoSafeNormalize(mul((float3x3)Model, input.Tangent.xyz)), input.Tangent.w);
    output.ViewNormal = VirgoSafeNormalize(mul((float3x3)View, output.WorldNormal));
    output.ShadowPosition = mul(LightViewProjection, world);
    output.TexCoord = input.TexCoord;
    output.Position = mul(ViewProjection, world);
    return output;
}
