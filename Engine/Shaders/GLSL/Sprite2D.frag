#version 330 core

in vec2 vTexCoord;
in vec4 vColor;

uniform sampler2D uTexture;
uniform vec4 uFlashColor;
uniform float uFlashAmount;

out vec4 FragColor;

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
