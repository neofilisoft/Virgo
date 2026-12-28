cbuffer OutlineCamera : register(b0)
{
    float4x4 ViewProjection;
    float4x4 Model;
    float4 ViewportAndWidth;
};

cbuffer OutlineMaterial : register(b1)
{
    float4 Color;
    float Width;
    float DepthOffset;
    float2 OutlinePadding;
};

Texture2D OutlineWidthMap : register(t2);
SamplerState LinearSampler : register(s0);

struct VertexInput
{
    float3 Position : POSITION;
    float3 SmoothOutlineNormal : NORMAL;
    float2 TexCoord : TEXCOORD0;
};

float4 VSMain(VertexInput input) : SV_Position
{
    float4 clip = mul(ViewProjection, mul(Model, float4(input.Position, 1.0)));
    float3 n = normalize(mul((float3x3)Model, input.SmoothOutlineNormal));
    float4 viewNormal = mul(ViewProjection, float4(n, 0.0));
    float2 dir = normalize(viewNormal.xy / max(abs(viewNormal.w), 1e-5));
    float mapWidth = OutlineWidthMap.SampleLevel(LinearSampler, input.TexCoord, 0).r;
    float pixelWidth = Width * max(mapWidth, 0.0);
    clip.xy += dir * (2.0 * pixelWidth / max(ViewportAndWidth.xy, float2(1.0, 1.0))) * clip.w;
    clip.z -= DepthOffset * clip.w;
    return clip;
}
