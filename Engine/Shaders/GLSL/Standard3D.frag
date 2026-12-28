#version 450 core

layout(location = 0) in vec3 vWorldPos;
layout(location = 1) in vec3 vNormal;
layout(location = 2) in vec2 vTexCoord;
layout(location = 3) in vec4 vLightSpacePos;

layout(location = 0) uniform vec4 uAlbedoColor;
layout(location = 1) uniform vec3 uEmissiveColor;
layout(location = 2) uniform float uMetallic;
layout(location = 3) uniform float uRoughness;
layout(location = 4) uniform int uHasTexture;
layout(binding = 0) uniform sampler2D uAlbedoTex;

layout(location = 5) uniform int uHasShadowMap;
layout(binding = 1) uniform sampler2D uShadowMap;
layout(location = 6) uniform float uShadowBias;

layout(location = 7) uniform vec3 uCameraPos;
layout(location = 8) uniform vec3 uAmbientColor;
layout(location = 9) uniform int uLightCount;
layout(location = 10) uniform vec3 uLightDirs[4];
layout(location = 14) uniform vec3 uLightColors[4];

layout(location = 0) out vec4 FragColor;

float ComputeShadowFactor(vec4 lightSpacePos, vec3 N, vec3 L)
{
    if (uHasShadowMap == 0)
        return 0.0;

    vec3 projCoords = lightSpacePos.xyz / max(lightSpacePos.w, 0.0001);
    projCoords = projCoords * 0.5 + 0.5;
    if (projCoords.z > 1.0 || projCoords.x < 0.0 || projCoords.x > 1.0 || projCoords.y < 0.0 || projCoords.y > 1.0)
        return 0.0;

    float bias = max(uShadowBias * (1.0 - dot(N, L)), uShadowBias * 0.25);
    vec2 texelSize = 1.0 / vec2(textureSize(uShadowMap, 0));
    float shadow = 0.0;
    for (int x = -1; x <= 1; x++)
    {
        for (int y = -1; y <= 1; y++)
        {
            float pcfDepth = texture(uShadowMap, projCoords.xy + vec2(x, y) * texelSize).r;
            shadow += (projCoords.z - bias > pcfDepth) ? 1.0 : 0.0;
        }
    }
    return shadow / 9.0;
}

void main()
{
    vec4 baseColor = uAlbedoColor;
    if (uHasTexture != 0)
    {
        baseColor *= texture(uAlbedoTex, vTexCoord);
    }

    vec3 N = normalize(vNormal);
    vec3 V = normalize(uCameraPos - vWorldPos);
    vec3 lit = uAmbientColor * baseColor.rgb;

    float shininess = mix(128.0, 8.0, clamp(uRoughness, 0.0, 1.0));
    float specStrength = mix(0.08, 0.9, clamp(uMetallic, 0.0, 1.0));

    int count = clamp(uLightCount, 0, 4);
    for (int i = 0; i < count; i++)
    {
        vec3 L = normalize(-uLightDirs[i]);
        float NdotL = max(dot(N, L), 0.0);
        vec3 diffuse = baseColor.rgb * uLightColors[i] * NdotL;

        vec3 H = normalize(L + V);
        float spec = pow(max(dot(N, H), 0.0), shininess) * specStrength * NdotL;
        vec3 specular = mix(vec3(1.0), baseColor.rgb, uMetallic) * uLightColors[i] * spec;

        float shadow = (i == 0) ? ComputeShadowFactor(vLightSpacePos, N, L) : 0.0;
        lit += (1.0 - shadow) * (diffuse + specular);
    }

    lit += uEmissiveColor;
    FragColor = vec4(lit, baseColor.a);
}
