namespace FrameGlass.Models;

public readonly record struct FrameSample(
    double FrametimeMs,
    double? CpuBusyMs,
    double? GpuBusyMs,
    double? DisplayLatencyMs,
    long TimestampTicks);

public readonly record struct FrameMetrics(
    double AvgFps,
    double Fps1Low,
    double Fps01Low,
    double LatestFrametimeMs,
    double AvgFrametimeMs,
    double? AvgCpuBusyMs,
    double? AvgGpuBusyMs,
    double? AvgDisplayLatencyMs);

/// <summary>
/// Thread-safe ring buffer computing live FPS, 1% low, 0.1% low, frametime history,
/// and optional CPU/GPU busy + display latency averages.
/// </summary>
public sealed class FrameStatsCalculator
{
    private readonly object _lock = new();
    private readonly double[] _ring;
    private readonly double[] _cpuBusyRing;
    private readonly double[] _gpuBusyRing;
    private readonly double[] _latencyRing;
    private readonly long[] _ticksRing;
    private int _writeIndex;
    private int _count;

    public FrameStatsCalculator(int capacity = 512)
    {
        if (capacity < 16) throw new ArgumentOutOfRangeException(nameof(capacity));
        _ring = new double[capacity];
        _cpuBusyRing = new double[capacity];
        _gpuBusyRing = new double[capacity];
        _latencyRing = new double[capacity];
        _ticksRing = new long[capacity];
        for (int i = 0; i < capacity; i++)
        {
            _cpuBusyRing[i] = double.NaN;
            _gpuBusyRing[i] = double.NaN;
            _latencyRing[i] = double.NaN;
        }
    }

    public void AddFrame(FrameSample sample)
    {
        if (!double.IsFinite(sample.FrametimeMs) || sample.FrametimeMs <= 0.1 || sample.FrametimeMs > 2000.0)
            return;

        lock (_lock)
        {
            _ring[_writeIndex] = sample.FrametimeMs;
            _cpuBusyRing[_writeIndex] = sample.CpuBusyMs ?? double.NaN;
            _gpuBusyRing[_writeIndex] = sample.GpuBusyMs ?? double.NaN;
            _latencyRing[_writeIndex] = sample.DisplayLatencyMs ?? double.NaN;
            _ticksRing[_writeIndex] = sample.TimestampTicks;

            _writeIndex = (_writeIndex + 1) % _ring.Length;
            if (_count < _ring.Length) _count++;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _writeIndex = 0;
            _count = 0;
        }
    }

    public FrameMetrics? Compute(long nowTicks, long ticksPerSecond, double windowSeconds = 2.0, double staleSeconds = 2.5)
    {
        double[] active;
        double cpuSum = 0;
        int cpuCount = 0;
        double gpuSum = 0;
        int gpuCount = 0;
        double latSum = 0;
        int latCount = 0;
        double latestFt = 0;

        lock (_lock)
        {
            if (_count == 0) return null;

            int latestIdx = (_writeIndex - 1 + _ring.Length) % _ring.Length;
            if (nowTicks - _ticksRing[latestIdx] > staleSeconds * ticksPerSecond)
                return null;

            latestFt = _ring[latestIdx];
            long minTick = nowTicks - (long)(windowSeconds * ticksPerSecond);
            var list = new List<double>(_count);

            for (int i = 0; i < _count; i++)
            {
                int idx = (_writeIndex - 1 - i + _ring.Length) % _ring.Length;
                if (_ticksRing[idx] < minTick && list.Count >= 10) break;
                list.Add(_ring[idx]);

                if (!double.IsNaN(_cpuBusyRing[idx]) && _cpuBusyRing[idx] > 0)
                {
                    cpuSum += _cpuBusyRing[idx];
                    cpuCount++;
                }
                if (!double.IsNaN(_gpuBusyRing[idx]) && _gpuBusyRing[idx] > 0)
                {
                    gpuSum += _gpuBusyRing[idx];
                    gpuCount++;
                }
                if (!double.IsNaN(_latencyRing[idx]) && _latencyRing[idx] > 0)
                {
                    latSum += _latencyRing[idx];
                    latCount++;
                }
            }

            if (list.Count == 0) return null;
            active = list.ToArray();
        }

        double sum = 0;
        for (int i = 0; i < active.Length; i++) sum += active[i];
        double avgFt = sum / active.Length;
        double avgFps = avgFt > 0 ? 1000.0 / avgFt : 0;

        // Sort descending: slowest frames first for 1% / 0.1% lows.
        Array.Sort(active);
        Array.Reverse(active);

        int n1 = Math.Max(1, (int)Math.Ceiling(active.Length * 0.01));
        int n01 = Math.Max(1, (int)Math.Ceiling(active.Length * 0.001));

        double sum1 = 0;
        for (int i = 0; i < n1; i++) sum1 += active[i];
        double fps1 = (sum1 / n1) > 0 ? 1000.0 / (sum1 / n1) : avgFps;

        double sum01 = 0;
        for (int i = 0; i < n01; i++) sum01 += active[i];
        double fps01 = (sum01 / n01) > 0 ? 1000.0 / (sum01 / n01) : fps1;

        return new FrameMetrics(
            AvgFps: avgFps,
            Fps1Low: fps1,
            Fps01Low: fps01,
            LatestFrametimeMs: latestFt,
            AvgFrametimeMs: avgFt,
            AvgCpuBusyMs: cpuCount > 0 ? cpuSum / cpuCount : null,
            AvgGpuBusyMs: gpuCount > 0 ? gpuSum / gpuCount : null,
            AvgDisplayLatencyMs: latCount > 0 ? latSum / latCount : null);
    }

    public double[] GetHistory(int maxPoints = 64)
    {
        lock (_lock)
        {
            int take = Math.Min(_count, maxPoints);
            var result = new double[take];
            for (int i = 0; i < take; i++)
            {
                int idx = (_writeIndex - take + i + _ring.Length) % _ring.Length;
                result[i] = _ring[idx];
            }
            return result;
        }
    }
}
