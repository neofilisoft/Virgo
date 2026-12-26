#version 450
layout(location = 0) in vec3 position;
layout(location = 1) in vec3 normal;
layout(location = 2) in vec2 tex_coord;
layout(location = 3) in vec4 tangent;
layout(set = 0, binding = 0, std140) uniform CameraData {
    mat4 view_projection;
    mat4 model;
    mat4 normal_matrix;
    mat4 view;
    vec4 camera_position;
    vec4 viewport_outline_width;
} camera;
layout(location = 0) out vec3 world_position;
layout(location = 1) out vec3 world_normal;
layout(location = 2) out vec2 uv;
layout(location = 3) out vec4 world_tangent;
layout(location = 4) out vec3 view_normal;
layout(location = 5) out vec4 shadow_position;
layout(set = 0, binding = 1, std140) uniform ShadowCamera {
    mat4 light_view_projection;
} shadow_camera;
void main() {
    vec4 world = camera.model * vec4(position, 1.0);
    world_position = world.xyz;
    world_normal = normalize(mat3(camera.normal_matrix) * normal);
    world_tangent = vec4(normalize(mat3(camera.model) * tangent.xyz), tangent.w);
    view_normal = normalize(mat3(camera.view) * world_normal);
    shadow_position = shadow_camera.light_view_projection * world;
    uv = tex_coord;
    gl_Position = camera.view_projection * world;
}
