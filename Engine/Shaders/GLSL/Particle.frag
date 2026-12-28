#version 450 core

layout(location = 0) in vec2 vTexCoord;
layout(location = 1) in vec4 vColor;

layout(location = 0) uniform int uUseSoftCircle;

layout(location = 0) out vec4 FragColor;

void main()
{
    float alpha = vColor.a;
    if (uUseSoftCircle != 0)
    {
        vec2 centered = vTexCoord * 2.0 - 1.0;
        float distSq = dot(centered, centered);
        if (distSq > 1.0)
        {
            discard;
        }
        alpha *= (1.0 - distSq);
    }
    FragColor = vec4(vColor.rgb, alpha);
}
