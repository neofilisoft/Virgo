using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Virgo.Core.Assets;
using Virgo.Framework;
using Virgo.Runtime;

namespace Virgo.Core.Graphics;

public enum RenderPipelineMode
{
    BasicEffect = 0,
    glsl450 = 1
}

public sealed record glsl3DPipelineSettings(
    int ShadowMapSize = 2048,
    float ShadowOrthoSize = 40f,
    float ShadowDistance = 40f,
    float ShadowBias = 0.0025f,
    bool EnableShadows = true);

/// <summary>3D scene renderer with BasicEffect and GLSL 450 (VAO/VBO, Shadow Maps, GPU Skinning) pipelines.</summary>
public sealed class SceneRenderer3D : IDisposable
{
    private readonly GraphicsDevice _device;
    private readonly BasicEffect _effect;
    private readonly VertexPositionNormalTexture[] _vertices;
    private readonly int[] _indices;
    private VertexPositionColor[] _renderVertices = [];
    private VertexPositionColor[] _particleVertices = [];
    private int[] _particleIndices = [];
    private readonly int _ownerThreadId;
    private bool _disposed;
    private IReadOnlyList<DirectionalLight>? _activeLights;

    private GLMeshPipeline? _glPipeline;
    private glslShaderProgram? _standard3DShader;
    private glslShaderProgram? _shadowDepthShader;
    private ShaderLibrary? _ownedShaderLibrary;
    private glsl3DPipelineSettings _glslSettings = new();
    private GLMeshPipeline.GpuMesh? _glCubeMesh;
    private readonly Dictionary<ImportedModel, GLMeshPipeline.GpuMesh> _glMeshCache = [];

    public RenderPipelineMode PipelineMode { get; set; } = RenderPipelineMode.BasicEffect;
    public DirectionalLightCollection DirectionalLights { get; } = new();
    public DirectionalLight Sun => DirectionalLights.Primary;
    public Color SkyColor { get; set; } = new(75, 126, 181);

    public SceneRenderer3D(GraphicsDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        _device = device;
        _ownerThreadId = Environment.CurrentManagedThreadId;
        _effect = new BasicEffect(device) { VertexColorEnabled = true, TextureEnabled = false, LightingEnabled = false };
        _vertices = MakeCubeVertices();
        _indices = MakeCubeIndices();
    }

    public void Enableglsl450Pipeline(ShaderLibrary? shaders = null, glsl3DPipelineSettings? settings = null)
    {
        VerifyUsable();
        _glslSettings = settings ?? new glsl3DPipelineSettings();
        var lib = shaders ?? (_ownedShaderLibrary ??= new ShaderLibrary());
        _standard3DShader = lib.GetOrCompile("Standard3D");
        _shadowDepthShader = lib.GetOrCompile("ShadowDepth");
        _glPipeline ??= new GLMeshPipeline(_glslSettings.ShadowMapSize);
        _glCubeMesh ??= UploadStaticVertices(_vertices, _indices);
        PipelineMode = RenderPipelineMode.glsl450;
    }

    public void Draw(SceneDocument scene, Matrix view, Matrix projection)
    {
        Draw(scene, view, projection, clearTarget: true);
    }

    /// <summary>Draws into the currently bound render target and viewport. Embedded editor views can pass false to preserve their target contents.</summary>
    public void Draw(SceneDocument scene, Matrix view, Matrix projection, bool clearTarget)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var objects = scene.Objects.Select(item => new RenderObject3D(
            Matrix.CreateScale(0.75f) * Matrix.CreateTranslation(item.Position),
            ParseTint(item.ColorHex)));
        Draw(new RenderScene3D { Objects = objects.ToArray(), ClearColor = SkyColor }, view, projection, clearTarget);
    }

    /// <summary>Renders resolved scene data. Scene/ECS integration can build this list once per frame.</summary>
    public void Draw(RenderScene3D scene, Matrix view, Matrix projection, bool clearTarget = true)
    {
        VerifyUsable();
        ArgumentNullException.ThrowIfNull(scene);
        ValidateMatrix(view, nameof(view));
        ValidateMatrix(projection, nameof(projection));
        var inverseView = Matrix.Invert(view);
        var cameraPosition = Vector3.Transform(Vector3.Zero, inverseView);
        scene = SceneVisibility3D.Prepare(scene, new BoundingFrustum(view * projection), cameraPosition);

        ExecuteWithRenderState(() =>
        {
            _activeLights = scene.Lights.Count > 0 ? scene.Lights : DirectionalLights;
            if (PipelineMode == RenderPipelineMode.glsl450 && _glPipeline is not null && _standard3DShader is not null)
            {
                Drawglsl450(scene, view, projection, cameraPosition, clearTarget);
                if (scene.Particles.Count > 0)
                    DrawParticles(scene.Particles, inverseView, view, projection);
                _activeLights = null;
                return;
            }

            if (clearTarget) _device.Clear(scene.ClearColor);
            _effect.View = view;
            _effect.Projection = projection;
            _effect.TextureEnabled = false;
            _effect.VertexColorEnabled = true;
            _effect.LightingEnabled = false;
            foreach (var item in scene.Objects)
            {
                if (item.Material is not null)
                {
                    _effect.DiffuseColor = new Vector3(item.Material.AlbedoColor.X, item.Material.AlbedoColor.Y, item.Material.AlbedoColor.Z);
                    _effect.Alpha = item.Material.AlbedoColor.W;
                    _effect.EmissiveColor = item.Material.EmissiveColor;
                    _effect.Texture = item.Material.AlbedoTexture;
                    _effect.TextureEnabled = item.Material.AlbedoTexture is not null;
                }
                else
                {
                    _effect.DiffuseColor = Vector3.One;
                    _effect.Alpha = 1f;
                    _effect.EmissiveColor = Vector3.Zero;
                    _effect.Texture = null;
                    _effect.TextureEnabled = false;
                }
                if (item.Mesh is null)
                    DrawVertices(_vertices, _indices, item.World, view, projection, item.Tint);
                else
                    DrawMesh(item.Mesh, item.World, view, projection, item.Tint);
            }
            if (scene.Particles.Count > 0)
                DrawParticles(scene.Particles, inverseView, view, projection);
            _activeLights = null;
        });
    }

    /// <summary>Draws inside a supplied viewport and restores the device viewport afterward.</summary>
    public void Draw(SceneDocument scene, Matrix view, Matrix projection, Viewport viewport, bool clearTarget = false)
    {
        VerifyUsable();
        if (viewport.Width <= 0 || viewport.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(viewport), "Render viewport dimensions must be positive.");

        var previousViewport = _device.Viewport;
        try
        {
            _device.Viewport = viewport;
            Draw(scene, view, projection, clearTarget);
        }
        finally
        {
            _device.Viewport = previousViewport;
        }
    }

    public void DrawGrid3D(Matrix view, Matrix projection, int halfExtent = 10, float spacing = 1f, Color? majorColor = null, Color? minorColor = null)
    {
        VerifyUsable();
        ValidateMatrix(view, nameof(view));
        ValidateMatrix(projection, nameof(projection));
        if (halfExtent <= 0) throw new ArgumentOutOfRangeException(nameof(halfExtent));
        if (!float.IsFinite(spacing) || spacing <= 0f) throw new ArgumentOutOfRangeException(nameof(spacing));

        var major = majorColor ?? new Color(90, 100, 120);
        var minor = minorColor ?? new Color(55, 62, 74);
        int lineCount = (halfExtent * 2 + 1) * 2;
        var vertices = new VertexPositionColor[lineCount * 2];
        float extent = halfExtent * spacing;
        int idx = 0;

        for (int i = -halfExtent; i <= halfExtent; i++)
        {
            float coord = i * spacing;
            var color = i == 0 ? major : minor;
            vertices[idx++] = new VertexPositionColor(new Vector3(coord, 0f, -extent), color);
            vertices[idx++] = new VertexPositionColor(new Vector3(coord, 0f, extent), color);
            vertices[idx++] = new VertexPositionColor(new Vector3(-extent, 0f, coord), color);
            vertices[idx++] = new VertexPositionColor(new Vector3(extent, 0f, coord), color);
        }

        ExecuteWithRenderState(() =>
        {
            _effect.TextureEnabled = false;
            _effect.VertexColorEnabled = true;
            _effect.LightingEnabled = false;
            _effect.DiffuseColor = Vector3.One;
            _effect.Alpha = 1f;
            _effect.EmissiveColor = Vector3.Zero;
            _effect.World = Matrix.Identity;
            _effect.View = view;
            _effect.Projection = projection;
            foreach (var pass in _effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                _device.DrawUserPrimitives(PrimitiveType.LineList, vertices, 0, lineCount);
            }
        });
    }

    public void DrawMesh(ImportedModel mesh, Matrix world, Matrix view, Matrix projection, Color color)
    {
        VerifyUsable();
        ArgumentNullException.ThrowIfNull(mesh);
        ValidateMatrix(world, nameof(world));
        ValidateMatrix(view, nameof(view));
        ValidateMatrix(projection, nameof(projection));
        if (mesh.VertexData.Length == 0 || mesh.VertexData.Length % 8 != 0 || mesh.Indices.Length == 0 || mesh.Indices.Length % 3 != 0)
            throw new InvalidDataException("Mesh data must contain position, normal and UV values with triangle indices.");
        var sourceVertices = new VertexPositionNormalTexture[mesh.VertexData.Length / 8];
        for (var i = 0; i < sourceVertices.Length; i++)
        {
            var offset = i * 8;
            sourceVertices[i] = new VertexPositionNormalTexture(
                new Vector3(mesh.VertexData[offset], mesh.VertexData[offset + 1], mesh.VertexData[offset + 2]),
                new Vector3(mesh.VertexData[offset + 3], mesh.VertexData[offset + 4], mesh.VertexData[offset + 5]),
                new Vector2(mesh.VertexData[offset + 6], mesh.VertexData[offset + 7]));
            if (!IsFinite(sourceVertices[i].Position) || !IsFinite(sourceVertices[i].Normal) ||
                !float.IsFinite(sourceVertices[i].TextureCoordinate.X) || !float.IsFinite(sourceVertices[i].TextureCoordinate.Y))
                throw new InvalidDataException("Mesh vertices must contain finite position, normal and UV values.");
        }
        if (mesh.Indices.Any(i => i < 0 || i >= sourceVertices.Length)) throw new InvalidDataException("Mesh index is outside the vertex array.");
        ExecuteWithRenderState(() => DrawVertices(sourceVertices, mesh.Indices, world, view, projection, color));
    }

    private void DrawVertices(VertexPositionNormalTexture[] sourceVertices, int[] indices, Matrix world, Matrix view, Matrix projection, Color tint)
    {
        if (_renderVertices.Length < sourceVertices.Length) _renderVertices = new VertexPositionColor[sourceVertices.Length];
        var normalMatrix = Matrix.Transpose(Matrix.Invert(world));
        for (var vertexIndex = 0; vertexIndex < sourceVertices.Length; vertexIndex++)
        {
            var source = sourceVertices[vertexIndex];
            var normal = Vector3.TransformNormal(source.Normal, normalMatrix);
            if (normal.LengthSquared() < 1e-10f) normal = Vector3.Up;
            else normal.Normalize();

            var lights = _activeLights ?? DirectionalLights;
            var illumination = lights.Count > 0 ? lights[0].AmbientColor : Vector3.One;
            foreach (var light in lights)
            {
                if (!light.Enabled || light.Intensity <= 0f || light.Direction.LengthSquared() < 1e-10f) continue;
                var directionToLight = -Vector3.Normalize(light.Direction);
                var lambert = MathF.Max(0f, Vector3.Dot(normal, directionToLight)) * light.Intensity;
                illumination += light.DiffuseColor * lambert;
            }

            var baseColor = tint.ToVector3();
            var litColor = Vector3.Clamp(baseColor * illumination, Vector3.Zero, Vector3.One);
            _renderVertices[vertexIndex] = new VertexPositionColor(source.Position, new Color(litColor.X, litColor.Y, litColor.Z, tint.A / 255f));
        }

        _effect.World = world; _effect.View = view; _effect.Projection = projection;
        foreach (var pass in _effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            _device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _renderVertices, 0, sourceVertices.Length, indices, 0, indices.Length / 3);
        }
    }

    private void DrawParticles(IReadOnlyList<Particle3D> particles, Matrix inverseView, Matrix view, Matrix projection)
    {
        int count = particles.Count;
        int vertCount = count * 4;
        int indexCount = count * 6;
        if (_particleVertices.Length < vertCount) _particleVertices = new VertexPositionColor[vertCount];
        if (_particleIndices.Length < indexCount)
        {
            _particleIndices = new int[indexCount];
            for (int p = 0; p < count; p++)
            {
                int vBase = p * 4;
                int iBase = p * 6;
                _particleIndices[iBase] = vBase;
                _particleIndices[iBase + 1] = vBase + 1;
                _particleIndices[iBase + 2] = vBase + 2;
                _particleIndices[iBase + 3] = vBase;
                _particleIndices[iBase + 4] = vBase + 2;
                _particleIndices[iBase + 5] = vBase + 3;
            }
        }

        var right = inverseView.Right;
        var up = inverseView.Up;
        for (int p = 0; p < count; p++)
        {
            var particle = particles[p];
            float half = MathF.Max(0.001f, particle.Size * 0.5f);
            var rx = right * half;
            var uy = up * half;
            var center = particle.Position;
            var color = particle.Color;
            int vBase = p * 4;
            _particleVertices[vBase] = new VertexPositionColor(center - rx - uy, color);
            _particleVertices[vBase + 1] = new VertexPositionColor(center - rx + uy, color);
            _particleVertices[vBase + 2] = new VertexPositionColor(center + rx + uy, color);
            _particleVertices[vBase + 3] = new VertexPositionColor(center + rx - uy, color);
        }

        var prevBlend = _device.BlendState;
        var prevDepth = _device.DepthStencilState;
        var prevRaster = _device.RasterizerState;
        try
        {
            _device.BlendState = BlendState.AlphaBlend;
            _device.DepthStencilState = DepthStencilState.DepthRead;
            _device.RasterizerState = RasterizerState.CullNone;
            _effect.TextureEnabled = false;
            _effect.VertexColorEnabled = true;
            _effect.DiffuseColor = Vector3.One;
            _effect.Alpha = 1f;
            _effect.EmissiveColor = Vector3.Zero;
            _effect.World = Matrix.Identity;
            _effect.View = view;
            _effect.Projection = projection;
            foreach (var pass in _effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                _device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _particleVertices, 0, vertCount, _particleIndices, 0, count * 2);
            }
        }
        finally
        {
            _device.BlendState = prevBlend;
            _device.DepthStencilState = prevDepth;
            _device.RasterizerState = prevRaster;
        }
    }

    private void VerifyUsable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Environment.CurrentManagedThreadId != _ownerThreadId)
            throw new InvalidOperationException("Graphics resources must be used on the thread that created the renderer.");
    }

    private void ExecuteWithRenderState(Action draw)
    {
        var previousDepth = _device.DepthStencilState;
        var previousRasterizer = _device.RasterizerState;
        var previousBlend = _device.BlendState;
        try
        {
            _device.DepthStencilState = DepthStencilState.Default;
            _device.RasterizerState = RasterizerState.CullCounterClockwise;
            _device.BlendState = BlendState.Opaque;
            draw();
        }
        finally
        {
            _device.DepthStencilState = previousDepth;
            _device.RasterizerState = previousRasterizer;
            _device.BlendState = previousBlend;
        }
    }

    private static void ValidateMatrix(Matrix matrix, string parameterName)
    {
        if (!float.IsFinite(matrix.M11) || !float.IsFinite(matrix.M12) || !float.IsFinite(matrix.M13) || !float.IsFinite(matrix.M14) ||
            !float.IsFinite(matrix.M21) || !float.IsFinite(matrix.M22) || !float.IsFinite(matrix.M23) || !float.IsFinite(matrix.M24) ||
            !float.IsFinite(matrix.M31) || !float.IsFinite(matrix.M32) || !float.IsFinite(matrix.M33) || !float.IsFinite(matrix.M34) ||
            !float.IsFinite(matrix.M41) || !float.IsFinite(matrix.M42) || !float.IsFinite(matrix.M43) || !float.IsFinite(matrix.M44))
            throw new ArgumentException("Render matrices must contain only finite values.", parameterName);
    }

    private static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private static Color ParseTint(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length == 7 && value[0] == '#' &&
        uint.TryParse(value.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var rgb)
            ? new Color((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
            : Color.White;

    private static VertexPositionNormalTexture[] MakeCubeVertices()
    {
        var result = new List<VertexPositionNormalTexture>(24);
        AddFace(result, new(-1,0,0), new(-1,-1,-1), new(-1,1,-1), new(-1,1,1), new(-1,-1,1));
        AddFace(result, new(1,0,0), new(1,-1,1), new(1,1,1), new(1,1,-1), new(1,-1,-1));
        AddFace(result, new(0,1,0), new(-1,1,1), new(-1,1,-1), new(1,1,-1), new(1,1,1));
        AddFace(result, new(0,-1,0), new(-1,-1,-1), new(-1,-1,1), new(1,-1,1), new(1,-1,-1));
        AddFace(result, new(0,0,1), new(-1,-1,1), new(-1,1,1), new(1,1,1), new(1,-1,1));
        AddFace(result, new(0,0,-1), new(1,-1,-1), new(1,1,-1), new(-1,1,-1), new(-1,-1,-1));
        return result.ToArray();
    }
    private static void AddFace(List<VertexPositionNormalTexture> v, Vector3 n, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    { v.Add(new(a,n,new(0,1))); v.Add(new(b,n,new(0,0))); v.Add(new(c,n,new(1,0))); v.Add(new(d,n,new(1,1))); }
    private static int[] MakeCubeIndices()
    {
        var indices = new int[36];
        for (var face = 0; face < 6; face++) { var b = face * 4; var i = face * 6; indices[i]=b; indices[i+1]=b+1; indices[i+2]=b+2; indices[i+3]=b; indices[i+4]=b+2; indices[i+5]=b+3; }
        return indices;
    }
    public void Dispose()
    {
        if (_disposed) return;
        VerifyUsable();
        _glMeshCache.Clear();
        _glPipeline?.Dispose();
        _ownedShaderLibrary?.Dispose();
        _effect.Dispose();
        _disposed = true;
    }

    private void Drawglsl450(RenderScene3D scene, Matrix view, Matrix projection, Vector3 cameraPosition, bool clearTarget)
    {
        var pipeline = _glPipeline!;
        var stdShader = _standard3DShader!;
        var shadowShader = _shadowDepthShader!;
        var lights = _activeLights ?? DirectionalLights;

        var primaryLight = lights.Count > 0 ? lights[0] : Sun;
        var lightDir = primaryLight.Direction.LengthSquared() > 1e-6f
            ? Vector3.Normalize(primaryLight.Direction)
            : Vector3.Normalize(new Vector3(-0.4f, -1f, -0.25f));

        float halfOrtho = _glslSettings.ShadowOrthoSize * 0.5f;
        var lightView = Matrix.CreateLookAt(-lightDir * _glslSettings.ShadowDistance, Vector3.Zero, Vector3.Up);
        var lightProj = Matrix.CreateOrthographicOffCenter(-halfOrtho, halfOrtho, -halfOrtho, halfOrtho, 0.1f, _glslSettings.ShadowDistance * 2.5f);
        var lightViewProj = lightView * lightProj;

        if (_glslSettings.EnableShadows)
        {
            pipeline.BeginShadowPass();
            shadowShader.Use();
            shadowShader.SetMatrix("uLightViewProj", lightViewProj);
            foreach (var item in scene.Objects)
            {
                var gpuMesh = ResolveGpuMesh(item.Mesh);
                shadowShader.SetMatrix("uWorld", item.World);
                if (item.BoneMatrices is { Length: > 0 } bones)
                {
                    shadowShader.SetInt("uUseSkinning", 1);
                    shadowShader.SetMatrixArray("uBoneMatrices", bones);
                }
                else
                {
                    shadowShader.SetInt("uUseSkinning", 0);
                }
                pipeline.DrawMesh(gpuMesh);
            }
            pipeline.EndShadowPass();
        }

        if (clearTarget) _device.Clear(scene.ClearColor);

        stdShader.Use();
        stdShader.SetMatrix("uView", view);
        stdShader.SetMatrix("uProjection", projection);
        stdShader.SetMatrix("uLightViewProj", lightViewProj);
        stdShader.SetVector3("uCameraPos", cameraPosition);
        stdShader.SetVector3("uAmbientColor", lights.Count > 0 ? lights[0].AmbientColor : new Vector3(0.24f, 0.28f, 0.38f));

        int lightCount = Math.Min(4, lights.Count);
        Span<Vector3> dirs = stackalloc Vector3[4];
        Span<Vector3> cols = stackalloc Vector3[4];
        int activeCount = 0;
        for (int i = 0; i < lightCount; i++)
        {
            if (!lights[i].Enabled || lights[i].Intensity <= 0f) continue;
            dirs[activeCount] = lights[i].Direction;
            cols[activeCount] = lights[i].DiffuseColor * lights[i].Intensity;
            activeCount++;
        }
        stdShader.SetInt("uLightCount", activeCount);
        if (activeCount > 0)
        {
            stdShader.SetVector3Array("uLightDirs", dirs[..activeCount]);
            stdShader.SetVector3Array("uLightColors", cols[..activeCount]);
        }

        if (_glslSettings.EnableShadows)
        {
            pipeline.BindShadowTexture(1);
            stdShader.SetInt("uHasShadowMap", 1);
            stdShader.SetInt("uShadowMap", 1);
            stdShader.SetFloat("uShadowBias", _glslSettings.ShadowBias);
        }
        else
        {
            stdShader.SetInt("uHasShadowMap", 0);
        }

        foreach (var item in scene.Objects)
        {
            var gpuMesh = ResolveGpuMesh(item.Mesh);
            stdShader.SetMatrix("uWorld", item.World);

            var tintVec = item.Tint.ToVector4();
            if (item.Material is not null)
            {
                stdShader.SetVector4("uAlbedoColor", item.Material.AlbedoColor * tintVec);
                stdShader.SetVector3("uEmissiveColor", item.Material.EmissiveColor);
                stdShader.SetFloat("uMetallic", item.Material.Metallic);
                stdShader.SetFloat("uRoughness", item.Material.Roughness);
                if (item.Material.AlbedoTexture is not null)
                {
                    pipeline.BindAlbedoTexture(item.Material.AlbedoTexture, 0);
                    stdShader.SetInt("uAlbedoTex", 0);
                    stdShader.SetInt("uHasTexture", 1);
                }
                else
                {
                    stdShader.SetInt("uHasTexture", 0);
                }
            }
            else
            {
                stdShader.SetVector4("uAlbedoColor", tintVec);
                stdShader.SetVector3("uEmissiveColor", Vector3.Zero);
                stdShader.SetFloat("uMetallic", 0f);
                stdShader.SetFloat("uRoughness", 0.8f);
                stdShader.SetInt("uHasTexture", 0);
            }

            if (item.BoneMatrices is { Length: > 0 } bones)
            {
                stdShader.SetInt("uUseSkinning", 1);
                stdShader.SetMatrixArray("uBoneMatrices", bones);
            }
            else
            {
                stdShader.SetInt("uUseSkinning", 0);
            }

            pipeline.DrawMesh(gpuMesh);
        }

        pipeline.ResetState();
    }

    private GLMeshPipeline.GpuMesh ResolveGpuMesh(ImportedModel? model)
    {
        if (model is null)
            return _glCubeMesh!;
        if (_glMeshCache.TryGetValue(model, out var cached))
            return cached;
        var uploaded = _glPipeline!.UploadMesh(model.VertexData, model.Indices, hasSkinning: false);
        _glMeshCache[model] = uploaded;
        return uploaded;
    }

    private GLMeshPipeline.GpuMesh UploadStaticVertices(VertexPositionNormalTexture[] verts, int[] indices)
    {
        var data = new float[verts.Length * 8];
        for (int i = 0; i < verts.Length; i++)
        {
            int o = i * 8;
            data[o + 0] = verts[i].Position.X;
            data[o + 1] = verts[i].Position.Y;
            data[o + 2] = verts[i].Position.Z;
            data[o + 3] = verts[i].Normal.X;
            data[o + 4] = verts[i].Normal.Y;
            data[o + 5] = verts[i].Normal.Z;
            data[o + 6] = verts[i].TextureCoordinate.X;
            data[o + 7] = verts[i].TextureCoordinate.Y;
        }
        return _glPipeline!.UploadMesh(data, indices, hasSkinning: false);
    }
}
