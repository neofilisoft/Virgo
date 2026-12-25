using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;

namespace Virgo.Tools.CrashReporterUI;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    [STAThread]
    private static int Main(string[] args)
    {
        var opts = ParseArgs(args);
        var crashId = $"VRG-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

        var report = BuildReport(crashId, opts);
        var bundlePath = PackageBundle(crashId, opts, report);

        if (opts.HeadlessTest)
        {
            Console.WriteLine($"CrashReporterUI headless test passed: CrashId={crashId}, Bundle={bundlePath}");
            return 0;
        }

        ApplicationConfiguration.Initialize();
        using var dialog = new CrashReportDialog(crashId, report, bundlePath, opts.TargetExe);
        var result = dialog.ShowDialog();
        return result == DialogResult.Retry ? 10 : 0;
    }

    private static CrashReportData BuildReport(string crashId, ReporterOptions opts)
    {
        string? contextText = !string.IsNullOrWhiteSpace(opts.ContextPath) && File.Exists(opts.ContextPath)
            ? File.ReadAllText(opts.ContextPath, Encoding.UTF8)
            : null;

        bool validDump = false;
        long dumpBytes = 0;
        if (!string.IsNullOrWhiteSpace(opts.DumpPath) && File.Exists(opts.DumpPath))
        {
            var info = new FileInfo(opts.DumpPath);
            dumpBytes = info.Length;
            if (dumpBytes >= 4)
            {
                using var fs = File.OpenRead(opts.DumpPath);
                Span<byte> magic = stackalloc byte[4];
                if (fs.Read(magic) == 4)
                    validDump = magic[0] == (byte)'M' && magic[1] == (byte)'D' && magic[2] == (byte)'M' && magic[3] == (byte)'P';
            }
        }

        return new CrashReportData(
            CrashId: crashId,
            GeneratedAtUtc: DateTimeOffset.UtcNow,
            TargetExecutable: opts.TargetExe,
            ExitCode: opts.ExitCode,
            DumpPath: opts.DumpPath,
            DumpValidMdmp: validDump,
            DumpSizeBytes: dumpBytes,
            ContextJson: contextText,
            OsDescription: RuntimeInformation.OSDescription,
            OsArchitecture: RuntimeInformation.OSArchitecture.ToString(),
            FrameworkDescription: RuntimeInformation.FrameworkDescription,
            ProcessorCount: Environment.ProcessorCount,
            MachineName: Environment.MachineName);
    }

    private static string PackageBundle(string crashId, ReporterOptions opts, CrashReportData report)
    {
        Directory.CreateDirectory(opts.CrashDir);
        string reportJsonPath = Path.Combine(opts.CrashDir, $"{crashId}_report.json");
        string zipPath = Path.Combine(opts.CrashDir, $"{crashId}.zip");

        File.WriteAllText(reportJsonPath, JsonSerializer.Serialize(report, JsonOptions), Encoding.UTF8);

        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            archive.CreateEntryFromFile(reportJsonPath, "report.json");
            if (!string.IsNullOrWhiteSpace(opts.DumpPath) && File.Exists(opts.DumpPath))
                archive.CreateEntryFromFile(opts.DumpPath, Path.GetFileName(opts.DumpPath));
            if (!string.IsNullOrWhiteSpace(opts.ContextPath) && File.Exists(opts.ContextPath))
                archive.CreateEntryFromFile(opts.ContextPath, Path.GetFileName(opts.ContextPath));
            if (!string.IsNullOrWhiteSpace(opts.LogsPath) && File.Exists(opts.LogsPath))
                archive.CreateEntryFromFile(opts.LogsPath, Path.GetFileName(opts.LogsPath));
            if (!string.IsNullOrWhiteSpace(opts.ConfigPath) && File.Exists(opts.ConfigPath))
                archive.CreateEntryFromFile(opts.ConfigPath, Path.GetFileName(opts.ConfigPath));
        }

        return zipPath;
    }

    private static ReporterOptions ParseArgs(string[] args)
    {
        var opts = new ReporterOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            string Next() => (i + 1 < args.Length) ? args[++i] : string.Empty;

            if (arg == "--crash-dir") opts.CrashDir = Next();
            else if (arg == "--target") opts.TargetExe = Next();
            else if (arg == "--dump") opts.DumpPath = Next();
            else if (arg == "--context") opts.ContextPath = Next();
            else if (arg == "--logs") opts.LogsPath = Next();
            else if (arg == "--config") opts.ConfigPath = Next();
            else if (arg == "--exit-code" && int.TryParse(Next(), out int code)) opts.ExitCode = code;
            else if (arg == "--headless-test") opts.HeadlessTest = true;
        }
        if (string.IsNullOrWhiteSpace(opts.CrashDir))
            opts.CrashDir = Path.Combine(Environment.CurrentDirectory, "CrashReports");
        return opts;
    }

    private sealed class ReporterOptions
    {
        public string CrashDir { get; set; } = string.Empty;
        public string TargetExe { get; set; } = string.Empty;
        public string DumpPath { get; set; } = string.Empty;
        public string ContextPath { get; set; } = string.Empty;
        public string LogsPath { get; set; } = string.Empty;
        public string ConfigPath { get; set; } = string.Empty;
        public int ExitCode { get; set; }
        public bool HeadlessTest { get; set; }
    }

    private sealed record CrashReportData(
        string CrashId,
        DateTimeOffset GeneratedAtUtc,
        string TargetExecutable,
        int ExitCode,
        string DumpPath,
        bool DumpValidMdmp,
        long DumpSizeBytes,
        string? ContextJson,
        string OsDescription,
        string OsArchitecture,
        string FrameworkDescription,
        int ProcessorCount,
        string MachineName);

    private sealed class CrashReportDialog : Form
    {
        public CrashReportDialog(string crashId, CrashReportData report, string bundlePath, string targetExe)
        {
            Text = $"Virgo Crash Reporter - {crashId}";
            Width = 680;
            Height = 480;
            StartPosition = FormStartPosition.CenterScreen;

            var summary = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                Dock = DockStyle.Fill,
                Font = new System.Drawing.Font("Consolas", 9.5f),
                Text =
                    $"Crash ID: {crashId}\r\n" +
                    $"Target: {targetExe}\r\n" +
                    $"Exit Code: {report.ExitCode}\r\n" +
                    $"Minidump: {report.DumpPath} (Valid MDMP={report.DumpValidMdmp}, {report.DumpSizeBytes} bytes)\r\n" +
                    $"Report Bundle: {bundlePath}\r\n" +
                    $"OS: {report.OsDescription} ({report.OsArchitecture})\r\n" +
                    $"Runtime: {report.FrameworkDescription}\r\n\r\n" +
                    (report.ContextJson ?? "No managed crash context recorded.")
            };

            var panel = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 48,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(8)
            };

            var closeBtn = new Button { Text = "Close", Width = 100, DialogResult = DialogResult.Cancel };
            var restartBtn = new Button { Text = "Restart App", Width = 110, DialogResult = DialogResult.Retry };
            panel.Controls.Add(closeBtn);
            panel.Controls.Add(restartBtn);

            Controls.Add(summary);
            Controls.Add(panel);
            AcceptButton = closeBtn;
            CancelButton = closeBtn;
        }
    }
}
