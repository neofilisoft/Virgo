using System.Text.Json;

namespace Virgo.Core.Diagnostics;

public sealed record CrashConfig(
    string AppName = "VirgoApp",
    string AppVersion = "1.0.0",
    string? CrashDirectory = null,
    string? MonitorEventName = null,
    string? LogFilePath = null,
    string? ConfigFilePath = null);

public sealed record CrashContextPayload(
    string AppName,
    string AppVersion,
    int ProcessId,
    DateTimeOffset TimestampUtc,
    string ExceptionType,
    string Message,
    string StackTrace,
    string? LogFilePath,
    string? ConfigFilePath);

/// <summary>Hooks unhandled managed exceptions, writes crash_context.json, and signals an out-of-process CrashMonitor.</summary>
public static class CrashReporterClient
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static CrashConfig? _config;
    private static int _installed;
    private static int _signaled;

    public static void Install(CrashConfig? config = null)
    {
        _config = ResolveFromEnvironment(config);
        if (Interlocked.Exchange(ref _installed, 1) != 0)
            return;

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                ReportUnhandledException(ex);
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogNonFatalException(args.Exception, "UnobservedTaskException");
        };
    }

    public static void LogNonFatalException(Exception exception, string source = "NonFatal")
    {
        ArgumentNullException.ThrowIfNull(exception);
        var cfg = _config ?? ResolveFromEnvironment(null);
        string line = $"[{DateTimeOffset.UtcNow:O}] [{source}] {exception.GetType().FullName}: {exception.Message}{Environment.NewLine}{exception.StackTrace}{Environment.NewLine}";

        try
        {
            if (!string.IsNullOrWhiteSpace(cfg.LogFilePath))
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(cfg.LogFilePath));
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                File.AppendAllText(cfg.LogFilePath, line);
            }
            else if (!string.IsNullOrWhiteSpace(cfg.CrashDirectory))
            {
                Directory.CreateDirectory(cfg.CrashDirectory);
                var logPath = Path.Combine(cfg.CrashDirectory, $"nonfatal_{Environment.ProcessId}.log");
                File.AppendAllText(logPath, line);
            }
        }
        catch
        {
            // Logging failures must not throw inside TaskScheduler finalizer thread.
        }
    }

    public static string? ReportUnhandledException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (Interlocked.Exchange(ref _signaled, 1) != 0)
            return null;

        var cfg = _config ?? ResolveFromEnvironment(null);
        string? contextPath = null;

        if (!string.IsNullOrWhiteSpace(cfg.CrashDirectory))
        {
            try
            {
                Directory.CreateDirectory(cfg.CrashDirectory);
                contextPath = Path.Combine(cfg.CrashDirectory, $"crash_context_{Environment.ProcessId}.json");
                var payload = new CrashContextPayload(
                    cfg.AppName,
                    cfg.AppVersion,
                    Environment.ProcessId,
                    DateTimeOffset.UtcNow,
                    exception.GetType().FullName ?? exception.GetType().Name,
                    exception.Message,
                    exception.ToString(),
                    cfg.LogFilePath,
                    cfg.ConfigFilePath);

                var temp = $"{contextPath}.{Guid.NewGuid():N}.tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(payload, JsonOptions));
                File.Move(temp, contextPath, overwrite: true);
            }
            catch
            {
                contextPath = null;
            }
        }

        if (!string.IsNullOrWhiteSpace(cfg.MonitorEventName) && OperatingSystem.IsWindows())
        {
            try
            {
                if (EventWaitHandle.TryOpenExisting(cfg.MonitorEventName, out var evt))
                {
                    using (evt) evt.Set();
                }
            }
            catch
            {
                // Monitor may have already detached; ignore secondary failures during crash reporting.
            }
        }

        return contextPath;
    }

    private static CrashConfig ResolveFromEnvironment(CrashConfig? baseConfig)
    {
        var envEvent = Environment.GetEnvironmentVariable("VIRGO_CRASH_EVENT");
        var envDir = Environment.GetEnvironmentVariable("VIRGO_CRASH_DIR");
        var envLogs = Environment.GetEnvironmentVariable("VIRGO_CRASH_LOGS");
        var envCfg = Environment.GetEnvironmentVariable("VIRGO_CRASH_CONFIG");

        var cfg = baseConfig ?? new CrashConfig();
        return cfg with
        {
            MonitorEventName = string.IsNullOrWhiteSpace(cfg.MonitorEventName) ? envEvent : cfg.MonitorEventName,
            CrashDirectory = string.IsNullOrWhiteSpace(cfg.CrashDirectory) ? envDir : cfg.CrashDirectory,
            LogFilePath = string.IsNullOrWhiteSpace(cfg.LogFilePath) ? envLogs : cfg.LogFilePath,
            ConfigFilePath = string.IsNullOrWhiteSpace(cfg.ConfigFilePath) ? envCfg : cfg.ConfigFilePath
        };
    }
}
