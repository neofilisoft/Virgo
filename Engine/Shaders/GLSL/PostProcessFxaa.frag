#version 450 core

layout(location = 0) in vec2 vTexCoord;

layout(binding = 0) uniform sampler2D uSceneTex;
uniform vec2 uInvResolution;
uniform int uEnableFxaa;
uniform int uEnableBloom;
uniform float uBloomThreshold;
uniform float uBloomIntensity;
uniform int uEnableToneMapping;
uniform float uExposure;
uniform float uVignetteStrength;

layout(location = 0) out vec4 FragColor;

float Luma(vec3 rgb)
{
    return dot(rgb, vec3(0.299, 0.587, 0.114));
}

vec3 SampleFxaa(vec2 uv)
{
    vec3 rgbM  = texture(uSceneTex, uv).rgb;
    if (uEnableFxaa == 0)
        return rgbM;

    vec3 rgbNW = texture(uSceneTex, uv + vec2(-1.0, -1.0) * uInvResolution).rgb;
    vec3 rgbNE = texture(uSceneTex, uv + vec2( 1.0, -1.0) * uInvResolution).rgb;
    vec3 rgbSW = texture(uSceneTex, uv + vec2(-1.0,  1.0) * uInvResolution).rgb;
    vec3 rgbSE = texture(uSceneTex, uv + vec2( 1.0,  1.0) * uInvResolution).rgb;

    float lumaM  = Luma(rgbM);
    float lumaNW = Luma(rgbNW);
    float lumaNE = Luma(rgbNE);
    float lumaSW = Luma(rgbSW);
    float lumaSE = Luma(rgbSE);

    float lumaMin = min(lumaM, min(min(lumaNW, lumaNE), min(lumaSW, lumaSE)));
    float lumaMax = max(lumaM, max(max(lumaNW, lumaNE), max(lumaSW, lumaSE)));

    vec2 dir;
    dir.x = -((lumaNW + lumaNE) - (lumaSW + lumaSE));
    dir.y =  ((lumaNW + lumaSW) - (lumaNE + lumaSE));

    float dirReduce = max((lumaNW + lumaNE + lumaSW + lumaSE) * 0.03125, 1.0 / 128.0);
    float rcpDirMin = 1.0 / (min(abs(dir.x), abs(dir.y)) + dirReduce);
    dir = clamp(dir * rcpDirMin, vec2(-8.0), vec2(8.0)) * uInvResolution;

    vec3 rgbA = 0.5 * (
        texture(uSceneTex, uv + dir * (1.0 / 3.0 - 0.5)).rgb +
        texture(uSceneTex, uv + dir * (2.0 / 3.0 - 0.5)).rgb);
    vec3 rgbB = rgbA * 0.5 + 0.25 * (
        texture(uSceneTex, uv + dir * -0.5).rgb +
        texture(uSceneTex, uv + dir *  0.5).rgb);

    float lumaB = Luma(rgbB);
    return (lumaB < lumaMin || lumaB > lumaMax) ? rgbA : rgbB;
}

vec3 SampleBloom(vec2 uv)
{
    if (uEnableBloom == 0 || uBloomIntensity <= 0.0)
        return vec3(0.0);

    vec2 offsets[8] = vec2[](
        vec2(-2.0, -2.0), vec2(0.0, -2.5), vec2(2.0, -2.0),
        vec2(-2.5,  0.0),                  vec2(2.5,  0.0),
        vec2(-2.0,  2.0), vec2(0.0,  2.5), vec2(2.0,  2.0)
    );

    vec3 bloom = vec3(0.0);
    for (int i = 0; i < 8; i++)
    {
        vec3 s = texture(uSceneTex, uv + offsets[i] * uInvResolution * 2.0).rgb;
        float brightness = max(s.r, max(s.g, s.b));
        float soft = clamp((brightness - uBloomThreshold) / max(uBloomThreshold, 0.001), 0.0, 1.0);
        bloom += s * soft;
    }
    return (bloom / 8.0) * uBloomIntensity;
}

vec3 AcesToneMap(vec3 x)
{
    const float a = 2.51;
    const float b = 0.03;
    const float c = 2.43;
    const float d = 0.59;
    const float e = 0.14;
    return clamp((x * (a * x + b)) / (x * (c * x + d) + e), 0.0, 1.0);
}

void main()
{
    vec3 color = SampleFxaa(vTexCoord) + SampleBloom(vTexCoord);

    if (uEnableToneMapping != 0)
    {
        color = AcesToneMap(color * max(uExposure, 0.01));
    }

    vec2 uvCentered = vTexCoord - 0.5;
    float vignette = 1.0 - dot(uvCentered, uvCentered) * clamp(uVignetteStrength, 0.0, 1.5);
    FragColor = vec4(color * max(vignette, 0.0), 1.0);
}
