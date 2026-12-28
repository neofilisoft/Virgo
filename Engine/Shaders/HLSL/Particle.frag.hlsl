cbuffer ParticleConstants : register(b0)
{
    int UseSoftCircle;
    float3 ParticlePadding;
};

struct PSInput
{
    float4 Position : SV_Position;
    float2 TexCoord : TEXCOORD0;
    float4 Color : COLOR0;
};

float4 PSMain(PSInput input) : SV_Target
{
    float alpha = input.Color.a;
    if (UseSoftCircle != 0)
    {
        float2 centered = input.TexCoord * 2.0 - 1.0;
        float distSq = dot(centered, centered);
        clip(1.0 - distSq);
        alpha *= (1.0 - distSq);
    }
    return float4(input.Color.rgb, alpha);
}
