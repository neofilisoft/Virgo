struct VertexOutput
{
    float4 Position : SV_Position;
    float2 Uv : TEXCOORD0;
};

VertexOutput VSMain(uint vertexId : SV_VertexID)
{
    VertexOutput output;
    float2 p = float2((vertexId << 1) & 2, vertexId & 2);
    output.Uv = float2(p.x, 1.0 - p.y);
    output.Position = float4(p * 2.0 - 1.0, 0.0, 1.0);
    return output;
}
