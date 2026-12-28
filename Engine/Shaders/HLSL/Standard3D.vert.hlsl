#include "Common.hlsli"

cbuffer MeshConstants : register(b0)
{
    float4x4 World;
    float4x4 LightViewProjection;
    int UseSkinning;
    float3 MeshPadding;
};

cbuffer BoneMatrices : register(b1)
{
    float4x4 Bones[VIRGO_MAX_BONES];
};

cbuffer FrameConstants : register(b2)
{
    float4x4 View;
    float4x4 Projection;
    float4 CameraPosition;
    float4 AmbientColor;
    int LightCount;
    float3 FramePadding;
};

struct VertexInput
{
    float3 Position : POSITION;
    float3 Normal : NORMAL;
    float2 TexCoord : TEXCOORD0;
    float4 BoneIndices : BLENDINDICES;
    float4 BoneWeights : BLENDWEIGHT;
};

struct VertexOutput
{
    float4 Position : SV_Position;
    float3 WorldPos : TEXCOORD0;
    float3 Normal : TEXCOORD1;
    float2 TexCoord : TEXCOORD2;
    float4 LightSpacePos : TEXCOORD3;
};

float4x4 VirgoBuildSkinMatrix(int4 indices, float4 weights)
{
    indices = clamp(indices, 0, VIRGO_MAX_BONES - 1);
    float4x4 skin = Bones[indices.x] * weights.x
                  + Bones[indices.y] * weights.y
                  + Bones[indices.z] * weights.z
                  + Bones[indices.w] * weights.w;
    return skin;
}

VertexOutput VSMain(VertexInput input)
{
    VertexOutput output;
    float4 localPos = float4(input.Position, 1.0);
    float3 localNormal = input.Normal;

    if (UseSkinning != 0)
    {
        float4x4 skin = VirgoBuildSkinMatrix((int4)input.BoneIndices, input.BoneWeights);
        localPos = mul(skin, localPos);
        localNormal = mul((float3x3)skin, localNormal);
    }

    float4 worldPos = mul(World, localPos);
    output.WorldPos = worldPos.xyz;
    output.Normal = VirgoSafeNormalize(mul((float3x3)World, localNormal));
    output.TexCoord = input.TexCoord;
    output.LightSpacePos = mul(LightViewProjection, worldPos);
    output.Position = mul(Projection, mul(View, worldPos));
    return output;
}
