#version 450
layout(location=0) in vec3 world_position;
layout(location=1) in vec3 world_normal;
layout(location=2) in vec2 uv;
layout(location=3) in vec4 shadow_position;
layout(set=0,binding=0,std140) uniform CameraData {
    mat4 view_projection;
    mat4 model;
    mat4 normal_matrix;
    mat4 light_view_projection;
    vec4 camera_position;
    vec4 viewport_and_outline;
} camera;
layout(set=0,binding=1,std140) uniform DirectLight { vec4 direction; vec4 color_intensity; } light_source;
layout(set=0,binding=2) uniform sampler2D shadow_map;
layout(set=1,binding=0,std140) uniform MToonMaterial {
    vec4 base_color_factor;
    vec4 shade_color_factor;
    vec4 emissive_factor;
    vec4 rim_color_factor;
    vec4 shading_parameters; // x: shift, y: shadingToony, z: GI equalization, w: rim power
    vec4 rim_parameters; // x: rim lift, y: rim mix, z: matcap mix, w: unused
} material;
layout(set=1,binding=1) uniform sampler2D base_color_texture;
layout(set=1,binding=2) uniform sampler2D shade_color_texture;
layout(set=1,binding=3) uniform sampler2D matcap_texture;
layout(location=0) out vec4 out_color;
float visibility(vec3 n, vec3 l) {
    if (shadow_position.w <= 0.0) return 1.0;
    vec3 p = shadow_position.xyz / shadow_position.w;
    vec2 suv = p.xy * 0.5 + 0.5;
    if (any(lessThan(suv,vec2(0.0))) || any(greaterThan(suv,vec2(1.0))) || p.z < 0.0 || p.z > 1.0) return 1.0;
    float bias = max(0.0005 * (1.0-dot(n,l)),0.00005);
    vec2 texel = 1.0/vec2(textureSize(shadow_map,0));
    float result = 0.0;
    for(int y=-1;y<=1;y++) for(int x=-1;x<=1;x++) result += p.z-bias <= texture(shadow_map,suv+vec2(x,y)*texel).r ? 1.0 : 0.0;
    return result/9.0;
}
void main() {
    vec4 base = texture(base_color_texture,uv)*material.base_color_factor;
    vec3 shade = texture(shade_color_texture,uv).rgb*material.shade_color_factor.rgb;
    vec3 n=normalize(world_normal), l=normalize(-light_source.direction.xyz);
    vec3 v=normalize(camera.camera_position.xyz-world_position);
    float ndotl=max(dot(n,l),0.0);
    float shadow=visibility(n,l);
    float shift=material.shading_parameters.x;
    float toony=clamp(material.shading_parameters.y,0.0,1.0);
    float threshold=clamp(0.5-shift*0.5,0.0,1.0);
    float softness=max((1.0-toony)*0.25,0.002);
    float lit=smoothstep(threshold-softness,threshold+softness,ndotl*shadow);
    vec3 color=mix(shade,base.rgb,lit)*light_source.color_intensity.rgb*light_source.color_intensity.w;
    float rim=pow(clamp(1.0-max(dot(n,v),0.0)+material.rim_parameters.x,0.0,1.0),max(material.shading_parameters.w,0.01));
    color=mix(color,color+texture(matcap_texture,n.xy*0.5+0.5).rgb,clamp(material.rim_parameters.z,0.0,1.0));
    color+=material.rim_color_factor.rgb*rim*clamp(material.rim_parameters.y,0.0,1.0)+material.emissive_factor.rgb;
    out_color=vec4(color,base.a);
}
