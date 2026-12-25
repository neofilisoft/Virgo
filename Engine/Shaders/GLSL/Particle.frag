#version 450 core

in vec2 vTexCoord;
in vec4 vColor;

uniform int uUseSoftCircle;

out vec4 FragColor;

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
