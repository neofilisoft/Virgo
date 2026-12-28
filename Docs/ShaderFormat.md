# Virgo Shader Container (.vgsh)

One `.vgsh` file holds every stage and every target language of a single shader program. It replaces the previous layout where a program was spread across `{name}.vert`, `{name}.frag`, `{name}.vert.hlsl` and `{name}.frag.hlsl`.

## File structure

```
@shader Standard3D
@version 1.0

@stage vertex glsl
#version 450 core
... source ...

@stage fragment glsl
#version 450 core
... source ...

@stage vertex hlsl
cbuffer ...
... source ...

@stage fragment hlsl
... source ...
```

## Directives

| Directive | Meaning |
| --- | --- |
| `@shader <name>` | Program name. Must match the file base name. Required, exactly once, must precede every stage. |
| `@version <semver>` | Container version. Optional, defaults to `1.0`. |
| `@stage <vertex\|fragment\|compute> <glsl\|hlsl\|spirv>` | Starts a stage block. Everything until the next directive is that stage's source. |

Rules:

1. Every stage keyword may appear once per language. Duplicate `@stage vertex glsl` is an error.
2. A stage language of `hlsl` is compiled with `dxc`, `glsl` and `spirv` are validated with `glslangValidator`.
3. `#include` lines inside HLSL stages are preserved verbatim into the generated translation unit, so `Common.hlsli` can be shared.
4. Directive lines are matched with a leading `@` at the start of a line. A `@` inside shader source is kept as normal text.
5. Source is stored verbatim, including the `#version` line for GLSL, so runtime GLSL compilation is unchanged.

## Compilation targets

| Stage / language | Tool | Output |
| --- | --- | --- |
| `glsl` | `glslangValidator -S <stage>` (validation) and OpenGL runtime compiler | none, validated source |
| `hlsl` | `dxc -T vs_6_0` / `ps_6_0` | `Engine/Shaders/Compiled/<Name>.vs.cso` / `.ps.cso` |
| `spirv` | `glslangValidator -V -S <stage>` | `Engine/Shaders/Compiled/<Name>.<stage>.spv` |

## Runtime loading

`ShaderLibrary.Load(.vgsh)` parses the container and returns the GLSL stages for the OpenGL backend. HLSL stages are only consumed by `Tools\compile-shaders.ps1`, never at runtime.
