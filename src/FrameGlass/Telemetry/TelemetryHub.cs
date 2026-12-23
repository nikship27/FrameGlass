using System.Diagnostics;
using System.Runtime.InteropServices;
using FrameGlass.Interop;
using FrameGlass.Models;

namespace FrameGlass.Telemetry;

/// <summary>
/// Unified, zero-injection telemetry engine combining:
/// 1. Direct NVML (NVIDIA GPU usage, temp, power, VRAM, clocks — no admin)
/// 2. Direct Win32 (CPU usage, RAM — no admin, zero WMI lag)
/// 3. Standalone LibreHardwareMonitor (CPU temp/power/clocks without Afterburner)
/// 4. Intel PresentMon ETW (FPS, 1% low, 0.1% low, frametime, latency — zero DLL injection, requires admin)
/// 5. Optional read-only MAHM / RTSS shared memory fallbacks
/// 6. Live per-game CSV benchmark logging
/// </summary>
public sealed class TelemetryHub : IDisposable
{
    private readonly NvmlClient _nvml = new();
    private readonly LhmSensorProvider _lhm = new();
    private readonly PresentMonCollector _presentMon = new();
    private readonly BenchmarkLogger _benchmark = new();
    private readonly FrameStatsCalculator _fallbackStats = new(256);
    private readonly object _stateLock = new();

    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private OverlaySettings _settings;
    private TelemetrySnapshot _latest = new();
    private readonly bool _isElevated;

    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private bool _hasPrevCpu;
    private double? _lastCpuPct;
    private double _lastRtssFt;

    public TelemetryHub(OverlaySettings settings)
    {
        _settings = settings.Clone();
        _isElevated = Win32Interop.IsAdministrator();
        _nvml.TryInitialize();
        if (_settings.UseLibreHardwareMonitor)
            _lhm.TryInitialize();
    }

    public event Action<TelemetrySnapshot>? SnapshotUpdated;
    public event Action<BenchmarkSummary?>? BenchmarkStateChanged;

    public TelemetrySnapshot Latest
    {
        get { lock (_stateLock) return _latest; }
    }

    public string PresentMonStatus => _presentMon.Status;
    public string LhmStatus => _lhm.Status;
    public bool IsRecordingBenchmark => _benchmark.IsRecording;
    public BenchmarkSummary? LastBenchmarkSummary => _benchmark.LastSummary;

    public string BenchmarkDirectory
    {
        get
        {
            lock (_stateLock)
                return string.IsNullOrWhiteSpace(_settings.BenchmarkDirectory)
                    ? BenchmarkLogger.DefaultDirectory
                    : _settings.BenchmarkDirectory;
        }
    }

    public void UpdateSettings(OverlaySettings settings)
    {
        bool initLhm = false;
        lock (_stateLock)
        {
            initLhm = settings.UseLibreHardwareMonitor && !_settings.UseLibreHardwareMonitor;
            _settings = settings.Clone();
        }
        if (initLhm) _lhm.TryInitialize();
    }

    public void Start()
    {
        if (_cts is not null) return;

        if (_settings.AutoStartPresentMon && _isElevated)
            _presentMon.Start(_settings.PresentMonPath);

        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => PollLoopAsync(_cts.Token));
    }

    public BenchmarkSummary? ToggleBenchmark()
    {
        if (_benchmark.IsRecording)
        {
            var summary = _benchmark.StopAndSave();
            BenchmarkStateChanged?.Invoke(summary);
            return summary;
        }

        var snap = Latest;
        var appName = !string.IsNullOrWhiteSpace(snap.ActiveProcess) ? snap.ActiveProcess : "Game";
        _benchmark.Start(appName, BenchmarkDirectory);
        BenchmarkStateChanged?.Invoke(null);
        return null;
    }

    public void RestartPresentMon(string? customPath)
    {
        _presentMon.Stop();
        if (_isElevated)
            _presentMon.Start(customPath);
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            OverlaySettings cfg;
            lock (_stateLock) cfg = _settings.Clone();

            var snapshot = CollectOnce(cfg);
            if (_benchmark.IsRecording)
                _benchmark.RecordSample(snapshot);

            lock (_stateLock) _latest = snapshot;
            SnapshotUpdated?.Invoke(snapshot);

            try
            {
                await Task.Delay(cfg.RefreshMs, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private TelemetrySnapshot CollectOnce(OverlaySettings cfg)
    {
        var (fgPid, fgName) = Win32Interop.GetForegroundProcess();
        _presentMon.SetForegroundPid(fgPid, fgName);

        // 1. Direct Win32 CPU & RAM
        var cpuPct = ReadCpuUsage();
        var (ramUsedMb, ramTotalMb) = ReadRam();

        // 2. Direct NVML GPU (no admin, zero overhead)
        var nvml = _nvml.Poll();

        // 3. Standalone LibreHardwareMonitor (no Afterburner required)
        LhmCpuSnapshot? lhm = cfg.UseLibreHardwareMonitor ? _lhm.Poll(500) : null;

        // 4. Optional MAHM shared memory fallback (when Afterburner is running)
        var mahm = cfg.UseMahmFallback ? MahmSharedMemoryReader.TryRead() : null;

        double? gpuUsage = nvml?.UsagePct ?? mahm?.GpuUsagePct;
        double? gpuTemp = nvml?.TempC ?? mahm?.GpuTempC;
        double? gpuPower = nvml?.PowerW ?? mahm?.GpuPowerW;
        double? vramUsed = nvml?.VramUsedMb ?? mahm?.GpuVramUsedMb;
        double? vramTotal = nvml?.VramTotalMb;
        double? gpuClk = nvml?.CoreClockMhz ?? mahm?.GpuClockMhz;
        double? gpuMemClk = nvml?.MemClockMhz;
        string gpuSource = nvml is not null ? "NVML" : (mahm is not null ? "MAHM SHM" : "None");

        // CPU Temp / Power / Clock priority: LHM -> MAHM -> null
        double? cpuTemp = lhm?.TempC ?? mahm?.CpuTempC;
        double? cpuPower = lhm?.PowerW ?? mahm?.CpuPowerW;
        double? cpuClock = lhm?.ClockMhz ?? mahm?.CpuClockMhz;

        string cpuSource;
        if (lhm is { TempC: not null } || lhm is { PowerW: not null })
            cpuSource = "Win32 + LHM";
        else if (mahm is { CpuTempC: not null } || mahm is { CpuPowerW: not null })
            cpuSource = "Win32 + MAHM";
        else
            cpuSource = "Win32";

        // 5. FPS / Frametime: Prefer PresentMon ETW -> RTSS SHM -> MAHM SHM
        double? fps = null, fps1Low = null, fps01Low = null, ftMs = null;
        double? cpuBusy = null, gpuBusy = null, dispLat = null;
        double[] history = [];
        string fpsSource;
        string activeApp = fgName;
        bool hasActiveFpsStream = false;

        if (_presentMon.IsCapturing)
        {
            var (pmMetrics, pmHist) = _presentMon.GetSnapshot();
            if (pmMetrics is { } m)
            {
                fps = m.AvgFps;
                fps1Low = m.Fps1Low;
                fps01Low = m.Fps01Low;
                ftMs = m.LatestFrametimeMs;
                cpuBusy = m.AvgCpuBusyMs;
                gpuBusy = m.AvgGpuBusyMs;
                dispLat = m.AvgDisplayLatencyMs;
                history = pmHist;
                fpsSource = "PresentMon ETW";
                hasActiveFpsStream = fps > 0;
                if (!string.IsNullOrEmpty(_presentMon.ActiveApp))
                    activeApp = _presentMon.ActiveApp;
            }
            else
            {
                fpsSource = "ETW Waiting";
            }
        }
        else if (cfg.UseRtssFpsFallback && RtssSharedMemoryReader.TryRead(fgPid) is { } rtss)
        {
            fps = rtss.Fps;
            ftMs = rtss.FrametimeMs;
            if (ftMs.HasValue && ftMs.Value > 0.1 && Math.Abs(ftMs.Value - _lastRtssFt) > 0.001)
            {
                _lastRtssFt = ftMs.Value;
                _fallbackStats.AddFrame(new FrameSample(ftMs.Value, null, null, null, Stopwatch.GetTimestamp()));
            }
            var fb = _fallbackStats.Compute(Stopwatch.GetTimestamp(), Stopwatch.Frequency);
            if (fb is { } fm)
            {
                fps1Low = fm.Fps1Low;
                fps01Low = fm.Fps01Low;
            }
            history = _fallbackStats.GetHistory(64);
            fpsSource = "RTSS SHM";
            hasActiveFpsStream = rtss.ProcessId == (uint)fgPid && rtss.Fps > 0;
        }
        else if (mahm is { Framerate: > 0 } mFps)
        {
            fps = mFps.Framerate;
            ftMs = mFps.FrametimeMs ?? (fps > 0 ? 1000.0 / fps : null);
            fps1Low = mFps.Framerate1Low;
            if (ftMs.HasValue && ftMs.Value > 0.1)
                _fallbackStats.AddFrame(new FrameSample(ftMs.Value, null, null, null, Stopwatch.GetTimestamp()));
            history = _fallbackStats.GetHistory(64);
            fpsSource = "MAHM SHM";
        }
        else
        {
            fpsSource = _isElevated ? _presentMon.Status : "Standby (Admin for ETW)";
        }

        var fgInfo = Win32Interop.GetForegroundWindowInfo(hasActiveFpsStream);
        var gameResult = GameDetector.Evaluate(fgInfo);

        return new TelemetrySnapshot
        {
            ActiveProcess = activeApp,
            ActiveProcessId = fgPid,
            Fps = fps,
            Fps1Low = fps1Low,
            Fps01Low = fps01Low,
            FrametimeMs = ftMs,
            CpuBusyMs = cpuBusy,
            GpuBusyMs = gpuBusy,
            DisplayLatencyMs = dispLat,
            FrametimeHistory = history,
            FpsSource = fpsSource,
            GpuUsagePct = gpuUsage,
            GpuTempC = gpuTemp,
            GpuPowerW = gpuPower,
            GpuVramUsedMb = vramUsed,
            GpuVramTotalMb = vramTotal,
            GpuClockMhz = gpuClk,
            GpuMemClockMhz = gpuMemClk,
            GpuName = nvml?.Name ?? "GPU",
            GpuSource = gpuSource,
            CpuUsagePct = cpuPct ?? lhm?.LoadPct ?? mahm?.CpuUsagePct,
            CpuTempC = cpuTemp,
            CpuPowerW = cpuPower,
            CpuClockMhz = cpuClock,
            CpuSource = cpuSource,
            RamUsedMb = ramUsedMb ?? mahm?.RamUsedMb,
            RamTotalMb = ramTotalMb,
            IsElevated = _isElevated,
            IsGameActive = gameResult.IsGame,
            GameDetectionReason = gameResult.Reason,
            IsRecordingBenchmark = _benchmark.IsRecording,
            BenchmarkElapsedSec = _benchmark.ElapsedSeconds,
            BenchmarkSamples = _benchmark.SampleCount,
            TimestampUtc = DateTime.UtcNow
        };
    }

    private double? ReadCpuUsage()
    {
        if (!Win32Interop.GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
            return _lastCpuPct;

        ulong idle = idleFt.ToUInt64();
        ulong kernel = kernelFt.ToUInt64();
        ulong user = userFt.ToUInt64();

        if (!_hasPrevCpu)
        {
            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
            _hasPrevCpu = true;
            return null;
        }

        ulong idleDelta = idle - _prevIdle;
        ulong totalDelta = (kernel - _prevKernel) + (user - _prevUser);
        _prevIdle = idle;
        _prevKernel = kernel;
        _prevUser = user;

        if (totalDelta == 0) return _lastCpuPct;
        double busy = (double)(totalDelta - Math.Min(idleDelta, totalDelta)) / totalDelta * 100.0;
        _lastCpuPct = Math.Clamp(busy, 0.0, 100.0);
        return _lastCpuPct;
    }

    private static (double? UsedMb, double? TotalMb) ReadRam()
    {
        var mem = new Win32Interop.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Win32Interop.MEMORYSTATUSEX>() };
        if (!Win32Interop.GlobalMemoryStatusEx(ref mem))
            return (null, null);

        double totalMb = mem.ullTotalPhys / (1024.0 * 1024.0);
        double usedMb = (mem.ullTotalPhys - mem.ullAvailPhys) / (1024.0 * 1024.0);
        return (usedMb, totalMb);
    }

    public void Dispose()
    {
        if (_cts is not null)
        {
            _cts.Cancel();
            try { _loopTask?.Wait(1000); } catch { }
            _cts.Dispose();
            _cts = null;
        }

        if (_benchmark.IsRecording)
            _benchmark.StopAndSave();

        _presentMon.Dispose();
        _lhm.Dispose();
        _nvml.Dispose();
    }
}
