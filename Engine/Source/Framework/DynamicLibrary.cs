using System.Runtime.InteropServices;

namespace Virgo.Framework;

/// <summary>Cross-platform native shared library loader and symbol resolver.</summary>
public sealed class DynamicLibrary : IDisposable
{
    private nint _handle;
    private bool _disposed;

    public string LibraryPath { get; }
    public nint Handle => _handle;

    private DynamicLibrary(string libraryPath, nint handle)
    {
        LibraryPath = libraryPath;
        _handle = handle;
    }

    public static string GetPlatformLibraryFileName(string baseName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseName);
        if (Path.HasExtension(baseName))
            return baseName;
        if (OperatingSystem.IsWindows())
            return $"{baseName}.dll";
        if (OperatingSystem.IsMacOS())
            return $"lib{baseName}.dylib";
        return $"lib{baseName}.so";
    }

    public static DynamicLibrary Load(
        string nameOrPath,
        IReadOnlyList<string>? searchDirectories = null,
        string? environmentOverrideVar = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nameOrPath);

        if (!string.IsNullOrWhiteSpace(environmentOverrideVar))
        {
            var envPath = Environment.GetEnvironmentVariable(environmentOverrideVar);
            if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath) && NativeLibrary.TryLoad(envPath, out nint envHandle))
                return new DynamicLibrary(Path.GetFullPath(envPath), envHandle);
        }

        if (Path.IsPathRooted(nameOrPath) || nameOrPath.Contains(Path.DirectorySeparatorChar) || nameOrPath.Contains(Path.AltDirectorySeparatorChar))
        {
            var full = Path.GetFullPath(nameOrPath);
            if (NativeLibrary.TryLoad(full, out nint directHandle))
                return new DynamicLibrary(full, directHandle);
            throw new DllNotFoundException($"Unable to load native library at '{full}'.");
        }

        var fileName = GetPlatformLibraryFileName(nameOrPath);
        if (searchDirectories is not null)
        {
            foreach (var dir in searchDirectories)
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                var candidate = Path.Combine(dir, fileName);
                if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out nint dirHandle))
                    return new DynamicLibrary(Path.GetFullPath(candidate), dirHandle);
            }
        }

        var baseCandidate = Path.Combine(AppContext.BaseDirectory, fileName);
        if (File.Exists(baseCandidate) && NativeLibrary.TryLoad(baseCandidate, out nint baseHandle))
            return new DynamicLibrary(baseCandidate, baseHandle);

        if (NativeLibrary.TryLoad(fileName, typeof(DynamicLibrary).Assembly, null, out nint asmHandle))
            return new DynamicLibrary(fileName, asmHandle);

        if (NativeLibrary.TryLoad(nameOrPath, out nint sysHandle))
            return new DynamicLibrary(nameOrPath, sysHandle);

        throw new DllNotFoundException($"Unable to locate native library '{nameOrPath}' ({fileName}).");
    }

    public static bool TryLoad(
        string nameOrPath,
        out DynamicLibrary? library,
        IReadOnlyList<string>? searchDirectories = null,
        string? environmentOverrideVar = null)
    {
        try
        {
            library = Load(nameOrPath, searchDirectories, environmentOverrideVar);
            return true;
        }
        catch
        {
            library = null;
            return false;
        }
    }

    public nint GetExport(string symbolName)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(symbolName);
        return NativeLibrary.GetExport(_handle, symbolName);
    }

    public bool TryGetExport(string symbolName, out nint address)
    {
        ThrowIfDisposed();
        if (string.IsNullOrWhiteSpace(symbolName))
        {
            address = 0;
            return false;
        }
        return NativeLibrary.TryGetExport(_handle, symbolName, out address);
    }

    public TDelegate GetFunction<TDelegate>(string symbolName) where TDelegate : Delegate
    {
        var ptr = GetExport(symbolName);
        return Marshal.GetDelegateForFunctionPointer<TDelegate>(ptr);
    }

    public bool TryGetFunction<TDelegate>(string symbolName, out TDelegate? fn) where TDelegate : Delegate
    {
        if (TryGetExport(symbolName, out nint ptr))
        {
            fn = Marshal.GetDelegateForFunctionPointer<TDelegate>(ptr);
            return true;
        }
        fn = null;
        return false;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(DynamicLibrary));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_handle != 0)
        {
            NativeLibrary.Free(_handle);
            _handle = 0;
        }
    }
}
