#version 450
layout(location=0) in vec3 position;
layout(location=1) in vec3 normal;
layout(location=2) in vec2 tex_coord;
layout(location=3) in vec4 tangent;
layout(set=0,binding=0,std140) uniform CameraData {
    mat4 view_projection;
    mat4 model;
    mat4 normal_matrix;
    mat4 light_view_projection;
    vec4 camera_position;
    vec4 viewport_and_outline;
} camera;
layout(location=0) out vec3 world_position;
layout(location=1) out vec3 world_normal;
layout(location=2) out vec2 uv;
layout(location=3) out vec4 shadow_position;
void main() {
    vec4 world = camera.model * vec4(position, 1.0);
    world_position = world.xyz;
    world_normal = normalize(mat3(camera.normal_matrix) * normal);
    uv = tex_coord;
    shadow_position = camera.light_view_projection * world;
    gl_Position = camera.view_projection * world;
}
