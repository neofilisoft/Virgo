using System.Collections.Concurrent;
using Microsoft.Xna.Framework.Graphics;

namespace Virgo.Core.Assets;

/// <summary>Loads CPU asset data asynchronously and creates GPU textures only when pumped on the device thread.</summary>
public sealed class AssetStreamingService : IDisposable
{
    private readonly AssetLoader _loader;
    private readonly AssetRegistry _registry;
    private readonly int _graphicsThreadId = Environment.CurrentManagedThreadId;
    private readonly ConcurrentDictionary<string, Lazy<Task<ImportedModel>>> _models = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Texture2D> _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<TextureRequest> _textureQueue = new();
    private bool _disposed;

    public AssetStreamingService(AssetLoader loader, AssetRegistry registry)
    {
        _loader = loader ?? throw new ArgumentNullException(nameof(loader));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    }

    public Task<ImportedModel> LoadModelAsync(string assetId, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (!_registry.TryGet(assetId, out var record)) throw new KeyNotFoundException($"Asset '{assetId}' is not registered.");
        if (record.Kind is not (AssetKind.Obj or AssetKind.Gltf or AssetKind.Glb))
            throw new NotSupportedException($"Asset '{assetId}' is not a supported model.");

        var path = _registry.Resolve(record);
        var shared = _models.GetOrAdd(assetId, _ => new Lazy<Task<ImportedModel>>(
            () => Task.Run(() => _loader.ImportModel(path)), LazyThreadSafetyMode.ExecutionAndPublication)).Value;
        return shared.WaitAsync(cancellationToken);
    }

    /// <summary>Queues texture work; call PumpGpuUploads from the thread that owns the GraphicsDevice.</summary>
    public Task<Texture2D> LoadTextureAsync(string assetId, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (!_registry.TryGet(assetId, out var record)) throw new KeyNotFoundException($"Asset '{assetId}' is not registered.");
        if (record.Kind != AssetKind.Texture) throw new InvalidDataException($"Asset '{assetId}' is not a texture.");
        if (_textures.TryGetValue(assetId, out var cached)) return Task.FromResult(cached);

        var completion = new TaskCompletionSource<Texture2D>(TaskCreationOptions.RunContinuationsAsynchronously);
        var request = new TextureRequest(assetId, _registry.Resolve(record), completion, cancellationToken);
        if (cancellationToken.IsCancellationRequested)
        {
            completion.TrySetCanceled(cancellationToken);
        }
        else
        {
            _textureQueue.Enqueue(request);
            if (_disposed)
            {
                while (_textureQueue.TryDequeue(out var orphan))
                    orphan.Completion.TrySetException(new ObjectDisposedException(nameof(AssetStreamingService)));
                completion.TrySetException(new ObjectDisposedException(nameof(AssetStreamingService)));
            }
        }
        return completion.Task;
    }

    public int PumpGpuUploads(int maximum = 8)
    {
        ThrowIfDisposed();
        if (Environment.CurrentManagedThreadId != _graphicsThreadId)
            throw new InvalidOperationException("GPU uploads must be pumped on the AssetStreamingService creation thread.");
        if (maximum < 1) throw new ArgumentOutOfRangeException(nameof(maximum));

        var completed = 0;
        while (completed < maximum && _textureQueue.TryDequeue(out var request))
        {
            if (request.CancellationToken.IsCancellationRequested)
            {
                request.Completion.TrySetCanceled(request.CancellationToken);
                continue;
            }
            try
            {
                if (!_textures.TryGetValue(request.AssetId, out var texture))
                {
                    texture = _loader.LoadTexture(request.Path);
                    if (_disposed) { texture.Dispose(); throw new ObjectDisposedException(nameof(AssetStreamingService)); }
                    if (!_textures.TryAdd(request.AssetId, texture))
                    {
                        texture.Dispose();
                        texture = _textures[request.AssetId];
                    }
                }
                request.Completion.TrySetResult(texture);
                completed++;
            }
            catch (Exception exception) { request.Completion.TrySetException(exception); }
        }
        return completed;
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (Environment.CurrentManagedThreadId != _graphicsThreadId)
            throw new InvalidOperationException("GPU assets must be disposed on the thread that owns the GraphicsDevice.");
        _disposed = true;
        foreach (var texture in _textures.Values) texture.Dispose();
        _textures.Clear();
        while (_textureQueue.TryDequeue(out var request))
            request.Completion.TrySetException(new ObjectDisposedException(nameof(AssetStreamingService)));
        _models.Clear();
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
    private sealed record TextureRequest(string AssetId, string Path, TaskCompletionSource<Texture2D> Completion, CancellationToken CancellationToken);
}
