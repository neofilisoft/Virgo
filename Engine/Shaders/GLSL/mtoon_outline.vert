#version 450
layout(location=0) in vec3 position;
layout(location=1) in vec3 smooth_outline_normal;
layout(location=2) in vec2 tex_coord;
layout(set=0,binding=0,std140) uniform OutlineCamera { mat4 view_projection; mat4 model; vec4 viewport_and_width; } camera;
layout(set=1,binding=0,std140) uniform OutlineMaterial { vec4 color; float width; float depth_offset; } material;
layout(set=1,binding=1) uniform sampler2D outline_width_map;
void main() {
    vec4 clip=camera.view_projection*camera.model*vec4(position,1.0);
    vec3 n=normalize(mat3(camera.model)*smooth_outline_normal);
    vec4 view_n=camera.view_projection*vec4(n,0.0);
    vec2 dir=normalize(view_n.xy/max(abs(view_n.w),1e-5));
    float map_width=texture(outline_width_map,tex_coord).r;
    float pixel_width=material.width*max(map_width,0.0);
    clip.xy+=dir*(2.0*pixel_width/max(camera.viewport_and_width.xy,vec2(1.0)))*clip.w;
    clip.z-=material.depth_offset*clip.w;
    gl_Position=clip;
}
