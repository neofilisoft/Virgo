cbuffer SpriteConstants : register(b0)
{
    float4 FlashColor;
    float FlashAmount;
    float3 SpritePadding;
};

Texture2D SpriteTexture : register(t0);
SamplerState LinearSampler : register(s0);

struct PSInput
{
    float4 Position : SV_Position;
    float2 TexCoord : TEXCOORD0;
    float4 Color : COLOR0;
};

float4 PSMain(PSInput input) : SV_Target
{
    float4 texel = SpriteTexture.Sample(LinearSampler, input.TexCoord) * input.Color;
    clip(texel.a - 0.001);
    float3 finalRgb = lerp(texel.rgb, FlashColor.rgb, saturate(FlashAmount));
    return float4(finalRgb, texel.a);
}
