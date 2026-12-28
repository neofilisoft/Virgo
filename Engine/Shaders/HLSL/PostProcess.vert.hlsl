struct PSInput
{
    float4 Position : SV_Position;
    float2 TexCoord : TEXCOORD0;
};

PSInput VSMain(uint vertexId : SV_VertexID)
{
    PSInput output;
    float2 corner = float2((vertexId << 1) & 2, vertexId & 2);
    output.TexCoord = float2(corner.x, 1.0 - corner.y);
    output.Position = float4(corner * 2.0 - 1.0, 0.0, 1.0);
    return output;
}
