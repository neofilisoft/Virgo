#version 450
layout(location=0) in vec3 position;
layout(set=0,binding=0,std140) uniform ShadowData { mat4 light_view_projection; mat4 model; } shadow_data;
void main() { gl_Position=shadow_data.light_view_projection*shadow_data.model*vec4(position,1.0); }
