#version 450 core

layout(location = 0) in vec2 vTexCoord;
layout(location = 1) in vec4 vColor;

layout(binding = 0) uniform sampler2D uTexture;
layout(location = 0) uniform vec4 uFlashColor;
layout(location = 1) uniform float uFlashAmount;

layout(location = 0) out vec4 FragColor;

void main()
{
    vec4 texel = texture(uTexture, vTexCoord) * vColor;
    if (texel.a <= 0.001)
    {
        discard;
    }
    vec3 finalRgb = mix(texel.rgb, uFlashColor.rgb, clamp(uFlashAmount, 0.0, 1.0));
    FragColor = vec4(finalRgb, texel.a);
}
