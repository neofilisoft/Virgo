#version 450
layout(location = 0) in vec3 world_position;
layout(location = 1) in vec3 world_normal;
layout(location = 2) in vec2 uv;
layout(location = 3) in vec4 world_tangent;
layout(set = 0, binding = 0, std140) uniform CameraData {
    mat4 view_projection;
    mat4 model;
    mat4 normal_matrix;
    vec4 camera_position;
} camera;
layout(set = 0, binding = 1, std140) uniform DirectLight {
    vec4 direction;
    vec4 color_intensity;
} light_source;
layout(set = 1, binding = 0, std140) uniform PbrMaterial {
    vec4 base_color_factor;
    vec4 emissive_factor;
    vec4 factors;
} material;
layout(set = 1, binding = 1) uniform sampler2D base_color_texture;
layout(set = 1, binding = 2) uniform sampler2D metallic_roughness_texture;
layout(set = 1, binding = 3) uniform sampler2D normal_texture;
layout(set = 1, binding = 4) uniform sampler2D occlusion_texture;
layout(set = 1, binding = 5) uniform sampler2D emissive_texture;
layout(set = 1, binding = 6) uniform samplerCube diffuse_irradiance;
layout(set = 1, binding = 7) uniform samplerCube prefiltered_environment;
layout(set = 1, binding = 8) uniform sampler2D brdf_lut;
layout(location = 0) out vec4 out_color;
const float PI = 3.14159265359;
float distribution_ggx(vec3 n, vec3 h, float roughness) {
    float a = roughness * roughness;
    float a2 = a * a;
    float nh = max(dot(n, h), 0.0);
    float d = nh * nh * (a2 - 1.0) + 1.0;
    return a2 / max(PI * d * d, 0.000001);
}
float geometry_schlick_ggx(float nv, float roughness) {
    float r = roughness + 1.0;
    float k = r * r / 8.0;
    return nv / max(nv * (1.0 - k) + k, 0.000001);
}
float geometry_smith(vec3 n, vec3 v, vec3 l, float roughness) {
    return geometry_schlick_ggx(max(dot(n, v), 0.0), roughness) *
           geometry_schlick_ggx(max(dot(n, l), 0.0), roughness);
}
vec3 fresnel_schlick(float cosine, vec3 f0) {
    return f0 + (1.0 - f0) * pow(clamp(1.0 - cosine, 0.0, 1.0), 5.0);
}
void main() {
    vec4 base = texture(base_color_texture, uv) * material.base_color_factor;
    vec4 mr = texture(metallic_roughness_texture, uv);
    float metallic = clamp(material.factors.x * mr.b, 0.0, 1.0);
    float roughness = clamp(material.factors.y * mr.g, 0.045, 1.0);
    float ao_strength = clamp(material.factors.z, 0.0, 1.0);
    vec3 n = normalize(world_normal);
    vec3 t = normalize(world_tangent.xyz - n * dot(n, world_tangent.xyz));
    vec3 b = normalize(cross(n, t)) * world_tangent.w;
    vec3 sampled_normal = texture(normal_texture, uv).xyz * 2.0 - 1.0;
    n = normalize(mat3(t, b, n) * sampled_normal);
    vec3 v = normalize(camera.camera_position.xyz - world_position);
    vec3 l = normalize(-light_source.direction.xyz);
    vec3 h = normalize(v + l);
    vec3 f0 = mix(vec3(0.04), base.rgb, metallic);
    vec3 f = fresnel_schlick(max(dot(h, v), 0.0), f0);
    float ndf = distribution_ggx(n, h, roughness);
    float g = geometry_smith(n, v, l, roughness);
    vec3 specular = (ndf * g * f) / max(4.0 * max(dot(n, v), 0.0) * max(dot(n, l), 0.0), 0.0001);
    vec3 kd = (1.0 - f) * (1.0 - metallic);
    float nl = max(dot(n, l), 0.0);
    vec3 direct = (kd * base.rgb / PI + specular) * nl * light_source.color_intensity.rgb * light_source.color_intensity.w;
    vec3 reflected = reflect(-v, n);
    vec2 brdf = texture(brdf_lut, vec2(max(dot(n, v), 0.0), roughness)).rg;
    vec3 ambient_diffuse = texture(diffuse_irradiance, n).rgb * base.rgb * (1.0 - metallic);
    vec3 ambient_specular = textureLod(prefiltered_environment, reflected, roughness * material.factors.w).rgb * (f * brdf.x + brdf.y);
    float ao = mix(1.0, texture(occlusion_texture, uv).r, ao_strength);
    vec3 emissive = texture(emissive_texture, uv).rgb * material.emissive_factor.rgb;
    vec3 hdr = (direct + (ambient_diffuse + ambient_specular) * ao + emissive);
    out_color = vec4(hdr, base.a);
}
