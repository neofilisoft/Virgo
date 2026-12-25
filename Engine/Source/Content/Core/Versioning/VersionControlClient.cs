using System.Runtime.InteropServices;
using System.Text.Json;
using Virgo.Framework;

namespace Virgo.Core.Versioning;

public sealed record VersionStatus(
    string Head,
    IReadOnlyList<string> Added,
    IReadOnlyList<string> Modified,
    IReadOnlyList<string> Deleted);

public sealed record VersionCommitEntry(
    string Id,
    ulong Timestamp,
    string Parent,
    string Message,
    int FileCount);

/// <summary>Managed C# FFI wrapper over Rust virgo_version (Tools/Version/src/VersionControl.rs).</summary>
public sealed class VersionControlClient : IDisposable
{
    private readonly DynamicLibrary _lib;
    private readonly InitDelegate _init;
    private readonly CommitDelegate _commit;
    private readonly StatusDelegate _status;
    private readonly LogDelegate _log;
    private readonly CheckoutDelegate _checkout;
    private readonly FreeStringDelegate _freeString;
    private bool _disposed;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int InitDelegate([MarshalAs(UnmanagedType.LPUTF8Str)] string repoRoot);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CommitDelegate([MarshalAs(UnmanagedType.LPUTF8Str)] string repoRoot, [MarshalAs(UnmanagedType.LPUTF8Str)] string message, out nint outCommitId);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int StatusDelegate([MarshalAs(UnmanagedType.LPUTF8Str)] string repoRoot, out nint outJson);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int LogDelegate([MarshalAs(UnmanagedType.LPUTF8Str)] string repoRoot, out nint outJson);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int CheckoutDelegate([MarshalAs(UnmanagedType.LPUTF8Str)] string repoRoot, [MarshalAs(UnmanagedType.LPUTF8Str)] string commitId);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void FreeStringDelegate(nint ptr);

    public static bool IsAvailable(string? libraryPath = null)
    {
        if (!string.IsNullOrWhiteSpace(libraryPath) && File.Exists(libraryPath))
            return true;
        var envPath = Environment.GetEnvironmentVariable("VIRGO_VC_PATH");
        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
            return true;
        foreach (var dir in BuildSearchDirectories())
        {
            var candidate = Path.Combine(dir, DynamicLibrary.GetPlatformLibraryFileName("virgo_version"));
            if (File.Exists(candidate))
                return true;
        }
        return false;
    }

    private static List<string> BuildSearchDirectories()
    {
        var searchDirs = new List<string> { AppContext.BaseDirectory, Environment.CurrentDirectory };
        var probe = AppContext.BaseDirectory;
        for (int i = 0; i < 6 && !string.IsNullOrEmpty(probe); i++)
        {
            searchDirs.Add(Path.Combine(probe, "Tools", "Version", "bin"));
            searchDirs.Add(Path.Combine(probe, "Virgo", "Tools", "Version", "bin"));
            probe = Path.GetDirectoryName(probe) ?? string.Empty;
        }
        return searchDirs;
    }

    public VersionControlClient(string? libraryPath = null)
    {
        var searchDirs = BuildSearchDirectories();

        string target = !string.IsNullOrWhiteSpace(libraryPath) ? libraryPath : "virgo_version";
        _lib = DynamicLibrary.Load(target, searchDirs, "VIRGO_VC_PATH");

        _init = _lib.GetFunction<InitDelegate>("virgo_vc_init");
        _commit = _lib.GetFunction<CommitDelegate>("virgo_vc_commit");
        _status = _lib.GetFunction<StatusDelegate>("virgo_vc_status");
        _log = _lib.GetFunction<LogDelegate>("virgo_vc_log");
        _checkout = _lib.GetFunction<CheckoutDelegate>("virgo_vc_checkout");
        _freeString = _lib.GetFunction<FreeStringDelegate>("virgo_vc_free_string");
    }

    public void InitRepository(string repoRoot)
    {
        ThrowIfDisposed();
        int rc = _init(Path.GetFullPath(repoRoot));
        if (rc != 0) throw new InvalidOperationException($"virgo_vc_init failed with code {rc}.");
    }

    public string Commit(string repoRoot, string message)
    {
        ThrowIfDisposed();
        int rc = _commit(Path.GetFullPath(repoRoot), message, out nint ptr);
        if (rc != 0) throw new InvalidOperationException($"virgo_vc_commit failed with code {rc}.");
        return ConsumeUtf8(ptr);
    }

    public VersionStatus GetStatus(string repoRoot)
    {
        ThrowIfDisposed();
        int rc = _status(Path.GetFullPath(repoRoot), out nint ptr);
        if (rc != 0) throw new InvalidOperationException($"virgo_vc_status failed with code {rc}.");
        string json = ConsumeUtf8(ptr);
        return JsonSerializer.Deserialize<VersionStatus>(json, JsonOptions)
            ?? throw new InvalidDataException("Invalid VersionStatus JSON from virgo_version.");
    }

    public IReadOnlyList<VersionCommitEntry> GetLog(string repoRoot)
    {
        ThrowIfDisposed();
        int rc = _log(Path.GetFullPath(repoRoot), out nint ptr);
        if (rc != 0) throw new InvalidOperationException($"virgo_vc_log failed with code {rc}.");
        string json = ConsumeUtf8(ptr);
        return JsonSerializer.Deserialize<VersionCommitEntry[]>(json, JsonOptions) ?? [];
    }

    public void Checkout(string repoRoot, string commitId)
    {
        ThrowIfDisposed();
        int rc = _checkout(Path.GetFullPath(repoRoot), commitId);
        if (rc != 0) throw new InvalidOperationException($"virgo_vc_checkout failed with code {rc}.");
    }

    private string ConsumeUtf8(nint ptr)
    {
        if (ptr == 0) return string.Empty;
        try
        {
            return Marshal.PtrToStringUTF8(ptr) ?? string.Empty;
        }
        finally
        {
            _freeString(ptr);
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(VersionControlClient));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lib.Dispose();
    }
}
