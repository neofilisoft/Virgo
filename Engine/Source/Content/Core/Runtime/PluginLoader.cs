using System.Reflection;
using System.Runtime.Loader;
using Virgo.Framework;
using Virgo.Runtime;

namespace Virgo.Core.Runtime;

public interface IVirgoPlugin
{
    string Id { get; }
    string Name { get; }
    Version Version { get; }
    void OnLoad(RuntimeHost runtime);
    void OnUnload();
}

/// <summary>Assembly-level entry attribute so PluginManager can resolve the plugin type without scanning asm.GetTypes().</summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
public sealed class VirgoPluginEntryAttribute(Type pluginType) : Attribute
{
    public Type PluginType { get; } = pluginType ?? throw new ArgumentNullException(nameof(pluginType));
}

public sealed record PluginLoadSettings(
    bool EnableUnload = true,
    bool AllowNativeDependencyResolution = true);

/// <summary>Isolated AssemblyLoadContext for loading and optionally unloading managed game/engine plugins.</summary>
public sealed class PluginLoadContext : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver _resolver;
    private readonly bool _allowNative;

    public PluginLoadContext(string pluginAssemblyPath, PluginLoadSettings settings)
        : base(name: Path.GetFileNameWithoutExtension(pluginAssemblyPath), isCollectible: settings.EnableUnload)
    {
        _resolver = new AssemblyDependencyResolver(pluginAssemblyPath);
        _allowNative = settings.AllowNativeDependencyResolution;
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (string.Equals(assemblyName.Name, "Virgo.Engine", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(assemblyName.Name, "Virgo.Framework", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(assemblyName.Name, "MonoGame.Framework", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string? assemblyPath = _resolver.ResolveAssemblyToPath(assemblyName);
        return assemblyPath is not null ? LoadFromAssemblyPath(assemblyPath) : null;
    }

    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        if (!_allowNative)
            return nint.Zero;

        string? libraryPath = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        if (libraryPath is not null)
            return LoadUnmanagedDllFromPath(libraryPath);

        if (DynamicLibrary.TryLoad(unmanagedDllName, out var lib) && lib is not null)
            return lib.Handle;

        return nint.Zero;
    }
}

public sealed record LoadedPluginInfo(string Id, string Name, Version Version, string AssemblyPath);

/// <summary>Discovers, loads, tracks, and unloads managed IVirgoPlugin assemblies.</summary>
public sealed class PluginManager : IDisposable
{
    private readonly PluginLoadSettings _settings;
    private readonly Dictionary<string, LoadedPluginEntry> _loaded = new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public IReadOnlyList<LoadedPluginInfo> LoadedPlugins =>
        _loaded.Values.Select(e => new LoadedPluginInfo(e.Plugin.Id, e.Plugin.Name, e.Plugin.Version, e.AssemblyPath)).ToArray();

    public PluginManager(PluginLoadSettings? settings = null)
    {
        _settings = settings ?? new PluginLoadSettings();
    }

    public IReadOnlyList<string> DiscoverPluginAssemblies(string pluginDirectory)
    {
        if (string.IsNullOrWhiteSpace(pluginDirectory) || !Directory.Exists(pluginDirectory))
            return [];

        return Directory.EnumerateFiles(pluginDirectory, "*.dll", SearchOption.AllDirectories)
            .OrderBy(static p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public LoadedPluginInfo LoadPlugin(string assemblyPath, RuntimeHost runtime)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyPath);
        ArgumentNullException.ThrowIfNull(runtime);

        string fullPath = Path.GetFullPath(assemblyPath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("Plugin assembly was not found.", fullPath);

        var context = new PluginLoadContext(fullPath, _settings);
        try
        {
            Assembly asm = context.LoadFromAssemblyPath(fullPath);
            var entryAttr = asm.GetCustomAttribute<VirgoPluginEntryAttribute>();
            Type? pluginType = entryAttr?.PluginType ?? asm.GetTypes()
                .FirstOrDefault(t => typeof(IVirgoPlugin).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);

            if (pluginType is null || !typeof(IVirgoPlugin).IsAssignableFrom(pluginType))
                throw new InvalidOperationException($"Assembly '{fullPath}' does not expose a valid IVirgoPlugin implementation.");

            var plugin = (IVirgoPlugin)(Activator.CreateInstance(pluginType)
                ?? throw new InvalidOperationException($"Failed to instantiate plugin '{pluginType.FullName}'."));

            if (_loaded.ContainsKey(plugin.Id))
                throw new InvalidOperationException($"Plugin '{plugin.Id}' is already loaded.");

            plugin.OnLoad(runtime);
            _loaded[plugin.Id] = new LoadedPluginEntry(plugin, context, fullPath);
            return new LoadedPluginInfo(plugin.Id, plugin.Name, plugin.Version, fullPath);
        }
        catch
        {
            if (_settings.EnableUnload)
                context.Unload();
            throw;
        }
    }

    public bool UnloadPlugin(string pluginId)
    {
        ThrowIfDisposed();
        return UnloadPluginCore(pluginId);
    }

    public void UnloadAll()
    {
        foreach (var id in _loaded.Keys.ToArray())
            UnloadPluginCore(id);
    }

    private bool UnloadPluginCore(string pluginId)
    {
        if (!_loaded.TryGetValue(pluginId, out var entry))
            return false;

        _loaded.Remove(pluginId);
        try
        {
            entry.Plugin.OnUnload();
        }
        finally
        {
            if (_settings.EnableUnload)
                entry.Context.Unload();
        }
        return true;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(PluginManager));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UnloadAll();
    }

    private sealed record LoadedPluginEntry(IVirgoPlugin Plugin, PluginLoadContext Context, string AssemblyPath);
}
