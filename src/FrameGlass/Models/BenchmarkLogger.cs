using System.Globalization;
using System.IO;
using System.Text;

namespace FrameGlass.Models;

public sealed record BenchmarkSummary(
    DateTime SessionStartUtc,
    string Application,
    double DurationSec,
    int SampleCount,
    double? AvgFps,
    double? Fps1Low,
    double? Fps01Low,
    double? MinFps,
    double? MaxFps,
    double? AvgFrametimeMs,
    double? AvgCpuTempC,
    double? AvgGpuTempC,
    double? AvgCpuPowerW,
    double? AvgGpuPowerW,
    string FramesCsvPath,
    string SummaryCsvPath);

/// <summary>
/// Thread-safe per-game FPS & telemetry CSV benchmark logger.
/// Writes a raw sample CSV per session and appends a summary row to benchmarks_summary.csv.
/// </summary>
public sealed class BenchmarkLogger
{
    private readonly object _lock = new();
    private readonly List<double> _frametimes = [];
    private readonly List<double> _cpuTemps = [];
    private readonly List<double> _gpuTemps = [];
    private readonly List<double> _cpuPowers = [];
    private readonly List<double> _gpuPowers = [];
    private StreamWriter? _writer;
    private DateTime _startUtc;
    private string _appName = "Desktop";
    private string _framesPath = "";
    private string _summaryPath = "";
    private int _sampleCount;
    private bool _recording;

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "FrameGlass Benchmarks");

    public bool IsRecording
    {
        get { lock (_lock) return _recording; }
    }

    public int SampleCount
    {
        get { lock (_lock) return _sampleCount; }
    }

    public double ElapsedSeconds
    {
        get { lock (_lock) return _recording ? Math.Max(0, (DateTime.UtcNow - _startUtc).TotalSeconds) : 0; }
    }

    public string ActiveApp
    {
        get { lock (_lock) return _appName; }
    }

    public BenchmarkSummary? LastSummary { get; private set; }

    public string Start(string? applicationName, string? outputDirectory = null)
    {
        lock (_lock)
        {
            if (_recording) return _framesPath;

            var dir = string.IsNullOrWhiteSpace(outputDirectory) ? DefaultDirectory : outputDirectory;
            Directory.CreateDirectory(dir);

            _startUtc = DateTime.UtcNow;
            _appName = SanitizeFileName(string.IsNullOrWhiteSpace(applicationName) ? "Game" : applicationName);
            var stamp = _startUtc.ToLocalTime().ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);

            _framesPath = Path.Combine(dir, $"{_appName}_{stamp}_frames.csv");
            _summaryPath = Path.Combine(dir, "benchmarks_summary.csv");

            _frametimes.Clear();
            _cpuTemps.Clear();
            _gpuTemps.Clear();
            _cpuPowers.Clear();
            _gpuPowers.Clear();
            _sampleCount = 0;

            _writer = new StreamWriter(_framesPath, append: false, new UTF8Encoding(false))
            {
                AutoFlush = false
            };
            _writer.WriteLine("TimestampIso,ElapsedSec,Application,Fps,FrametimeMs,CpuUsagePct,CpuTempC,CpuPowerW,GpuUsagePct,GpuTempC,GpuPowerW,GpuVramUsedMb,RamUsedMb,DisplayLatencyMs");
            _recording = true;
            return _framesPath;
        }
    }

    public void RecordSample(TelemetrySnapshot snap)
    {
        lock (_lock)
        {
            if (!_recording || _writer is null) return;

            double elapsed = Math.Max(0, (snap.TimestampUtc - _startUtc).TotalSeconds);
            string app = string.IsNullOrWhiteSpace(snap.ActiveProcess) ? _appName : snap.ActiveProcess;
            double? ft = snap.FrametimeMs is > 0.1 and < 2000 ? snap.FrametimeMs : (snap.Fps is > 0.5 ? 1000.0 / snap.Fps : null);

            if (ft.HasValue) _frametimes.Add(ft.Value);
            if (snap.CpuTempC.HasValue) _cpuTemps.Add(snap.CpuTempC.Value);
            if (snap.GpuTempC.HasValue) _gpuTemps.Add(snap.GpuTempC.Value);
            if (snap.CpuPowerW.HasValue) _cpuPowers.Add(snap.CpuPowerW.Value);
            if (snap.GpuPowerW.HasValue) _gpuPowers.Add(snap.GpuPowerW.Value);

            var line = string.Join(',',
                snap.TimestampUtc.ToLocalTime().ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture),
                Fmt(elapsed, "0.000"),
                CsvEscape(app),
                Fmt(snap.Fps, "0.0"),
                Fmt(ft, "0.00"),
                Fmt(snap.CpuUsagePct, "0.0"),
                Fmt(snap.CpuTempC, "0.0"),
                Fmt(snap.CpuPowerW, "0.0"),
                Fmt(snap.GpuUsagePct, "0.0"),
                Fmt(snap.GpuTempC, "0.0"),
                Fmt(snap.GpuPowerW, "0.0"),
                Fmt(snap.GpuVramUsedMb, "0"),
                Fmt(snap.RamUsedMb, "0"),
                Fmt(snap.DisplayLatencyMs, "0.00"));

            _writer.WriteLine(line);
            _sampleCount++;
            if (_sampleCount % 8 == 0) _writer.Flush();
        }
    }

    public BenchmarkSummary? StopAndSave()
    {
        BenchmarkSummary summary;
        lock (_lock)
        {
            if (!_recording) return null;
            _recording = false;

            try
            {
                _writer?.Flush();
                _writer?.Dispose();
            }
            catch { }
            _writer = null;

            double duration = Math.Max(0, (DateTime.UtcNow - _startUtc).TotalSeconds);

            double? avgFps = null, fps1 = null, fps01 = null, minFps = null, maxFps = null, avgFt = null;
            if (_frametimes.Count > 0)
            {
                var sorted = _frametimes.ToArray();
                double sum = 0;
                for (int i = 0; i < sorted.Length; i++) sum += sorted[i];
                avgFt = sum / sorted.Length;
                avgFps = avgFt > 0 ? 1000.0 / avgFt : null;

                Array.Sort(sorted);
                Array.Reverse(sorted); // slowest first

                minFps = sorted[0] > 0 ? 1000.0 / sorted[0] : null;
                maxFps = sorted[^1] > 0 ? 1000.0 / sorted[^1] : null;

                int n1 = Math.Max(1, (int)Math.Ceiling(sorted.Length * 0.01));
                int n01 = Math.Max(1, (int)Math.Ceiling(sorted.Length * 0.001));

                double sum1 = 0;
                for (int i = 0; i < n1; i++) sum1 += sorted[i];
                fps1 = (sum1 / n1) > 0 ? 1000.0 / (sum1 / n1) : avgFps;

                double sum01 = 0;
                for (int i = 0; i < n01; i++) sum01 += sorted[i];
                fps01 = (sum01 / n01) > 0 ? 1000.0 / (sum01 / n01) : fps1;
            }

            summary = new BenchmarkSummary(
                SessionStartUtc: _startUtc,
                Application: _appName,
                DurationSec: duration,
                SampleCount: _sampleCount,
                AvgFps: avgFps,
                Fps1Low: fps1,
                Fps01Low: fps01,
                MinFps: minFps,
                MaxFps: maxFps,
                AvgFrametimeMs: avgFt,
                AvgCpuTempC: AvgOrNull(_cpuTemps),
                AvgGpuTempC: AvgOrNull(_gpuTemps),
                AvgCpuPowerW: AvgOrNull(_cpuPowers),
                AvgGpuPowerW: AvgOrNull(_gpuPowers),
                FramesCsvPath: _framesPath,
                SummaryCsvPath: _summaryPath);

            try
            {
                bool writeHeader = !File.Exists(_summaryPath);
                using var sw = new StreamWriter(_summaryPath, append: true, new UTF8Encoding(false));
                if (writeHeader)
                {
                    sw.WriteLine("SessionStartIso,Application,DurationSec,Samples,AvgFps,Fps1Low,Fps01Low,MinFps,MaxFps,AvgFrametimeMs,AvgCpuTempC,AvgGpuTempC,AvgCpuPowerW,AvgGpuPowerW,FramesFile");
                }

                sw.WriteLine(string.Join(',',
                    summary.SessionStartUtc.ToLocalTime().ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                    CsvEscape(summary.Application),
                    Fmt(summary.DurationSec, "0.0"),
                    summary.SampleCount.ToString(CultureInfo.InvariantCulture),
                    Fmt(summary.AvgFps, "0.0"),
                    Fmt(summary.Fps1Low, "0.0"),
                    Fmt(summary.Fps01Low, "0.0"),
                    Fmt(summary.MinFps, "0.0"),
                    Fmt(summary.MaxFps, "0.0"),
                    Fmt(summary.AvgFrametimeMs, "0.00"),
                    Fmt(summary.AvgCpuTempC, "0.0"),
                    Fmt(summary.AvgGpuTempC, "0.0"),
                    Fmt(summary.AvgCpuPowerW, "0.0"),
                    Fmt(summary.AvgGpuPowerW, "0.0"),
                    CsvEscape(Path.GetFileName(summary.FramesCsvPath))));
            }
            catch { }

            LastSummary = summary;
        }

        return summary;
    }

    public static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char c in name.Trim())
        {
            if (Array.IndexOf(invalid, c) >= 0 || c == ' ')
                sb.Append('_');
            else
                sb.Append(c);
        }
        var res = sb.ToString().Trim('_', '.');
        return string.IsNullOrEmpty(res) ? "Game" : (res.Length > 48 ? res[..48] : res);
    }

    private static double? AvgOrNull(List<double> list)
    {
        if (list.Count == 0) return null;
        double sum = 0;
        for (int i = 0; i < list.Count; i++) sum += list[i];
        return sum / list.Count;
    }

    private static string Fmt(double? value, string format) =>
        value.HasValue && double.IsFinite(value.Value) ? value.Value.ToString(format, CultureInfo.InvariantCulture) : "";

    private static string CsvEscape(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        return value;
    }
}
