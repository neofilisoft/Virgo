cbuffer SkySettings : register(b0)
{
    float4 TopColor;
    float4 BottomColor;
    float4 GradientSettings;
};

struct PSInput
{
    float4 Position : SV_Position;
    float2 Uv : TEXCOORD0;
};

float4 PSMain(PSInput input) : SV_Target
{
    float t = pow(saturate(input.Uv.y), max(GradientSettings.x, 0.001));
    return float4(lerp(BottomColor.rgb, TopColor.rgb, t), 1.0);
}
