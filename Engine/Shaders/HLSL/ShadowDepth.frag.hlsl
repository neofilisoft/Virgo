struct PSInput
{
    float4 Position : SV_Position;
};

void PSMain(PSInput input)
{
    // Depth is written automatically to the shadow map depth attachment.
}
