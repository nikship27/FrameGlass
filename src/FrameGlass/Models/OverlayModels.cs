namespace FrameGlass.Models;

public enum OverlayTheme
{
    PillDock,
    CyberNeon,
    Esports,
    CompactDuo,
    MinimalCorner,
    VerticalRail,
    FrostedLight,
    RetroAmber,
    OledStealth,
    Vaporwave
}

public readonly record struct ThemeDescriptor(
    OverlayTheme Theme,
    string DisplayName,
    string Subtitle,
    string AccentHex,
    string SurfaceHex);

public static class ThemeCatalog
{
    public static readonly ThemeDescriptor[] All =
    [
        new(OverlayTheme.PillDock,      "Pill Dock",      "Sleek dark glass bar",     "#FFA500", "#111318"),
        new(OverlayTheme.CyberNeon,     "Cyber Neon",     "Obsidian & cyan glow",     "#00E5FF", "#090C12"),
        new(OverlayTheme.Esports,       "Esports",        "Dynamic FPS colors",       "#76B900", "#12151C"),
        new(OverlayTheme.CompactDuo,    "Compact Duo",    "Two-row stacked card",     "#38B6FF", "#13161E"),
        new(OverlayTheme.MinimalCorner, "Minimal",        "Borderless floating text", "#FFFFFF", "#1E2430"),
        new(OverlayTheme.VerticalRail,  "Vertical Rail",  "Slim side column stack",   "#00E5FF", "#10141C"),
        new(OverlayTheme.FrostedLight,  "Frosted Light",  "Bright ice glass card",    "#0EA5E9", "#E6ECF5"),
        new(OverlayTheme.RetroAmber,    "Retro Amber",    "CRT phosphor terminal",    "#FFB000", "#15110B"),
        new(OverlayTheme.OledStealth,   "OLED Stealth",   "True black low-glare",     "#94A3B8", "#000000"),
        new(OverlayTheme.Vaporwave,     "Vaporwave",      "Synthwave pink & cyan",    "#FF2E97", "#160D2A")
    ];

    public static ThemeDescriptor Get(OverlayTheme theme) =>
        All.FirstOrDefault(t => t.Theme == theme) is { DisplayName: not null } d ? d : All[0];
}

public enum OverlayAnchor
{
    TopLeft,
    TopCenter,
    TopRight,
    BottomLeft,
    BottomCenter,
    BottomRight,
    Custom
}

public sealed class OverlaySettings
{
    public OverlayTheme Theme { get; set; } = OverlayTheme.PillDock;
    public OverlayAnchor Anchor { get; set; } = OverlayAnchor.TopLeft;
    public double CustomLeft { get; set; } = 24;
    public double CustomTop { get; set; } = 24;
    public double EdgeMargin { get; set; } = 16;
    public double Scale { get; set; } = 1.0;
    public double Opacity { get; set; } = 0.94;
    public int RefreshMs { get; set; } = 250;

    public bool ShowFps { get; set; } = true;
    public bool ShowOnePercentLow { get; set; } = true;
    public bool ShowFrametime { get; set; } = true;
    public bool ShowGraph { get; set; } = true;
    public bool ShowCpu { get; set; } = true;
    public bool ShowRam { get; set; } = true;
    public bool ShowGpu { get; set; } = true;
    public bool ShowClocks { get; set; } = false;
    public bool ShowLatency { get; set; } = false;
    public bool ShowProcessName { get; set; } = false;
    public bool UseGigabytes { get; set; } = true;

    public double TempWarnC { get; set; } = 78.0;
    public double TempCritC { get; set; } = 80.0;

    public string? PresentMonPath { get; set; }
    public string? BenchmarkDirectory { get; set; }
    public bool OnlyShowInGames { get; set; } = true;
    public bool PreviewWhenSettingsOpen { get; set; } = true;
    public bool AutoStartPresentMon { get; set; } = true;
    public bool UseLibreHardwareMonitor { get; set; } = true;
    public bool UseMahmFallback { get; set; } = true;
    public bool UseRtssFpsFallback { get; set; } = true;

    public OverlaySettings Clone() => (OverlaySettings)MemberwiseClone();

    public void Clamp()
    {
        Scale = Math.Clamp(Scale, 0.7, 1.8);
        Opacity = Math.Clamp(Opacity, 0.35, 1.0);
        EdgeMargin = Math.Clamp(EdgeMargin, 0, 200);
        RefreshMs = Math.Clamp(RefreshMs, 100, 2000);
        TempWarnC = Math.Clamp(TempWarnC, 50, 105);
        TempCritC = Math.Clamp(TempCritC, TempWarnC + 1, 110);
    }
}

public sealed record TelemetrySnapshot
{
    public string ActiveProcess { get; init; } = "";
    public int ActiveProcessId { get; init; }

    public double? Fps { get; init; }
    public double? Fps1Low { get; init; }
    public double? Fps01Low { get; init; }
    public double? FrametimeMs { get; init; }
    public double? CpuBusyMs { get; init; }
    public double? GpuBusyMs { get; init; }
    public double? DisplayLatencyMs { get; init; }
    public double[] FrametimeHistory { get; init; } = [];
    public string FpsSource { get; init; } = "Standby";

    public double? GpuUsagePct { get; init; }
    public double? GpuTempC { get; init; }
    public double? GpuPowerW { get; init; }
    public double? GpuVramUsedMb { get; init; }
    public double? GpuVramTotalMb { get; init; }
    public double? GpuClockMhz { get; init; }
    public double? GpuMemClockMhz { get; init; }
    public string GpuName { get; init; } = "GPU";
    public string GpuSource { get; init; } = "None";

    public double? CpuUsagePct { get; init; }
    public double? CpuTempC { get; init; }
    public double? CpuPowerW { get; init; }
    public double? CpuClockMhz { get; init; }
    public string CpuSource { get; init; } = "Win32";

    public double? RamUsedMb { get; init; }
    public double? RamTotalMb { get; init; }

    public bool IsElevated { get; init; }
    public bool IsGameActive { get; init; }
    public string GameDetectionReason { get; init; } = "Desktop";
    public bool IsRecordingBenchmark { get; init; }
    public double BenchmarkElapsedSec { get; init; }
    public int BenchmarkSamples { get; init; }
    public DateTime TimestampUtc { get; init; } = DateTime.UtcNow;
}

public static class ColorThresholds
{
    public const string GpuNormal = "#76B900";
    public const string CpuNormal = "#49A8E3";
    public const string CyberGpu = "#00FF9D";
    public const string CyberCpu = "#00E5FF";
    public const string WarnAmber = "#FFA500";
    public const string CritRed = "#FF1744";

    public const string FpsLow = "#FF3366";
    public const string FpsMid = "#FFCC00";
    public const string FpsHigh = "#76B900";

    public static string ForTemperature(double? tempC, string normalHex, double warnC = 78.0, double critC = 80.0)
    {
        if (tempC is null || double.IsNaN(tempC.Value)) return normalHex;
        if (tempC.Value >= critC) return CritRed;
        if (tempC.Value >= warnC) return WarnAmber;
        return normalHex;
    }

    public static string ForFps(double? fps, string fallbackHex)
    {
        if (fps is null || double.IsNaN(fps.Value) || fps.Value <= 0) return fallbackHex;
        if (fps.Value < 45.0) return FpsLow;
        if (fps.Value < 60.0) return FpsMid;
        return FpsHigh;
    }
}
