using System.Globalization;

namespace FrameGlass.Models;

public readonly record struct ParsedPresentMonFrame(
    string Application,
    int ProcessId,
    double FrametimeMs,
    double? CpuBusyMs,
    double? GpuBusyMs,
    double? DisplayLatencyMs);

/// <summary>
/// Dynamic header-mapped CSV parser supporting PresentMon 1.x and 2.x output formats.
/// </summary>
public sealed class PresentMonCsvParser
{
    private int _idxApp = -1;
    private int _idxPid = -1;
    private int _idxFrametime = -1;
    private int _idxBetweenPresents = -1;
    private int _idxCpuBusy = -1;
    private int _idxGpuBusy = -1;
    private int _idxDisplayLatency = -1;
    private int _minColumns;

    public bool HasHeader => _idxApp >= 0 && (_idxFrametime >= 0 || _idxBetweenPresents >= 0);

    public bool TryParseHeader(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;
        var cols = line.Split(',');
        if (cols.Length < 4) return false;

        int app = -1, pid = -1, ft = -1, bp = -1, cpu = -1, gpu = -1, lat = -1;
        for (int i = 0; i < cols.Length; i++)
        {
            var name = cols[i].Trim().Trim('"').ToLowerInvariant();
            switch (name)
            {
                case "application": app = i; break;
                case "processid": pid = i; break;
                case "frametime":
                case "msbetweenpresents":
                    if (name == "frametime") ft = i;
                    else bp = i;
                    break;
                case "cpubusy":
                case "mscpubusy":
                    cpu = i;
                    break;
                case "gpubusy":
                case "msgpubusy":
                    gpu = i;
                    break;
                case "displaylatency":
                case "msdisplaylatency":
                case "msuntildisplayed":
                    if (lat < 0 || name.Contains("displaylatency")) lat = i;
                    break;
            }
        }

        if (app < 0 || (ft < 0 && bp < 0)) return false;

        _idxApp = app;
        _idxPid = pid;
        _idxFrametime = ft;
        _idxBetweenPresents = bp;
        _idxCpuBusy = cpu;
        _idxGpuBusy = gpu;
        _idxDisplayLatency = lat;
        _minColumns = Math.Max(app, Math.Max(ft, bp)) + 1;
        return true;
    }

    public bool TryParseRow(string line, out ParsedPresentMonFrame frame)
    {
        frame = default;
        if (!HasHeader || string.IsNullOrWhiteSpace(line)) return false;

        var cols = line.Split(',');
        if (cols.Length < _minColumns) return false;

        var app = cols[_idxApp].Trim().Trim('"');
        if (string.IsNullOrEmpty(app)) return false;

        int pid = 0;
        if (_idxPid >= 0 && _idxPid < cols.Length)
            int.TryParse(cols[_idxPid].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out pid);

        double ftMs = 0;
        if (_idxFrametime >= 0 && _idxFrametime < cols.Length)
            TryParseDouble(cols[_idxFrametime], out ftMs);
        if ((ftMs <= 0 || !double.IsFinite(ftMs)) && _idxBetweenPresents >= 0 && _idxBetweenPresents < cols.Length)
            TryParseDouble(cols[_idxBetweenPresents], out ftMs);

        if (ftMs <= 0.1 || !double.IsFinite(ftMs)) return false;

        double? cpuBusy = TryGetOptional(cols, _idxCpuBusy);
        double? gpuBusy = TryGetOptional(cols, _idxGpuBusy);
        double? dispLat = TryGetOptional(cols, _idxDisplayLatency);

        frame = new ParsedPresentMonFrame(app, pid, ftMs, cpuBusy, gpuBusy, dispLat);
        return true;
    }

    private static double? TryGetOptional(string[] cols, int idx)
    {
        if (idx < 0 || idx >= cols.Length) return null;
        return TryParseDouble(cols[idx], out var v) && double.IsFinite(v) && v >= 0 ? v : null;
    }

    private static bool TryParseDouble(string raw, out double value)
    {
        var s = raw.Trim().Trim('"');
        if (s.Length == 0 || string.Equals(s, "NA", StringComparison.OrdinalIgnoreCase))
        {
            value = 0;
            return false;
        }
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}
