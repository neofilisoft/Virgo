using System.Collections.Concurrent;

namespace Virgo.Core.Assets;

public enum HotReloadAssetKind
{
    ConfigOrJson,
    Texture,
    Shader,
    Other
}

public readonly record struct HotReloadChange(string FullPath, string RelativePath, HotReloadAssetKind Kind);

/// <summary>Debounced FileSystemWatcher that queues asset changes for safe main-thread hot reloading.</summary>
public sealed class AssetHotReloader : IDisposable
{
    private readonly string _rootDirectory;
    private readonly FileSystemWatcher _watcher;
    private readonly ConcurrentDictionary<string, DateTime> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeSpan _debounceWindow;
    private bool _disposed;

    public string RootDirectory => _rootDirectory;

    public AssetHotReloader(string rootDirectory, int debounceMilliseconds = 150)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        _rootDirectory = Path.GetFullPath(rootDirectory);
        if (!Directory.Exists(_rootDirectory))
            throw new DirectoryNotFoundException($"Hot-reload directory not found: {_rootDirectory}");

        _debounceWindow = TimeSpan.FromMilliseconds(Math.Max(20, debounceMilliseconds));
        _watcher = new FileSystemWatcher(_rootDirectory)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime,
            EnableRaisingEvents = true
        };
        _watcher.Changed += OnFileEvent;
        _watcher.Created += OnFileEvent;
        _watcher.Renamed += OnRenamedEvent;
    }

    public IReadOnlyList<HotReloadChange> DrainReadyChanges()
    {
        if (_disposed || _pending.IsEmpty)
            return [];

        var now = DateTime.UtcNow;
        var ready = new List<HotReloadChange>();

        foreach (var kv in _pending)
        {
            if (now - kv.Value < _debounceWindow)
                continue;

            if (_pending.TryRemove(kv.Key, out _) && File.Exists(kv.Key))
            {
                string rel = Path.GetRelativePath(_rootDirectory, kv.Key).Replace('\\', '/');
                ready.Add(new HotReloadChange(kv.Key, rel, Classify(kv.Key)));
            }
        }

        return ready;
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        if (!_disposed && !string.IsNullOrWhiteSpace(e.FullPath))
            _pending[e.FullPath] = DateTime.UtcNow;
    }

    private void OnRenamedEvent(object sender, RenamedEventArgs e)
    {
        if (!_disposed && !string.IsNullOrWhiteSpace(e.FullPath))
            _pending[e.FullPath] = DateTime.UtcNow;
    }

    private static HotReloadAssetKind Classify(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".json" or ".ini" => HotReloadAssetKind.ConfigOrJson,
        ".png" or ".jpg" or ".jpeg" => HotReloadAssetKind.Texture,
        ".vert" or ".frag" or ".hlsl" => HotReloadAssetKind.Shader,
        _ => HotReloadAssetKind.Other
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _watcher.EnableRaisingEvents = false;
        _watcher.Changed -= OnFileEvent;
        _watcher.Created -= OnFileEvent;
        _watcher.Renamed -= OnRenamedEvent;
        _watcher.Dispose();
        _pending.Clear();
    }
}
