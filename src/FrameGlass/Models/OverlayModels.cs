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

public enum OverlayModuleId
{
    AppName,
    Fps,
    Graph,
    Frametime,
    Latency,
    Cpu,
    Ram,
    Gpu
}

public readonly record struct ModuleDescriptor(
    OverlayModuleId Id,
    string DisplayName,
    string ColorHex);

public static class ModuleCatalog
{
    public static readonly OverlayModuleId[] DefaultOrder =
    [
        OverlayModuleId.AppName,
        OverlayModuleId.Fps,
        OverlayModuleId.Graph,
        OverlayModuleId.Frametime,
        OverlayModuleId.Latency,
        OverlayModuleId.Cpu,
        OverlayModuleId.Ram,
        OverlayModuleId.Gpu
    ];

    public static readonly ModuleDescriptor[] All =
    [
        new(OverlayModuleId.AppName,   "App Name",        "#94A3B8"),
        new(OverlayModuleId.Fps,       "FPS & 1% Low",    "#FFA500"),
        new(OverlayModuleId.Graph,     "Frametime Graph", "#00FF9D"),
        new(OverlayModuleId.Frametime, "Frametime (ms)",  "#E2E8F0"),
        new(OverlayModuleId.Latency,   "Display Latency", "#C084FC"),
        new(OverlayModuleId.Cpu,       "CPU Telemetry",   "#38B6FF"),
        new(OverlayModuleId.Ram,       "RAM Usage",       "#CBD5E1"),
        new(OverlayModuleId.Gpu,       "GPU Telemetry",   "#76B900")
    ];

    public static ModuleDescriptor Get(OverlayModuleId id) =>
        All.FirstOrDefault(m => m.Id == id) is { DisplayName: not null } d ? d : All[0];

    public static List<OverlayModuleId> NormalizeOrder(IEnumerable<OverlayModuleId>? order)
    {
        var result = new List<OverlayModuleId>(DefaultOrder.Length);
        if (order is not null)
        {
            foreach (var id in order)
            {
                if (Enum.IsDefined(id) && !result.Contains(id))
                    result.Add(id);
            }
        }
        foreach (var id in DefaultOrder)
        {
            if (!result.Contains(id))
                result.Add(id);
        }
        return result;
    }

    public static bool MoveItem(List<OverlayModuleId> order, int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= order.Count || toIndex < 0 || toIndex >= order.Count || fromIndex == toIndex)
            return false;
        var item = order[fromIndex];
        order.RemoveAt(fromIndex);
        order.Insert(toIndex, item);
        return true;
    }
}

public static class FontCatalog
{
    public static readonly string[] Presets =
    [
        "Cascadia Mono",
        "Consolas",
        "Segoe UI",
        "JetBrains Mono",
        "Bahnschrift",
        "Trebuchet MS"
    ];
}

public static class AccentCatalog
{
    public static readonly (string Name, string? Hex)[] Presets =
    [
        ("Theme",  null),
        ("Cyan",   "#00E5FF"),
        ("Orange", "#FFA500"),
        ("Lime",   "#76B900"),
        ("Mint",   "#00FF9D"),
        ("Rose",   "#FF3366"),
        ("Gold",   "#FFD600"),
        ("Purple", "#C084FC"),
        ("White",  "#FFFFFF")
    ];

    public static bool IsValidHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return false;
        var s = hex.Trim();
        if (s.Length != 7 || s[0] != '#') return false;
        for (int i = 1; i < 7; i++)
        {
            char c = s[i];
            bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!ok) return false;
        }
        return true;
    }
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

    // Element ordering & visibility
    public List<OverlayModuleId> ModuleOrder { get; set; } = [.. ModuleCatalog.DefaultOrder];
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

    // Sub-metric visibility
    public bool ShowUsagePct { get; set; } = true;
    public bool ShowTemps { get; set; } = true;
    public bool ShowPowerW { get; set; } = true;

    // Fine-tuned appearance customization
    public bool ShowDividers { get; set; } = true;
    public bool ShowBackground { get; set; } = true;
    public bool ShowLabels { get; set; } = true;
    public double ElementSpacing { get; set; } = 9.0;
    public double CornerRadiusOverride { get; set; } = -1; // -1 = theme default
    public string FontFamilyName { get; set; } = "Cascadia Mono";
    public string? CustomAccentHex { get; set; }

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

    public bool IsModuleEnabled(OverlayModuleId id) => id switch
    {
        OverlayModuleId.AppName => ShowProcessName,
        OverlayModuleId.Fps => ShowFps,
        OverlayModuleId.Graph => ShowGraph,
        OverlayModuleId.Frametime => ShowFrametime,
        OverlayModuleId.Latency => ShowLatency,
        OverlayModuleId.Cpu => ShowCpu,
        OverlayModuleId.Ram => ShowRam,
        OverlayModuleId.Gpu => ShowGpu,
        _ => false
    };

    public void SetModuleEnabled(OverlayModuleId id, bool enabled)
    {
        switch (id)
        {
            case OverlayModuleId.AppName: ShowProcessName = enabled; break;
            case OverlayModuleId.Fps: ShowFps = enabled; break;
            case OverlayModuleId.Graph: ShowGraph = enabled; break;
            case OverlayModuleId.Frametime: ShowFrametime = enabled; break;
            case OverlayModuleId.Latency: ShowLatency = enabled; break;
            case OverlayModuleId.Cpu: ShowCpu = enabled; break;
            case OverlayModuleId.Ram: ShowRam = enabled; break;
            case OverlayModuleId.Gpu: ShowGpu = enabled; break;
        }
    }

    public void ResetAppearance()
    {
        Scale = 1.0;
        Opacity = 0.94;
        ShowDividers = true;
        ShowBackground = true;
        ShowLabels = true;
        ShowUsagePct = true;
        ShowTemps = true;
        ShowPowerW = true;
        ElementSpacing = 9.0;
        CornerRadiusOverride = -1;
        FontFamilyName = "Cascadia Mono";
        CustomAccentHex = null;
        TempWarnC = 78.0;
        TempCritC = 80.0;
        ModuleOrder = [.. ModuleCatalog.DefaultOrder];
    }

    public OverlaySettings Clone()
    {
        var copy = (OverlaySettings)MemberwiseClone();
        copy.ModuleOrder = ModuleCatalog.NormalizeOrder(ModuleOrder);
        return copy;
    }

    public void Clamp()
    {
        Scale = Math.Clamp(Scale, 0.7, 1.8);
        Opacity = Math.Clamp(Opacity, 0.35, 1.0);
        EdgeMargin = Math.Clamp(EdgeMargin, 0, 200);
        RefreshMs = Math.Clamp(RefreshMs, 100, 2000);
        ElementSpacing = Math.Clamp(ElementSpacing, 4, 24);
        if (CornerRadiusOverride < 0) CornerRadiusOverride = -1;
        else CornerRadiusOverride = Math.Clamp(CornerRadiusOverride, 0, 24);
        TempWarnC = Math.Clamp(TempWarnC, 50, 105);
        TempCritC = Math.Clamp(TempCritC, TempWarnC + 1, 110);
        if (string.IsNullOrWhiteSpace(FontFamilyName)) FontFamilyName = "Cascadia Mono";
        if (!AccentCatalog.IsValidHex(CustomAccentHex)) CustomAccentHex = null;
        ModuleOrder = ModuleCatalog.NormalizeOrder(ModuleOrder);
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
