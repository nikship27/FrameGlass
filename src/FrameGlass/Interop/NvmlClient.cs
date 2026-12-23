using System.Runtime.InteropServices;
using System.Text;

namespace FrameGlass.Interop;

public readonly record struct NvmlSnapshot(
    string Name,
    double UsagePct,
    double TempC,
    double PowerW,
    double VramUsedMb,
    double VramTotalMb,
    double CoreClockMhz,
    double MemClockMhz);

/// <summary>
/// Direct P/Invoke wrapper over NVIDIA's nvml.dll (zero external processes, no admin required).
/// </summary>
public sealed class NvmlClient : IDisposable
{
    private const int NVML_SUCCESS = 0;
    private const int NVML_TEMPERATURE_GPU = 0;
    private const int NVML_CLOCK_GRAPHICS = 0;
    private const int NVML_CLOCK_MEM = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlUtilization
    {
        public uint gpu;
        public uint memory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NvmlMemory
    {
        public ulong total;
        public ulong free;
        public ulong used;
    }

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlInit_v2();

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlShutdown();

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlDeviceGetCount_v2(out uint deviceCount);

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlDeviceGetName(IntPtr device, StringBuilder name, uint length);

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out NvmlUtilization utilization);

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlDeviceGetTemperature(IntPtr device, int sensorType, out uint temp);

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint powerMw);

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out NvmlMemory memory);

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int nvmlDeviceGetClockInfo(IntPtr device, int clockType, out uint clockMhz);

    private bool _initialized;
    private IntPtr _device = IntPtr.Zero;
    private string _name = "NVIDIA GPU";

    public bool IsAvailable => _initialized && _device != IntPtr.Zero;

    public bool TryInitialize()
    {
        if (_initialized) return IsAvailable;
        try
        {
            if (nvmlInit_v2() != NVML_SUCCESS) return false;
            _initialized = true;
            if (nvmlDeviceGetCount_v2(out uint count) != NVML_SUCCESS || count == 0)
                return false;
            if (nvmlDeviceGetHandleByIndex_v2(0, out _device) != NVML_SUCCESS || _device == IntPtr.Zero)
                return false;

            var sb = new StringBuilder(128);
            if (nvmlDeviceGetName(_device, sb, (uint)sb.Capacity) == NVML_SUCCESS && sb.Length > 0)
                _name = sb.ToString().Trim();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public NvmlSnapshot? Poll()
    {
        if (!IsAvailable) return null;
        try
        {
            double usage = 0, temp = 0, power = 0, vramUsed = 0, vramTotal = 0, coreClk = 0, memClk = 0;

            if (nvmlDeviceGetUtilizationRates(_device, out var util) == NVML_SUCCESS)
                usage = util.gpu;
            if (nvmlDeviceGetTemperature(_device, NVML_TEMPERATURE_GPU, out uint t) == NVML_SUCCESS)
                temp = t;
            if (nvmlDeviceGetPowerUsage(_device, out uint mw) == NVML_SUCCESS)
                power = mw / 1000.0;
            if (nvmlDeviceGetMemoryInfo(_device, out var mem) == NVML_SUCCESS)
            {
                vramUsed = mem.used / (1024.0 * 1024.0);
                vramTotal = mem.total / (1024.0 * 1024.0);
            }
            if (nvmlDeviceGetClockInfo(_device, NVML_CLOCK_GRAPHICS, out uint cClk) == NVML_SUCCESS)
                coreClk = cClk;
            if (nvmlDeviceGetClockInfo(_device, NVML_CLOCK_MEM, out uint mClk) == NVML_SUCCESS)
                memClk = mClk;

            return new NvmlSnapshot(_name, usage, temp, power, vramUsed, vramTotal, coreClk, memClk);
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_initialized)
        {
            _initialized = false;
            _device = IntPtr.Zero;
            try { nvmlShutdown(); } catch { }
        }
    }
}
