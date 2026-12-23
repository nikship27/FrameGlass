using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;

namespace FrameGlass.Telemetry;

public readonly record struct MahmSnapshot(
    double? GpuTempC,
    double? GpuUsagePct,
    double? GpuPowerW,
    double? GpuVramUsedMb,
    double? GpuClockMhz,
    double? CpuTempC,
    double? CpuUsagePct,
    double? CpuPowerW,
    double? CpuClockMhz,
    double? RamUsedMb,
    double? Framerate,
    double? FrametimeMs,
    double? Framerate1Low);

/// <summary>
/// Read-only reader for MSI Afterburner's documented MAHMSharedMemory v2.0 layout.
/// Used cleanly as an optional non-admin sensor source (e.g. CPU temp & package power).
/// </summary>
public static class MahmSharedMemoryReader
{
    private const uint SIGNATURE_MAHM = 0x4D41484D; // 'MAHM'
    private const int MAX_PATH = 260;

    private const uint SRC_GPU_TEMP = 0x00;
    private const uint SRC_CORE_CLOCK = 0x20;
    private const uint SRC_GPU_USAGE = 0x30;
    private const uint SRC_VRAM_USAGE = 0x31;
    private const uint SRC_FRAMERATE = 0x50;
    private const uint SRC_FRAMETIME = 0x51;
    private const uint SRC_FPS_1LOW = 0x55;
    private const uint SRC_GPU_ABS_POWER = 0x61;
    private const uint SRC_CPU_TEMP = 0x80;
    private const uint SRC_CPU_USAGE = 0x90;
    private const uint SRC_RAM_USAGE = 0x91;
    private const uint SRC_CPU_CLOCK = 0xA0;
    private const uint SRC_CPU_POWER = 0x100;

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Header
    {
        public uint dwSignature;
        public uint dwVersion;
        public uint dwHeaderSize;
        public uint dwNumEntries;
        public uint dwEntrySize;
        public int time;
        public uint dwNumGpuEntries;
        public uint dwGpuEntrySize;
    }

    public static MahmSnapshot? TryRead()
    {
        try
        {
            using var mmf = MemoryMappedFile.OpenExisting("MAHMSharedMemory", MemoryMappedFileRights.Read);
            using var accessor = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);

            accessor.Read(0, out Header hdr);
            if (hdr.dwSignature != SIGNATURE_MAHM || hdr.dwNumEntries == 0 || hdr.dwEntrySize < (MAX_PATH * 5 + 24))
                return null;

            double? gpuTemp = null, gpuUsage = null, gpuPower = null, vram = null, gpuClk = null;
            double? cpuTemp = null, cpuUsage = null, cpuPower = null, cpuClk = null, ram = null;
            double? fps = null, ft = null, fps1Low = null;

            long baseOffset = hdr.dwHeaderSize;
            long floatOffset = MAX_PATH * 5;
            long gpuIdxOffset = floatOffset + 16;
            long srcIdOffset = floatOffset + 20;

            uint maxEntries = Math.Min(hdr.dwNumEntries, 512u);
            for (uint i = 0; i < maxEntries; i++)
            {
                long entryOffset = baseOffset + (long)i * hdr.dwEntrySize;
                if (entryOffset + hdr.dwEntrySize > accessor.Capacity) break;

                float value = accessor.ReadSingle(entryOffset + floatOffset);
                if (!float.IsFinite(value) || value >= float.MaxValue * 0.5f) continue;

                uint gpuIdx = accessor.ReadUInt32(entryOffset + gpuIdxOffset);
                uint srcId = accessor.ReadUInt32(entryOffset + srcIdOffset);

                switch (srcId)
                {
                    case SRC_GPU_TEMP when gpuIdx == 0: gpuTemp = value; break;
                    case SRC_GPU_USAGE when gpuIdx == 0: gpuUsage = value; break;
                    case SRC_GPU_ABS_POWER when gpuIdx == 0: gpuPower = value; break;
                    case SRC_VRAM_USAGE when gpuIdx == 0: vram = value; break;
                    case SRC_CORE_CLOCK when gpuIdx == 0: gpuClk = value; break;
                    case SRC_CPU_TEMP when gpuIdx == uint.MaxValue: cpuTemp ??= value; break;
                    case SRC_CPU_USAGE when gpuIdx == uint.MaxValue: cpuUsage ??= value; break;
                    case SRC_CPU_POWER when gpuIdx == uint.MaxValue: cpuPower ??= value; break;
                    case SRC_CPU_CLOCK when gpuIdx == uint.MaxValue: cpuClk ??= value; break;
                    case SRC_RAM_USAGE: ram ??= value; break;
                    case SRC_FRAMERATE: fps ??= value; break;
                    case SRC_FRAMETIME: ft ??= value; break;
                    case SRC_FPS_1LOW: fps1Low ??= value; break;
                }
            }

            return new MahmSnapshot(gpuTemp, gpuUsage, gpuPower, vram, gpuClk,
                cpuTemp, cpuUsage, cpuPower, cpuClk, ram, fps, ft, fps1Low);
        }
        catch
        {
            return null;
        }
    }
}

public readonly record struct RtssFpsSnapshot(double Fps, double FrametimeMs, uint ProcessId);

/// <summary>
/// Read-only reader for RTSSSharedMemoryV2 as an optional non-admin FPS fallback
/// when PresentMon ETW isn't elevated.
/// </summary>
public static class RtssSharedMemoryReader
{
    private const uint SIGNATURE_RTSS = 0x53535452; // 'RTSS'

    public static RtssFpsSnapshot? TryRead(int preferredPid = 0)
    {
        try
        {
            using var mmf = MemoryMappedFile.OpenExisting("RTSSSharedMemoryV2", MemoryMappedFileRights.Read);
            using var accessor = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);

            uint sig = accessor.ReadUInt32(0);
            if (sig != SIGNATURE_RTSS) return null;

            uint dwVersion = accessor.ReadUInt32(4);
            if (dwVersion < 0x00020000) return null;

            uint dwAppEntrySize = accessor.ReadUInt32(8);
            uint dwAppArrOffset = accessor.ReadUInt32(12);
            uint dwAppArrSize = accessor.ReadUInt32(16);

            if (dwAppEntrySize < 284 || dwAppArrSize == 0 || dwAppArrSize > 512) return null;

            // Offsets within RTSS_SHARED_MEMORY_APP_ENTRY:
            // 0: dwProcessID (4)
            // 4: szName[260] (260)
            // 264: dwFlags (4)
            // 268: dwTime0 (4)
            // 272: dwTime1 (4)
            // 276: dwFrames (4)
            // 280: dwFrameTime (4, microseconds)
            RtssFpsSnapshot? fallback = null;
            uint nowMs = (uint)Environment.TickCount64;

            for (uint i = 0; i < dwAppArrSize; i++)
            {
                long offset = dwAppArrOffset + (long)i * dwAppEntrySize;
                if (offset + 284 > accessor.Capacity) break;

                uint pid = accessor.ReadUInt32(offset);
                if (pid == 0) continue;

                uint t0 = accessor.ReadUInt32(offset + 268);
                uint t1 = accessor.ReadUInt32(offset + 272);
                uint frames = accessor.ReadUInt32(offset + 276);
                uint frameTimeUs = accessor.ReadUInt32(offset + 280);

                if (frames == 0 || t1 <= t0) continue;
                if (unchecked(nowMs - t1) > 3000) continue; // stale

                double fps = 1000.0 * frames / (t1 - t0);
                double ftMs = frameTimeUs > 0 ? frameTimeUs / 1000.0 : (fps > 0 ? 1000.0 / fps : 0);
                if (fps <= 0 || fps > 2000) continue;

                var snap = new RtssFpsSnapshot(fps, ftMs, pid);
                if (preferredPid > 0 && pid == (uint)preferredPid)
                    return snap;
                fallback ??= snap;
            }

            return fallback;
        }
        catch
        {
            return null;
        }
    }
}
