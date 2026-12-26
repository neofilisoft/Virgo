#version 450
layout(location=0) out vec4 out_color;
layout(set=1,binding=0,std140) uniform OutlineMaterial { vec4 color; float width; float depth_offset; } material;
void main() { out_color=material.color; }
