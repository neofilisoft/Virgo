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

struct VertexInput
{
    float3 Position : POSITION;
    float4 BoneIndices : BLENDINDICES;
    float4 BoneWeights : BLENDWEIGHT;
};

float4 VSMain(VertexInput input) : SV_Position
{
    float4 localPos = float4(input.Position, 1.0);

    if (UseSkinning != 0)
    {
        int4 indices = clamp((int4)input.BoneIndices, 0, VIRGO_MAX_BONES - 1);
        float4x4 skin = Bones[indices.x] * input.BoneWeights.x
                      + Bones[indices.y] * input.BoneWeights.y
                      + Bones[indices.z] * input.BoneWeights.z
                      + Bones[indices.w] * input.BoneWeights.w;
        localPos = mul(skin, localPos);
    }

    return mul(LightViewProjection, mul(World, localPos));
}
