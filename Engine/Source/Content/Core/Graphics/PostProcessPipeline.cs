using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Virgo.Framework;

namespace Virgo.Core.Graphics;

public sealed record PostProcessSettings(
    bool EnableFxaa = true,
    bool EnableBloom = true,
    float BloomThreshold = 0.75f,
    float BloomIntensity = 0.35f,
    bool EnableToneMapping = true,
    float Exposure = 1.0f,
    float VignetteStrength = 0.25f);

/// <summary>Offscreen HDR RenderTarget pipeline applying FXAA, Bloom, ACES Tone Mapping, and Vignette.</summary>
public sealed class PostProcessPipeline : IDisposable
{
    private readonly GraphicsDevice _device;
    private readonly GLPostProcessTarget _target;
    private readonly glslShaderProgram _shader;
    private readonly ShaderLibrary? _ownedLibrary;
    private bool _disposed;

    public PostProcessSettings Settings { get; set; }

    public PostProcessPipeline(GraphicsDevice device, ShaderLibrary? shaders = null, PostProcessSettings? settings = null)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        Settings = settings ?? new PostProcessSettings();
        var lib = shaders ?? (_ownedLibrary = new ShaderLibrary());
        _shader = lib.GetOrCompile("PostProcessFxaa");
        var vp = device.Viewport;
        _target = new GLPostProcessTarget(Math.Max(1, vp.Width), Math.Max(1, vp.Height));
    }

    public void BeginScene()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(PostProcessPipeline));
        var vp = _device.Viewport;
        _target.BeginScene(Math.Max(1, vp.Width), Math.Max(1, vp.Height));
    }

    public void EndSceneAndPresent(PostProcessSettings? overrideSettings = null)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(PostProcessPipeline));
        var cfg = overrideSettings ?? Settings;
        _shader.Use();
        _shader.SetVector2("uInvResolution", new Vector2(1f / Math.Max(1, _target.Width), 1f / Math.Max(1, _target.Height)));
        _shader.SetInt("uEnableFxaa", cfg.EnableFxaa ? 1 : 0);
        _shader.SetInt("uEnableBloom", cfg.EnableBloom ? 1 : 0);
        _shader.SetFloat("uBloomThreshold", cfg.BloomThreshold);
        _shader.SetFloat("uBloomIntensity", cfg.BloomIntensity);
        _shader.SetInt("uEnableToneMapping", cfg.EnableToneMapping ? 1 : 0);
        _shader.SetFloat("uExposure", cfg.Exposure);
        _shader.SetFloat("uVignetteStrength", cfg.VignetteStrength);
        _target.Present(_shader);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _target.Dispose();
        _ownedLibrary?.Dispose();
    }
}
