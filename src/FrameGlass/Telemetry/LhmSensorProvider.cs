using LibreHardwareMonitor.Hardware;

namespace FrameGlass.Telemetry;

public readonly record struct LhmCpuSnapshot(
    double? TempC,
    double? PowerW,
    double? ClockMhz,
    double? LoadPct);

/// <summary>
/// Standalone LibreHardwareMonitor provider for CPU temperature, package power, and clocks
/// without requiring MSI Afterburner to be running.
/// Note: Ring0/MSR CPU sensors require Administrator privileges (or PawnIO driver).
/// Degrades gracefully if unavailable.
/// </summary>
public sealed class LhmSensorProvider : IDisposable
{
    private readonly object _lock = new();
    private Computer? _computer;
    private IHardware? _cpuHardware;
    private bool _initialized;
    private DateTime _lastPollUtc = DateTime.MinValue;
    private LhmCpuSnapshot? _cached;

    public bool IsAvailable { get; private set; }
    public string Status { get; private set; } = "Off";

    public bool TryInitialize()
    {
        lock (_lock)
        {
            if (_initialized) return IsAvailable;
            _initialized = true;

            try
            {
                _computer = new Computer
                {
                    IsCpuEnabled = true,
                    IsGpuEnabled = false,
                    IsMemoryEnabled = false,
                    IsMotherboardEnabled = false,
                    IsStorageEnabled = false,
                    IsNetworkEnabled = false,
                    IsControllerEnabled = false,
                    IsPsuEnabled = false
                };
                _computer.Open();

                _cpuHardware = _computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
                if (_cpuHardware is null)
                {
                    Status = "No CPU sensor";
                    IsAvailable = false;
                    return false;
                }

                // Do an initial probe to verify whether temps/power actually return values.
                _cpuHardware.Update();
                var probe = ExtractCpu(_cpuHardware);
                bool hasUseful = probe.TempC.HasValue || probe.PowerW.HasValue;
                IsAvailable = _cpuHardware is not null;
                Status = hasUseful ? "LHM Active" : "LHM Limited (Needs Admin/Driver)";
                _cached = probe;
                _lastPollUtc = DateTime.UtcNow;
                return IsAvailable;
            }
            catch (Exception ex)
            {
                Status = $"LHM Error: {ex.GetType().Name}";
                IsAvailable = false;
                DisposeLocked();
                return false;
            }
        }
    }

    public LhmCpuSnapshot? Poll(int minIntervalMs = 500)
    {
        lock (_lock)
        {
            if (!IsAvailable || _cpuHardware is null) return null;

            var now = DateTime.UtcNow;
            if ((now - _lastPollUtc).TotalMilliseconds < minIntervalMs && _cached.HasValue)
                return _cached;

            try
            {
                _cpuHardware.Update();
                var snap = ExtractCpu(_cpuHardware);
                _cached = snap;
                _lastPollUtc = now;

                if (snap.TempC.HasValue || snap.PowerW.HasValue)
                    Status = "LHM Active";
                else
                    Status = "LHM Limited";

                return snap;
            }
            catch
            {
                Status = "LHM Unavailable";
                return _cached;
            }
        }
    }

    private static LhmCpuSnapshot ExtractCpu(IHardware cpu)
    {
        double? pkgTemp = null, avgCoreTemp = null, maxCoreTemp = null;
        double? pkgPower = null, totalPower = null;
        double? loadTotal = null;
        double clockSum = 0;
        int clockCount = 0;

        foreach (var s in cpu.Sensors)
        {
            if (!s.Value.HasValue || !float.IsFinite(s.Value.Value)) continue;
            float v = s.Value.Value;
            string name = s.Name ?? "";

            switch (s.SensorType)
            {
                case SensorType.Temperature:
                    if (v <= 0 || v > 130) break;
                    if (name.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Tctl/Tdie", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Tdie", StringComparison.OrdinalIgnoreCase))
                        pkgTemp ??= v;
                    else if (name.Contains("Core Average", StringComparison.OrdinalIgnoreCase))
                        avgCoreTemp ??= v;
                    else if (name.Contains("Core", StringComparison.OrdinalIgnoreCase) &&
                             !name.Contains("Distance", StringComparison.OrdinalIgnoreCase))
                        maxCoreTemp = maxCoreTemp.HasValue ? Math.Max(maxCoreTemp.Value, v) : v;
                    break;

                case SensorType.Power:
                    if (v < 0 || v > 1000) break;
                    if (name.Contains("Package", StringComparison.OrdinalIgnoreCase))
                        pkgPower ??= v;
                    else if (name.Contains("Total", StringComparison.OrdinalIgnoreCase))
                        totalPower ??= v;
                    break;

                case SensorType.Clock:
                    if (v > 100 && v < 10000 && name.Contains("Core", StringComparison.OrdinalIgnoreCase))
                    {
                        clockSum += v;
                        clockCount++;
                    }
                    break;

                case SensorType.Load:
                    if (name.Equals("CPU Total", StringComparison.OrdinalIgnoreCase))
                        loadTotal = v;
                    break;
            }
        }

        return new LhmCpuSnapshot(
            TempC: pkgTemp ?? avgCoreTemp ?? maxCoreTemp,
            PowerW: pkgPower ?? totalPower,
            ClockMhz: clockCount > 0 ? clockSum / clockCount : null,
            LoadPct: loadTotal);
    }

    private void DisposeLocked()
    {
        try { _computer?.Close(); } catch { }
        _computer = null;
        _cpuHardware = null;
        IsAvailable = false;
    }

    public void Dispose()
    {
        lock (_lock) DisposeLocked();
    }
}
