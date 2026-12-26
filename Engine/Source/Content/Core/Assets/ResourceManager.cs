using Microsoft.Xna.Framework.Graphics;
using Virgo.Core.Graphics;

namespace Virgo.Core.Assets;

public enum AssetLifecycleState
{
    Unloaded = 0,
    Loading = 1,
    Ready = 2,
    Failed = 3,
    Disposed = 4
}

public sealed record ResourceManagerSettings(
    long CacheBudgetBytes = 256L * 1024 * 1024,
    bool UnloadUnusedOnBudgetExceeded = true,
    bool EnableHotReload = false);

public sealed class ResourceHandle<T> : IDisposable where T : class
{
    private readonly Action<string> _releaseAction;
    private int _released;

    public string Id { get; }
    public T Asset { get; }

    internal ResourceHandle(string id, T asset, Action<string> releaseAction)
    {
        Id = id;
        Asset = asset;
        _releaseAction = releaseAction;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _released, 1) == 0)
            _releaseAction(Id);
    }
}

/// <summary>Reference-counted resource cache with budget eviction and optional hot-reload notifications.</summary>
public sealed class ResourceManager : IDisposable
{
    private readonly AssetLoader _loader;
    private readonly AssetRegistry _registry;
    private readonly AssetStreamingService? _streaming;
    private readonly ResourceManagerSettings _settings;
    private readonly Dictionary<string, CacheEntry> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private FileSystemWatcher? _watcher;
    private long _accessSequence;
    private bool _disposed;

    public event Action<string>? ResourceReloaded;

    public long EstimatedMemoryBytes
    {
        get
        {
            lock (_gate) return _cache.Values.Sum(e => e.EstimatedBytes);
        }
    }

    public int CachedCount
    {
        get
        {
            lock (_gate) return _cache.Count;
        }
    }

    public AssetLifecycleState GetLifecycleState(string assetId)
    {
        if (_disposed) return AssetLifecycleState.Disposed;
        lock (_gate)
        {
            return _cache.TryGetValue(assetId, out var entry)
                ? entry.State
                : AssetLifecycleState.Unloaded;
        }
    }

    public ResourceManager(
        AssetLoader loader,
        AssetRegistry registry,
        AssetStreamingService? streaming = null,
        ResourceManagerSettings? settings = null,
        string? watchDirectory = null)
    {
        _loader = loader ?? throw new ArgumentNullException(nameof(loader));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _streaming = streaming;
        _settings = settings ?? new ResourceManagerSettings();

        if (_settings.EnableHotReload && !string.IsNullOrWhiteSpace(watchDirectory) && Directory.Exists(watchDirectory))
        {
            _watcher = new FileSystemWatcher(watchDirectory)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName,
                EnableRaisingEvents = true
            };
            _watcher.Changed += OnFileChanged;
        }
    }

    public ResourceHandle<T> Acquire<T>(string assetId) where T : class
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(assetId);

        lock (_gate)
        {
            if (_cache.TryGetValue(assetId, out var existing) && existing.State == AssetLifecycleState.Ready)
            {
                existing.RefCount++;
                existing.LastUsedSequence = ++_accessSequence;
                if (existing.Asset is not T typedExisting)
                    throw new InvalidCastException($"Cached resource '{assetId}' is {existing.Asset.GetType().Name}, not {typeof(T).Name}.");
                return new ResourceHandle<T>(assetId, typedExisting, Release);
            }
        }

        object loaded;
        try
        {
            loaded = LoadDirect<T>(assetId);
        }
        catch
        {
            lock (_gate)
            {
                _cache[assetId] = new CacheEntry(assetId, new object(), 0, ++_accessSequence, AssetLifecycleState.Failed);
            }
            throw;
        }
        long bytes = EstimateSize(loaded);

        lock (_gate)
        {
            if (_cache.TryGetValue(assetId, out var raced) && raced.State == AssetLifecycleState.Ready)
            {
                if (loaded is IDisposable disp) disp.Dispose();
                raced.RefCount++;
                raced.LastUsedSequence = ++_accessSequence;
                return new ResourceHandle<T>(assetId, (T)raced.Asset, Release);
            }

            _cache[assetId] = new CacheEntry(assetId, loaded, bytes, ++_accessSequence, AssetLifecycleState.Ready) { RefCount = 1 };
            EnforceBudgetLocked();
            return new ResourceHandle<T>(assetId, (T)loaded, Release);
        }
    }

    public async Task<ResourceHandle<T>> AcquireAsync<T>(string assetId, CancellationToken cancellationToken = default) where T : class
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(assetId);

        lock (_gate)
        {
            if (_cache.TryGetValue(assetId, out var existing) && existing.State == AssetLifecycleState.Ready)
            {
                existing.RefCount++;
                existing.LastUsedSequence = ++_accessSequence;
                return new ResourceHandle<T>(assetId, (T)existing.Asset, Release);
            }
        }

        object loaded;
        try
        {
            if (_streaming is not null && typeof(T) == typeof(Texture2D))
                loaded = await _streaming.LoadTextureAsync(assetId, cancellationToken).ConfigureAwait(false);
            else if (_streaming is not null && typeof(T) == typeof(ImportedModel))
                loaded = await _streaming.LoadModelAsync(assetId, cancellationToken).ConfigureAwait(false);
            else
                loaded = LoadDirect<T>(assetId);
        }
        catch
        {
            lock (_gate)
            {
                _cache[assetId] = new CacheEntry(assetId, new object(), 0, ++_accessSequence, AssetLifecycleState.Failed);
            }
            throw;
        }

        long bytes = EstimateSize(loaded);
        lock (_gate)
        {
            if (_cache.TryGetValue(assetId, out var raced) && raced.State == AssetLifecycleState.Ready)
            {
                if (loaded is IDisposable disp) disp.Dispose();
                raced.RefCount++;
                raced.LastUsedSequence = ++_accessSequence;
                return new ResourceHandle<T>(assetId, (T)raced.Asset, Release);
            }

            _cache[assetId] = new CacheEntry(assetId, loaded, bytes, ++_accessSequence) { RefCount = 1 };
            EnforceBudgetLocked();
            return new ResourceHandle<T>(assetId, (T)loaded, Release);
        }
    }

    public int GetRefCount(string assetId)
    {
        lock (_gate)
            return _cache.TryGetValue(assetId, out var entry) ? entry.RefCount : 0;
    }

    public void Release(string assetId)
    {
        lock (_gate)
        {
            if (_cache.TryGetValue(assetId, out var entry) && entry.RefCount > 0)
            {
                entry.RefCount--;
                entry.LastUsedSequence = ++_accessSequence;
            }
        }
    }

    public int UnloadUnused()
    {
        lock (_gate)
        {
            var unused = _cache.Values.Where(e => e.RefCount <= 0).ToList();
            foreach (var entry in unused)
            {
                _cache.Remove(entry.Id);
                if (entry.Asset is IDisposable disp)
                    disp.Dispose();
            }
            return unused.Count;
        }
    }

    private object LoadDirect<T>(string assetId) where T : class
    {
        if (typeof(T) == typeof(Texture2D))
            return _loader.LoadTexture(_registry, assetId);
        if (typeof(T) == typeof(ImportedModel))
            return _loader.ImportModel(_registry, assetId);
        if (typeof(T) == typeof(byte[]))
        {
            if (!_registry.TryGet(assetId, out var rec))
                throw new KeyNotFoundException($"Asset '{assetId}' is not registered.");
            return File.ReadAllBytes(_registry.Resolve(rec));
        }
        if (typeof(T) == typeof(string))
        {
            if (!_registry.TryGet(assetId, out var rec))
                throw new KeyNotFoundException($"Asset '{assetId}' is not registered.");
            return File.ReadAllText(_registry.Resolve(rec));
        }
        throw new NotSupportedException($"ResourceManager does not support direct loading of {typeof(T).Name}.");
    }

    private void EnforceBudgetLocked()
    {
        if (!_settings.UnloadUnusedOnBudgetExceeded || _settings.CacheBudgetBytes <= 0)
            return;

        long total = _cache.Values.Sum(e => e.EstimatedBytes);
        if (total <= _settings.CacheBudgetBytes)
            return;

        var candidates = _cache.Values
            .Where(e => e.RefCount <= 0)
            .OrderBy(e => e.LastUsedSequence)
            .ToList();

        foreach (var entry in candidates)
        {
            if (total <= _settings.CacheBudgetBytes) break;
            _cache.Remove(entry.Id);
            total -= entry.EstimatedBytes;
            if (entry.Asset is IDisposable disp)
                disp.Dispose();
        }
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        var id = Path.GetFileNameWithoutExtension(e.Name);
        if (!string.IsNullOrWhiteSpace(id))
            ResourceReloaded?.Invoke(id);
    }

    private static long EstimateSize(object asset) => asset switch
    {
        Texture2D tex => (long)tex.Width * tex.Height * 4L,
        ImportedModel model => model.VertexData.Length * 4L + model.Indices.Length * 4L,
        byte[] bytes => bytes.Length,
        string text => text.Length * 2L,
        _ => 1024L
    };

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ResourceManager));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _watcher?.Dispose();
        lock (_gate)
        {
            foreach (var entry in _cache.Values)
            {
                if (entry.Asset is IDisposable disp)
                    disp.Dispose();
            }
            _cache.Clear();
        }
    }

    private sealed class CacheEntry(string id, object asset, long estimatedBytes, long lastUsedSequence, AssetLifecycleState state = AssetLifecycleState.Ready)
    {
        public string Id { get; } = id;
        public object Asset { get; } = asset;
        public long EstimatedBytes { get; } = estimatedBytes;
        public long LastUsedSequence { get; set; } = lastUsedSequence;
        public AssetLifecycleState State { get; set; } = state;
        public int RefCount { get; set; }
    }
}
