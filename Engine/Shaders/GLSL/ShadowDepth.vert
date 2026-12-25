#version 450 core

layout(location = 0) in vec3 aPosition;
layout(location = 3) in vec4 aBoneIndices;
layout(location = 4) in vec4 aBoneWeights;

uniform mat4 uWorld;
uniform mat4 uLightViewProj;
uniform int uUseSkinning;
uniform mat4 uBoneMatrices[64];

void main()
{
    vec4 localPos = vec4(aPosition, 1.0);
    if (uUseSkinning != 0)
    {
        ivec4 idx = clamp(ivec4(aBoneIndices), ivec4(0), ivec4(63));
        mat4 skinMat =
            uBoneMatrices[idx.x] * aBoneWeights.x +
            uBoneMatrices[idx.y] * aBoneWeights.y +
            uBoneMatrices[idx.z] * aBoneWeights.z +
            uBoneMatrices[idx.w] * aBoneWeights.w;
        localPos = skinMat * localPos;
    }

    gl_Position = uLightViewProj * uWorld * localPos;
}
