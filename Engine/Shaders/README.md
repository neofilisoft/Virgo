# Virgo Shaders

GLSL 450 core shader sources for Virgo's DesktopGL OpenGL renderer:

- `Standard3D.vert` / `Standard3D.frag` - Lit 3D surface shader with up to 4 directional lights, ambient, emissive, metallic/roughness specular, and optional albedo texture.
- `Sprite2D.vert` / `Sprite2D.frag` - 2D sprite shader with tinting and hit/spell flash overlay (`uFlashColor`, `uFlashAmount`).
- `Particle.vert` / `Particle.frag` - Particle shader with optional soft radial falloff (`uUseSoftCircle`).
- `PostProcessFxaa.vert` / `PostProcessFxaa.frag` - Fullscreen FXAA anti-aliasing and vignette pass.

Load and validate these at runtime using `Virgo.Core.Graphics.ShaderLibrary` and `Virgo.Framework.GlslShaderProgram`.
