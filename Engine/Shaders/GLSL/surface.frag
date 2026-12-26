#version 450
layout(location = 0) in vec3 world_normal;
layout(location = 1) in vec3 world_position;
layout(set = 0, binding = 1, std140) uniform SurfaceMaterial {
    vec4 base_color;
    vec4 factors;
    vec4 light_direction_intensity;
    vec4 ambient_color;
} material;
layout(location = 0) out vec4 color;
void main() {
    vec3 n = normalize(world_normal);
    vec3 l = normalize(-material.light_direction_intensity.xyz);
    float ndotl = max(dot(n, l), 0.0);
    vec3 diffuse = material.base_color.rgb * (material.ambient_color.rgb + ndotl * material.light_direction_intensity.w);
    color = vec4(diffuse, material.base_color.a);
}
