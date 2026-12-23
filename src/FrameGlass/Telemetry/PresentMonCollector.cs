using System.Diagnostics;
using System.IO;
using FrameGlass.Interop;
using FrameGlass.Models;

namespace FrameGlass.Telemetry;

/// <summary>
/// Manages an Intel PresentMon ETW capture subprocess for zero-injection FPS,
/// 1% low, 0.1% low, frametime, CPU/GPU busy, and display latency telemetry.
/// </summary>
public sealed class PresentMonCollector : IDisposable
{
    private const string SessionName = "FrameGlassPM";

    private static readonly string[] DefaultCandidatePaths =
    [
        @"C:\Program Files (x86)\RivaTuner Statistics Server\Plugins\Client\PresentMonDataProvider\PresentMon-2.3.1-x64-DLSS4.exe",
        @"C:\Program Files (x86)\RivaTuner Statistics Server\Plugins\Client\PresentMonDataProvider\PresentMon-2.3.1-x64.exe",
        @"C:\Program Files (x86)\RivaTuner Statistics Server\Plugins\Client\PresentMonDataProvider\PresentMon-1.10.0-x64.exe",
        @"C:\Program Files\Intel\PresentMon\PresentMon.exe",
    ];

    private readonly FrameStatsCalculator _stats = new(512);
    private readonly PresentMonCsvParser _parser = new();
    private Process? _process;
    private Thread? _readerThread;
    private volatile bool _running;
    private volatile int _targetPid;
    private string _targetApp = "";
    private string _activePath = "";

    public string Status { get; private set; } = "Idle";
    public bool IsCapturing => _running && _process is { HasExited: false };
    public string ActiveApp => _targetApp;

    public static string? DiscoverExecutable(string? customPath)
    {
        if (!string.IsNullOrWhiteSpace(customPath) && File.Exists(customPath))
            return customPath;

        var localDir = AppContext.BaseDirectory;
        var bundled = Path.Combine(localDir, "PresentMon.exe");
        if (File.Exists(bundled)) return bundled;

        foreach (var path in DefaultCandidatePaths)
        {
            if (File.Exists(path)) return path;
        }

        return null;
    }

    public bool Start(string? customPath = null)
    {
        if (_running) return true;

        var exe = DiscoverExecutable(customPath);
        if (exe is null)
        {
            Status = "PresentMon not found";
            return false;
        }

        if (!Win32Interop.IsAdministrator())
        {
            Status = "Needs Admin for ETW";
            return false;
        }

        _activePath = exe;
        _stats.Clear();

        try
        {
            var isV2 = exe.Contains("2.", StringComparison.OrdinalIgnoreCase);
            var metricsArg = isV2 ? "--v2_metrics" : "--v1_metrics";

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = $"--output_stdout --no_console_stats {metricsArg} --session_name {SessionName} --stop_existing_session --exclude dwm.exe --exclude explorer.exe --exclude FrameGlass.exe",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };

            _process = Process.Start(psi);
            if (_process is null)
            {
                Status = "Failed to start PresentMon";
                return false;
            }

            // Drain stderr asynchronously so PresentMon can never block on a full pipe buffer.
            _process.ErrorDataReceived += (_, _) => { };
            _process.BeginErrorReadLine();

            _running = true;
            Status = "ETW Active";
            _readerThread = new Thread(ReadLoop)
            {
                IsBackground = true,
                Name = "FrameGlass-PresentMon"
            };
            _readerThread.Start();
            return true;
        }
        catch (Exception ex)
        {
            Status = $"ETW error: {ex.Message}";
            _running = false;
            return false;
        }
    }

    public void SetForegroundPid(int pid, string processName)
    {
        if (pid <= 0 || pid == Environment.ProcessId) return;
        if (string.Equals(processName, "explorer", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(processName, "ShellExperienceHost", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(processName, "SearchHost", StringComparison.OrdinalIgnoreCase))
            return;

        if (_targetPid != pid)
        {
            _targetPid = pid;
            _targetApp = processName;
            _stats.Clear();
        }
    }

    public (FrameMetrics? Metrics, double[] History) GetSnapshot()
    {
        var metrics = _stats.Compute(Stopwatch.GetTimestamp(), Stopwatch.Frequency);
        var history = _stats.GetHistory(64);
        return (metrics, history);
    }

    private void ReadLoop()
    {
        var proc = _process;
        if (proc is null) return;

        try
        {
            while (_running && !proc.HasExited)
            {
                var line = proc.StandardOutput.ReadLine();
                if (line is null) break;

                if (!_parser.HasHeader)
                {
                    _parser.TryParseHeader(line);
                    continue;
                }

                if (!_parser.TryParseRow(line, out var frame))
                    continue;

                // Accept frames from the foreground app if tracked, or update if no target yet.
                int currentTarget = _targetPid;
                if (currentTarget > 0 && frame.ProcessId > 0 && frame.ProcessId != currentTarget)
                    continue;

                if (!string.IsNullOrEmpty(frame.Application))
                    _targetApp = Path.GetFileNameWithoutExtension(frame.Application);

                _stats.AddFrame(new FrameSample(
                    FrametimeMs: frame.FrametimeMs,
                    CpuBusyMs: frame.CpuBusyMs,
                    GpuBusyMs: frame.GpuBusyMs,
                    DisplayLatencyMs: frame.DisplayLatencyMs,
                    TimestampTicks: Stopwatch.GetTimestamp()));
            }
        }
        catch
        {
            // Stream closed on shutdown.
        }
        finally
        {
            _running = false;
            if (Status == "ETW Active")
                Status = "ETW Stopped";
        }
    }

    public void Stop()
    {
        _running = false;

        try
        {
            if (!string.IsNullOrEmpty(_activePath) && File.Exists(_activePath) && Win32Interop.IsAdministrator())
            {
                using var killer = Process.Start(new ProcessStartInfo
                {
                    FileName = _activePath,
                    Arguments = $"--terminate_existing_session --session_name {SessionName}",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                killer?.WaitForExit(1500);
            }
        }
        catch { }

        try
        {
            if (_process is { HasExited: false })
            {
                if (!_process.WaitForExit(1000))
                    _process.Kill(entireProcessTree: true);
            }
        }
        catch { }
        finally
        {
            _process?.Dispose();
            _process = null;
        }
    }

    public void Dispose() => Stop();
}
