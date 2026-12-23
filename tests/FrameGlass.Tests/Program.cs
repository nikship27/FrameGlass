using System.IO;
using FrameGlass.Models;

int passed = 0;
int failed = 0;

void Assert(bool condition, string name)
{
    if (condition)
    {
        Console.WriteLine($"  PASS  {name}");
        passed++;
    }
    else
    {
        Console.WriteLine($"  FAIL  {name}");
        failed++;
    }
}

void AssertNear(double actual, double expected, double tolerance, string name) =>
    Assert(Math.Abs(actual - expected) <= tolerance, $"{name} (got {actual:0.###}, expected {expected:0.###})");

Console.WriteLine("=== FrameGlass Core Tests ===");

// 1. FrameStatsCalculator: steady 60 FPS + 1% spike
var calc = new FrameStatsCalculator(256);
long hz = 1000;
for (int i = 0; i < 99; i++)
    calc.AddFrame(new FrameSample(16.6667, 5.0, 12.0, 22.0, i * 16));
calc.AddFrame(new FrameSample(50.0, 10.0, 40.0, 60.0, 99 * 16));

var m = calc.Compute(100 * 16, hz, windowSeconds: 5.0, staleSeconds: 5.0);
Assert(m.HasValue, "Metrics computed when fresh");
AssertNear(m!.Value.AvgFps, 1000.0 / ((99 * 16.6667 + 50.0) / 100.0), 0.2, "Avg FPS reflects spike");
AssertNear(m.Value.Fps1Low, 20.0, 0.2, "1% Low detects 50ms frame = 20 FPS");
AssertNear(m.Value.Fps01Low, 20.0, 0.2, "0.1% Low detects 50ms frame = 20 FPS");
AssertNear(m.Value.AvgCpuBusyMs ?? 0, 5.05, 0.05, "Avg CPU Busy ms");
AssertNear(m.Value.AvgGpuBusyMs ?? 0, 12.28, 0.05, "Avg GPU Busy ms");
AssertNear(m.Value.AvgDisplayLatencyMs ?? 0, 22.38, 0.05, "Avg Display Latency ms");

// Stale window returns null
Assert(calc.Compute(100000, hz, windowSeconds: 2.0, staleSeconds: 2.5) is null, "Stale frames expire cleanly");

// History ring buffer preserves order
var hist = calc.GetHistory(5);
Assert(hist.Length == 5 && Math.Abs(hist[^1] - 50.0) < 0.01, "History returns latest frames in order");

// 2. PresentMonCsvParser: v2 format
var p2 = new PresentMonCsvParser();
Assert(p2.TryParseHeader("Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,TimeInSeconds,MsBetweenSimulationStart,MsBetweenPresents,FrameTime,MsCPUBusy,MsGPUBusy,DisplayLatency"),
    "Parse PresentMon v2 header");
Assert(p2.TryParseRow("Cyberpunk2077.exe,14200,0x1,DXGI,0,0,1,Hardware: Independent Flip,1.0,10.0,10.5,11.0,4.2,9.8,18.5", out var f2),
    "Parse PresentMon v2 row");
Assert(f2.Application == "Cyberpunk2077.exe" && f2.ProcessId == 14200, "v2 app & PID");
AssertNear(f2.FrametimeMs, 11.0, 0.01, "v2 FrameTime preferred over MsBetweenPresents");
AssertNear(f2.CpuBusyMs ?? 0, 4.2, 0.01, "v2 MsCPUBusy");
AssertNear(f2.GpuBusyMs ?? 0, 9.8, 0.01, "v2 MsGPUBusy");
AssertNear(f2.DisplayLatencyMs ?? 0, 18.5, 0.01, "v2 DisplayLatency");

// PresentMonCsvParser: v1 format with NA values
var p1 = new PresentMonCsvParser();
Assert(p1.TryParseHeader("Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,Dropped,TimeInSeconds,msBetweenPresents,msUntilDisplayed"),
    "Parse PresentMon v1 header");
Assert(p1.TryParseRow("eldenring.exe,8812,0x2,DXGI,1,0,0,2.5,16.67,NA", out var f1),
    "Parse PresentMon v1 row with NA");
AssertNear(f1.FrametimeMs, 16.67, 0.01, "v1 msBetweenPresents");
Assert(f1.DisplayLatencyMs is null, "v1 NA becomes null");

// 3. Thermal & FPS color thresholds
Assert(ColorThresholds.ForTemperature(70, ColorThresholds.GpuNormal) == ColorThresholds.GpuNormal, "GPU temp < 78 is green");
Assert(ColorThresholds.ForTemperature(78, ColorThresholds.GpuNormal) == ColorThresholds.WarnAmber, "GPU temp == 78 is amber");
Assert(ColorThresholds.ForTemperature(80, ColorThresholds.CpuNormal) == ColorThresholds.CritRed, "CPU temp == 80 is red");
Assert(ColorThresholds.ForFps(38, "#FFF") == ColorThresholds.FpsLow, "FPS < 45 is red");
Assert(ColorThresholds.ForFps(55, "#FFF") == ColorThresholds.FpsMid, "FPS 45-59 is amber");
Assert(ColorThresholds.ForFps(120, "#FFF") == ColorThresholds.FpsHigh, "FPS >= 60 is green");

// 4. Settings round-trip & clamping
var tmpPath = Path.Combine(Path.GetTempPath(), $"frameglass_test_{Guid.NewGuid():N}.json");
try
{
    var s = new OverlaySettings
    {
        Theme = OverlayTheme.CyberNeon,
        Anchor = OverlayAnchor.BottomRight,
        Scale = 9.0,      // out of bounds -> clamped
        Opacity = 0.01,   // out of bounds -> clamped
        RefreshMs = 10,   // out of bounds -> clamped
        ShowClocks = true
    };
    SettingsStore.Save(s, tmpPath);
    var loaded = SettingsStore.Load(tmpPath);
    Assert(loaded.Theme == OverlayTheme.CyberNeon, "Settings Theme persisted");
    Assert(loaded.Anchor == OverlayAnchor.BottomRight, "Settings Anchor persisted");
    Assert(loaded.ShowClocks, "Settings ShowClocks persisted");
    AssertNear(loaded.Scale, 1.8, 0.001, "Scale clamped to 1.8");
    AssertNear(loaded.Opacity, 0.35, 0.001, "Opacity clamped to 0.35");
    Assert(loaded.RefreshMs == 100, "RefreshMs clamped to 100");
}
finally
{
    if (File.Exists(tmpPath)) File.Delete(tmpPath);
}

// 5. BenchmarkLogger CSV & summary export
var benchDir = Path.Combine(Path.GetTempPath(), $"frameglass_bench_{Guid.NewGuid():N}");
try
{
    var logger = new BenchmarkLogger();
    Assert(!logger.IsRecording, "Logger starts idle");
    var framesPath = logger.Start("Cyberpunk 2077: Phantom", benchDir);
    Assert(logger.IsRecording, "Logger enters recording state");
    Assert(Path.GetFileName(framesPath).StartsWith("Cyberpunk_2077"), "Game name sanitized safely");

    var t0 = DateTime.UtcNow;
    for (int i = 0; i < 99; i++)
    {
        logger.RecordSample(new TelemetrySnapshot
        {
            ActiveProcess = "Cyberpunk2077",
            Fps = 60.0,
            FrametimeMs = 16.6667,
            CpuUsagePct = 40.0,
            CpuTempC = 70.0,
            CpuPowerW = 45.0,
            GpuUsagePct = 95.0,
            GpuTempC = 74.0,
            GpuPowerW = 110.0,
            GpuVramUsedMb = 6200,
            RamUsedMb = 12400,
            DisplayLatencyMs = 24.0,
            TimestampUtc = t0.AddMilliseconds(i * 100)
        });
    }
    logger.RecordSample(new TelemetrySnapshot
    {
        ActiveProcess = "Cyberpunk2077",
        Fps = 20.0,
        FrametimeMs = 50.0,
        CpuUsagePct = 55.0,
        CpuTempC = 80.0,
        CpuPowerW = 65.0,
        GpuUsagePct = 99.0,
        GpuTempC = 78.0,
        GpuPowerW = 120.0,
        GpuVramUsedMb = 6400,
        RamUsedMb = 12800,
        DisplayLatencyMs = 55.0,
        TimestampUtc = t0.AddMilliseconds(99 * 100)
    });

    var summary = logger.StopAndSave();
    Assert(!logger.IsRecording, "Logger stops cleanly");
    Assert(summary is not null, "Summary returned");
    Assert(summary!.SampleCount == 100, "100 samples recorded");
    AssertNear(summary.Fps1Low ?? 0, 20.0, 0.2, "Benchmark 1% low = 20 FPS");
    AssertNear(summary.MinFps ?? 0, 20.0, 0.2, "Benchmark min FPS = 20");
    AssertNear(summary.MaxFps ?? 0, 60.0, 0.2, "Benchmark max FPS = 60");
    AssertNear(summary.AvgCpuTempC ?? 0, 70.1, 0.1, "Benchmark avg CPU temp");
    Assert(File.Exists(summary.FramesCsvPath), "Frames CSV created");
    Assert(File.Exists(summary.SummaryCsvPath), "Summary CSV created");
    Assert(File.ReadAllLines(summary.FramesCsvPath).Length == 101, "Frames CSV has header + 100 rows");
    Assert(File.ReadAllLines(summary.SummaryCsvPath).Length == 2, "Summary CSV has header + 1 row");
    Assert(logger.StopAndSave() is null, "Double stop returns null safely");
}
finally
{
    if (Directory.Exists(benchDir)) Directory.Delete(benchDir, recursive: true);
}

// 6. GameDetector classification
Assert(!GameDetector.Evaluate(new(100, "explorer", @"C:\Windows\explorer.exe", true, false, true, false)).IsGame, "Desktop/shell is hidden");
Assert(!GameDetector.Evaluate(new(200, "chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe", true, false, false, false)).IsGame, "Fullscreen Chrome is excluded");
Assert(!GameDetector.Evaluate(new(201, "vlc", @"C:\Program Files\VideoLAN\VLC\vlc.exe", true, false, false, false)).IsGame, "Fullscreen VLC is excluded");
Assert(!GameDetector.Evaluate(new(202, "steamwebhelper", @"C:\Program Files (x86)\Steam\bin\cef\steamwebhelper.exe", false, false, false, false)).IsGame, "Steam webhelper is excluded");
Assert(!GameDetector.Evaluate(new(203, "FrameGlass", @"C:\Apps\FrameGlass.exe", false, false, false, true)).IsGame, "Own process is excluded");
Assert(!GameDetector.Evaluate(new(204, "MyRandomApp", @"C:\Tools\MyRandomApp.exe", false, false, false, false)).IsGame, "Windowed desktop app is hidden");
Assert(GameDetector.Evaluate(new(300, "helldivers2", @"C:\Program Files (x86)\Steam\steamapps\common\Helldivers 2\bin\helldivers2.exe", true, false, false, false)).IsGame, "Fullscreen Helldivers 2 is detected");
Assert(GameDetector.Evaluate(new(301, "eldenring", @"D:\SteamLibrary\steamapps\common\ELDEN RING\Game\eldenring.exe", false, false, false, false)).IsGame, "Windowed Steam library game is detected");
Assert(GameDetector.Evaluate(new(302, "CustomEngine", @"C:\Builds\CustomEngine.exe", false, true, false, false)).IsGame, "Active FPS stream triggers detection");
Assert(!GameDetector.IsKnownGamePath(@"C:\Program Files (x86)\Steam\steamapps\common\Helldivers 2\crashreporter.exe"), "Crash reporter ignored");

// 7. ThemeCatalog completeness
Assert(ThemeCatalog.All.Length == 10, "All 10 overlay styles registered");
Assert(ThemeCatalog.All.Select(t => t.Theme).Distinct().Count() == Enum.GetValues<OverlayTheme>().Length, "Every OverlayTheme enum has a catalog entry");
Assert(ThemeCatalog.All.All(t => t.AccentHex.StartsWith('#') && t.SurfaceHex.StartsWith('#')), "All theme swatches are valid hex colors");

// 8. Custom module ordering, migration, deep clone, and appearance validation
var partial = ModuleCatalog.NormalizeOrder([OverlayModuleId.Gpu, OverlayModuleId.Gpu, OverlayModuleId.Fps]);
Assert(partial.Count == ModuleCatalog.DefaultOrder.Length, "NormalizeOrder restores missing modules");
Assert(partial[0] == OverlayModuleId.Gpu && partial[1] == OverlayModuleId.Fps, "NormalizeOrder preserves order and deduplicates");

Assert(ModuleCatalog.MoveItem(partial, 0, 2), "MoveItem moves element forward");
Assert(partial[2] == OverlayModuleId.Gpu, "Moved module sits at target index");
Assert(!ModuleCatalog.MoveItem(partial, -1, 0) && !ModuleCatalog.MoveItem(partial, 0, 99), "MoveItem rejects out-of-range indices");

var custom = new OverlaySettings
{
    ModuleOrder = [OverlayModuleId.Cpu, OverlayModuleId.Gpu, OverlayModuleId.Fps],
    ShowDividers = false,
    ShowBackground = false,
    ShowLabels = false,
    ShowUsagePct = false,
    ShowTemps = true,
    ShowPowerW = false,
    ElementSpacing = 50,
    CornerRadiusOverride = 99,
    FontFamilyName = "Consolas",
    CustomAccentHex = "not-a-hex"
};
var cloned = custom.Clone();
cloned.ModuleOrder[0] = OverlayModuleId.Ram;
Assert(custom.ModuleOrder[0] == OverlayModuleId.Cpu, "Clone deep-copies ModuleOrder");

custom.Clamp();
AssertNear(custom.ElementSpacing, 24, 0.001, "ElementSpacing clamped to 24");
AssertNear(custom.CornerRadiusOverride, 24, 0.001, "CornerRadiusOverride clamped to 24");
Assert(custom.CustomAccentHex is null, "Invalid CustomAccentHex cleared");
Assert(AccentCatalog.IsValidHex("#00E5FF") && !AccentCatalog.IsValidHex("#12345") && !AccentCatalog.IsValidHex("00E5FF"), "Hex validator accurate");

custom.CustomAccentHex = "#FF2E97";
var customPath = Path.Combine(Path.GetTempPath(), $"frameglass_custom_{Guid.NewGuid():N}.json");
try
{
    SettingsStore.Save(custom, customPath);
    var reloaded = SettingsStore.Load(customPath);
    Assert(reloaded.ModuleOrder[0] == OverlayModuleId.Cpu && reloaded.ModuleOrder[1] == OverlayModuleId.Gpu, "Custom ModuleOrder persisted");
    Assert(!reloaded.ShowDividers && !reloaded.ShowBackground && !reloaded.ShowLabels, "Style toggles persisted");
    Assert(reloaded.FontFamilyName == "Consolas" && reloaded.CustomAccentHex == "#FF2E97", "Font & accent persisted");

    reloaded.ResetAppearance();
    Assert(reloaded.ShowDividers && reloaded.ShowBackground && reloaded.ShowLabels, "ResetAppearance restores toggles");
    Assert(reloaded.CustomAccentHex is null && reloaded.CornerRadiusOverride == -1, "ResetAppearance restores defaults");
    Assert(reloaded.ModuleOrder.SequenceEqual(ModuleCatalog.DefaultOrder), "ResetAppearance restores default module order");
}
finally
{
    if (File.Exists(customPath)) File.Delete(customPath);
}

Console.WriteLine($"=== Summary: {passed} passed, {failed} failed ===");
return failed == 0 ? 0 : 1;
