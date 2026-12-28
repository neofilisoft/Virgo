#version 450 core

layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec2 aTexCoord;
layout(location = 3) in vec4 aBoneIndices;
layout(location = 4) in vec4 aBoneWeights;

layout(location = 0) uniform mat4 uWorld;
layout(location = 1) uniform mat4 uView;
layout(location = 2) uniform mat4 uProjection;
layout(location = 3) uniform mat4 uLightViewProj;

layout(location = 4) uniform int uUseSkinning;
layout(location = 5) uniform mat4 uBoneMatrices[64];

layout(location = 0) out vec3 vWorldPos;
layout(location = 1) out vec3 vNormal;
layout(location = 2) out vec2 vTexCoord;
layout(location = 3) out vec4 vLightSpacePos;

void main()
{
    vec4 localPos = vec4(aPosition, 1.0);
    vec3 localNormal = aNormal;

    if (uUseSkinning != 0)
    {
        ivec4 idx = clamp(ivec4(aBoneIndices), ivec4(0), ivec4(63));
        mat4 skinMat =
            uBoneMatrices[idx.x] * aBoneWeights.x +
            uBoneMatrices[idx.y] * aBoneWeights.y +
            uBoneMatrices[idx.z] * aBoneWeights.z +
            uBoneMatrices[idx.w] * aBoneWeights.w;

        localPos = skinMat * localPos;
        localNormal = mat3(skinMat) * localNormal;
    }

    vec4 worldPos = uWorld * localPos;
    vWorldPos = worldPos.xyz;
    mat3 normalMat = transpose(inverse(mat3(uWorld)));
    vec3 transformedNormal = normalMat * localNormal;
    vNormal = length(transformedNormal) > 1e-6 ? normalize(transformedNormal) : vec3(0.0, 1.0, 0.0);
    vTexCoord = aTexCoord;
    vLightSpacePos = uLightViewProj * worldPos;
    gl_Position = uProjection * uView * worldPos;
}
