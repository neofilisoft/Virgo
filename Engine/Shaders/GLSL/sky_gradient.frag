#version 450
layout(location = 0) in vec2 uv;
layout(set = 0, binding = 0, std140) uniform SkySettings {
    vec4 top_color;
    vec4 bottom_color;
    vec4 gradient_settings;
} sky;
layout(location = 0) out vec4 out_color;
void main() {
    float t = pow(clamp(uv.y, 0.0, 1.0), max(sky.gradient_settings.x, 0.001));
    out_color = vec4(mix(sky.bottom_color.rgb, sky.top_color.rgb, t), 1.0);
}
