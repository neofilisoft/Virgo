#version 450
layout(location = 0) in vec3 position;
layout(location = 1) in vec3 normal;
layout(set = 0, binding = 0, std140) uniform CameraData {
    mat4 view_projection;
    mat4 model;
    mat4 normal_matrix;
} camera;
layout(location = 0) out vec3 world_normal;
layout(location = 1) out vec3 world_position;
void main() {
    vec4 world = camera.model * vec4(position, 1.0);
    world_position = world.xyz;
    world_normal = normalize(mat3(camera.normal_matrix) * normal);
    gl_Position = camera.view_projection * world;
}
