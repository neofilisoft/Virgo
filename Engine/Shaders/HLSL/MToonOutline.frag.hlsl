cbuffer OutlineMaterial : register(b0)
{
    float4 Color;
    float Width;
    float DepthOffset;
    float2 OutlinePadding;
};

float4 PSMain() : SV_Target
{
    return Color;
}
