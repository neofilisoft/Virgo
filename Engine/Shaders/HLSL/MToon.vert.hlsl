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
    float4 ShadowPosition : TEXCOORD3;
};

VertexOutput VSMain(VertexInput input)
{
    VertexOutput output;
    float4 world = mul(Model, float4(input.Position, 1.0));
    output.WorldPosition = world.xyz;
    output.WorldNormal = VirgoSafeNormalize(mul((float3x3)NormalMatrix, input.Normal));
    output.TexCoord = input.TexCoord;
    output.ShadowPosition = mul(LightViewProjection, world);
    output.Position = mul(ViewProjection, world);
    return output;
}
