using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using FrameGlass.Interop;
using FrameGlass.Models;
using FrameGlass.Telemetry;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using FontFamily = System.Windows.Media.FontFamily;
using Orientation = System.Windows.Controls.Orientation;
using Point = System.Windows.Point;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace FrameGlass.UI;

public partial class OverlayWindow : Window
{
    private sealed record ThemeStyleSpec(
        string BgHex,
        string BorderHex,
        double BorderThickness,
        string DividerHex,
        string FpsHex,
        string GraphHex,
        string CpuBaseHex,
        string GpuBaseHex,
        string RamHex,
        string FtHex,
        string LatencyHex,
        string MutedHex,
        double CornerRadius,
        Thickness Padding,
        bool HasShadow,
        bool UseLightBackdrop,
        string WarnHex,
        string CritHex,
        string GraphBaseLineHex);

    private readonly TelemetryHub _hub;
    private readonly DispatcherTimer _topmostTimer;
    private FontFamily _monoFont;
    private readonly FontFamily _uiFont;

    private OverlaySettings _settings;
    private TelemetrySnapshot _lastSnapshot = new();
    private HwndSource? _hwndSource;
    private IntPtr _hWnd;
    private bool _dragMode;

    private static readonly Dictionary<string, SolidColorBrush> BrushCache = new(StringComparer.OrdinalIgnoreCase);

    public OverlayWindow(OverlaySettings settings, TelemetryHub hub)
    {
        InitializeComponent();
        _settings = settings.Clone();
        _hub = hub;
        _monoFont = (FontFamily)System.Windows.Application.Current.Resources["MonoFont"];
        _uiFont = (FontFamily)System.Windows.Application.Current.Resources["UiFont"];

        _topmostTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(750)
        };
        _topmostTimer.Tick += (_, _) =>
        {
            if (IsVisible && _hWnd != IntPtr.Zero)
                Win32Interop.KeepTopmost(_hWnd);
        };

        SourceInitialized += OnSourceInitialized;
        Loaded += (_, _) =>
        {
            ApplySettings(_settings);
            Render(_hub.Latest);
            _topmostTimer.Start();
        };
        SizeChanged += (_, _) =>
        {
            if (!_dragMode && _settings.Anchor != OverlayAnchor.Custom)
                PositionWindow();
        };

        _hub.SnapshotUpdated += snap =>
        {
            Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () =>
            {
                _lastSnapshot = snap;
                if (IsVisible) Render(snap);
            });
        };
    }

    public bool IsDragMode => _dragMode;

    public event Action? ToggleBenchmarkRequested;
    public event Action? ToggleRequested;
    public event Action? CycleThemeRequested;
    public event Action? ToggleDragRequested;
    public event Action<OverlaySettings>? SettingsChanged;

    /// <summary>
    /// Creates the Win32 handle and registers global hotkeys without flashing the window on desktop.
    /// </summary>
    public void EnsureHotkeysReady()
    {
        if (_hWnd == IntPtr.Zero)
            _ = new WindowInteropHelper(this).EnsureHandle();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hWnd = new WindowInteropHelper(this).Handle;
        Win32Interop.ApplyOverlayWindowStyle(_hWnd, clickThrough: !_dragMode, showNow: false);

        _hwndSource = HwndSource.FromHwnd(_hWnd);
        _hwndSource?.AddHook(WndProc);

        Win32Interop.RegisterHotKey(_hWnd, Win32Interop.HOTKEY_TOGGLE_BENCHMARK, Win32Interop.MOD_NOREPEAT, Win32Interop.VK_F9);
        Win32Interop.RegisterHotKey(_hWnd, Win32Interop.HOTKEY_TOGGLE_VISIBLE, Win32Interop.MOD_NOREPEAT, Win32Interop.VK_F10);
        Win32Interop.RegisterHotKey(_hWnd, Win32Interop.HOTKEY_CYCLE_THEME, Win32Interop.MOD_NOREPEAT, Win32Interop.VK_F11);
        Win32Interop.RegisterHotKey(_hWnd, Win32Interop.HOTKEY_TOGGLE_DRAG, Win32Interop.MOD_NOREPEAT, Win32Interop.VK_F12);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Interop.WM_HOTKEY)
        {
            switch (wParam.ToInt32())
            {
                case Win32Interop.HOTKEY_TOGGLE_BENCHMARK:
                    ToggleBenchmarkRequested?.Invoke();
                    handled = true;
                    break;
                case Win32Interop.HOTKEY_TOGGLE_VISIBLE:
                    ToggleRequested?.Invoke();
                    handled = true;
                    break;
                case Win32Interop.HOTKEY_CYCLE_THEME:
                    CycleThemeRequested?.Invoke();
                    handled = true;
                    break;
                case Win32Interop.HOTKEY_TOGGLE_DRAG:
                    ToggleDragRequested?.Invoke();
                    handled = true;
                    break;
            }
        }
        return IntPtr.Zero;
    }

    public void ApplySettings(OverlaySettings settings)
    {
        _settings = settings.Clone();
        _monoFont = new FontFamily($"{_settings.FontFamilyName}, Cascadia Mono, Consolas, Segoe UI");
        OverlayScale.ScaleX = _settings.Scale;
        OverlayScale.ScaleY = _settings.Scale;
        Opacity = _settings.Opacity;
        PositionWindow();
        Render(_lastSnapshot);
    }

    public void ShowAndRaise()
    {
        if (!IsVisible) Show();
        Render(_lastSnapshot);
        PositionWindow();
        if (_hWnd != IntPtr.Zero)
            Win32Interop.ApplyOverlayWindowStyle(_hWnd, clickThrough: !_dragMode, showNow: true);
    }

    public void ToggleDragMode()
    {
        _dragMode = !_dragMode;
        DragBadge.Visibility = _dragMode ? Visibility.Visible : Visibility.Collapsed;
        Cursor = _dragMode ? System.Windows.Input.Cursors.SizeAll : System.Windows.Input.Cursors.Arrow;
        if (_hWnd != IntPtr.Zero)
            Win32Interop.ApplyOverlayWindowStyle(_hWnd, clickThrough: !_dragMode, showNow: IsVisible);

        Render(_lastSnapshot);
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_dragMode) return;
        try { DragMove(); } catch { }
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragMode) return;
        _settings.Anchor = OverlayAnchor.Custom;
        _settings.CustomLeft = Left;
        _settings.CustomTop = Top;
        SettingsChanged?.Invoke(_settings.Clone());
    }

    public void PositionWindow()
    {
        var area = SystemParameters.WorkArea;
        double w = ActualWidth > 0 ? ActualWidth : (_settings.Theme == OverlayTheme.VerticalRail ? 175 : 460);
        double h = ActualHeight > 0 ? ActualHeight : (_settings.Theme == OverlayTheme.VerticalRail ? 160 : 44);
        double m = _settings.EdgeMargin;

        switch (_settings.Anchor)
        {
            case OverlayAnchor.TopLeft:
                Left = area.Left + m;
                Top = area.Top + m;
                break;
            case OverlayAnchor.TopCenter:
                Left = area.Left + (area.Width - w) / 2.0;
                Top = area.Top + m;
                break;
            case OverlayAnchor.TopRight:
                Left = area.Right - w - m;
                Top = area.Top + m;
                break;
            case OverlayAnchor.BottomLeft:
                Left = area.Left + m;
                Top = area.Bottom - h - m;
                break;
            case OverlayAnchor.BottomCenter:
                Left = area.Left + (area.Width - w) / 2.0;
                Top = area.Bottom - h - m;
                break;
            case OverlayAnchor.BottomRight:
                Left = area.Right - w - m;
                Top = area.Bottom - h - m;
                break;
            case OverlayAnchor.Custom:
                Left = Math.Clamp(_settings.CustomLeft, area.Left, Math.Max(area.Left, area.Right - 40));
                Top = Math.Clamp(_settings.CustomTop, area.Top, Math.Max(area.Top, area.Bottom - 24));
                break;
        }
    }

    private ThemeStyleSpec GetStyleSpec(OverlayTheme theme, TelemetrySnapshot snap) => theme switch
    {
        OverlayTheme.CyberNeon => new(
            BgHex: "#F0090C12", BorderHex: "#AA00E5FF", BorderThickness: 1, DividerHex: "#5500E5FF",
            FpsHex: "#FFD600", GraphHex: "#00FF9D", CpuBaseHex: ColorThresholds.CyberCpu,
            GpuBaseHex: ColorThresholds.CyberGpu, RamHex: "#F3F4F6", FtHex: "#E2E8F0", LatencyHex: "#C084FC",
            MutedHex: "#8FA3B8", CornerRadius: 9, Padding: new Thickness(11, 5, 11, 5),
            HasShadow: true, UseLightBackdrop: false, WarnHex: "#FFA500", CritHex: "#FF1744",
            GraphBaseLineHex: "#2E00E5FF"),

        OverlayTheme.Esports => new(
            BgHex: "#E512151C", BorderHex: "#3A4252", BorderThickness: 1, DividerHex: "#38404E",
            FpsHex: ColorThresholds.ForFps(snap.Fps, "#FFA500"), GraphHex: ColorThresholds.ForFps(snap.Fps, "#76B900"),
            CpuBaseHex: "#38B6FF", GpuBaseHex: ColorThresholds.GpuNormal, RamHex: "#CBD5E1",
            FtHex: "#E2E8F0", LatencyHex: "#F472B6", MutedHex: "#8E9AAF", CornerRadius: 8,
            Padding: new Thickness(10, 5, 10, 5), HasShadow: true, UseLightBackdrop: false,
            WarnHex: "#FFA500", CritHex: "#FF1744", GraphBaseLineHex: "#26FFFFFF"),

        OverlayTheme.CompactDuo => new(
            BgHex: "#E813161E", BorderHex: "#303846", BorderThickness: 1, DividerHex: "#343A46",
            FpsHex: "#FFA500", GraphHex: "#FFA500", CpuBaseHex: ColorThresholds.CpuNormal,
            GpuBaseHex: ColorThresholds.GpuNormal, RamHex: "#D0D7E2", FtHex: "#E2E8F0", LatencyHex: "#C084FC",
            MutedHex: "#8A94A6", CornerRadius: 10, Padding: new Thickness(12, 7, 12, 7),
            HasShadow: true, UseLightBackdrop: false, WarnHex: "#FFA500", CritHex: "#FF1744",
            GraphBaseLineHex: "#26FFFFFF"),

        OverlayTheme.MinimalCorner => new(
            BgHex: "#00000000", BorderHex: "#00000000", BorderThickness: 0, DividerHex: "#66FFFFFF",
            FpsHex: "#FFFFFF", GraphHex: "#E2E8F0", CpuBaseHex: "#7DD3FC",
            GpuBaseHex: "#86EFAC", RamHex: "#F1F5F9", FtHex: "#F8FAFC", LatencyHex: "#D8B4FE",
            MutedHex: "#D1D5DB", CornerRadius: 0, Padding: new Thickness(4, 2, 4, 2),
            HasShadow: true, UseLightBackdrop: false, WarnHex: "#FBBF24", CritHex: "#FF5252",
            GraphBaseLineHex: "#44FFFFFF"),

        OverlayTheme.VerticalRail => new(
            BgHex: "#E60F131B", BorderHex: "#334155", BorderThickness: 1, DividerHex: "#2A3446",
            FpsHex: "#FFA500", GraphHex: "#38BDF8", CpuBaseHex: "#38BDF8",
            GpuBaseHex: "#4ADE80", RamHex: "#E2E8F0", FtHex: "#CBD5E1", LatencyHex: "#C084FC",
            MutedHex: "#94A3B8", CornerRadius: 11, Padding: new Thickness(12, 9, 12, 9),
            HasShadow: true, UseLightBackdrop: false, WarnHex: "#FFA500", CritHex: "#FF1744",
            GraphBaseLineHex: "#26FFFFFF"),

        OverlayTheme.FrostedLight => new(
            BgHex: "#D6E8EEF5", BorderHex: "#B8FFFFFF", BorderThickness: 1, DividerHex: "#330F172A",
            FpsHex: "#EA580C", GraphHex: "#0284C7", CpuBaseHex: "#0284C7",
            GpuBaseHex: "#15803D", RamHex: "#1E293B", FtHex: "#0F172A", LatencyHex: "#7E22CE",
            MutedHex: "#475569", CornerRadius: 12, Padding: new Thickness(12, 6, 12, 6),
            HasShadow: true, UseLightBackdrop: true, WarnHex: "#D97706", CritHex: "#DC2626",
            GraphBaseLineHex: "#2A0F172A"),

        OverlayTheme.RetroAmber => new(
            BgHex: "#EA15110B", BorderHex: "#CCFFB000", BorderThickness: 1, DividerHex: "#55FFB000",
            FpsHex: "#FFD166", GraphHex: "#FFB000", CpuBaseHex: "#FFB000",
            GpuBaseHex: "#FFA000", RamHex: "#E8A838", FtHex: "#FFD166", LatencyHex: "#FF9F1C",
            MutedHex: "#B58328", CornerRadius: 4, Padding: new Thickness(11, 5, 11, 5),
            HasShadow: true, UseLightBackdrop: false, WarnHex: "#FF6B00", CritHex: "#FF2A2A",
            GraphBaseLineHex: "#33FFB000"),

        OverlayTheme.OledStealth => new(
            BgHex: "#F5000000", BorderHex: "#242424", BorderThickness: 1, DividerHex: "#222222",
            FpsHex: "#D4D4D8", GraphHex: "#71717A", CpuBaseHex: "#7DA7C4",
            GpuBaseHex: "#7DB08D", RamHex: "#A1A1AA", FtHex: "#A1A1AA", LatencyHex: "#A78BFA",
            MutedHex: "#71717A", CornerRadius: 10, Padding: new Thickness(11, 5, 11, 5),
            HasShadow: false, UseLightBackdrop: false, WarnHex: "#D97706", CritHex: "#DC2626",
            GraphBaseLineHex: "#24FFFFFF"),

        OverlayTheme.Vaporwave => new(
            BgHex: "#E8160D2A", BorderHex: "#CCFF2E97", BorderThickness: 1, DividerHex: "#66FF2E97",
            FpsHex: "#FF6EC7", GraphHex: "#00F0FF", CpuBaseHex: "#00F0FF",
            GpuBaseHex: "#00FFC8", RamHex: "#C4B5FD", FtHex: "#F9A8D4", LatencyHex: "#FFD166",
            MutedHex: "#B89CE0", CornerRadius: 14, Padding: new Thickness(12, 6, 12, 6),
            HasShadow: true, UseLightBackdrop: false, WarnHex: "#FFB000", CritHex: "#FF1744",
            GraphBaseLineHex: "#3300F0FF"),

        _ => new( // PillDock
            BgHex: "#E6111318", BorderHex: "#303642", BorderThickness: 1, DividerHex: "#3A404C",
            FpsHex: "#FFA500", GraphHex: "#FFA500", CpuBaseHex: "#38B6FF",
            GpuBaseHex: ColorThresholds.GpuNormal, RamHex: "#E2E8F0", FtHex: "#E2E8F0", LatencyHex: "#C084FC",
            MutedHex: "#8B95A5", CornerRadius: 13, Padding: new Thickness(11, 5, 11, 5),
            HasShadow: true, UseLightBackdrop: false, WarnHex: "#FFA500", CritHex: "#FF1744",
            GraphBaseLineHex: "#26FFFFFF")
    };

    private string TempColor(double? tempC, string normalHex, ThemeStyleSpec s)
    {
        if (tempC is null || double.IsNaN(tempC.Value)) return normalHex;
        if (tempC.Value >= _settings.TempCritC) return s.CritHex;
        if (tempC.Value >= _settings.TempWarnC) return s.WarnHex;
        return normalHex;
    }

    private void Render(TelemetrySnapshot snap)
    {
        var theme = _settings.Theme;
        var st = GetStyleSpec(theme, snap);

        // Apply custom accent override if user picked one.
        if (AccentCatalog.IsValidHex(_settings.CustomAccentHex) && _settings.CustomAccentHex is { } accent)
        {
            st = st with
            {
                FpsHex = accent,
                GraphHex = accent,
                BorderHex = st.BorderThickness > 0 && theme != OverlayTheme.MinimalCorner ? accent : st.BorderHex
            };
        }

        bool showBg = _settings.ShowBackground && theme != OverlayTheme.MinimalCorner;
        double cornerRadius = _settings.CornerRadiusOverride >= 0 ? _settings.CornerRadiusOverride : st.CornerRadius;

        CardBorder.Background = GetBrush(showBg ? st.BgHex : "#00000000");
        CardBorder.BorderBrush = GetBrush(_dragMode ? "#00E5FF" : (showBg ? st.BorderHex : "#00000000"));
        CardBorder.BorderThickness = new Thickness(_dragMode ? Math.Max(1, st.BorderThickness) : (showBg ? st.BorderThickness : 0));
        CardBorder.CornerRadius = new CornerRadius(showBg ? cornerRadius : 0);
        CardBorder.Padding = showBg ? st.Padding : new Thickness(4, 2, 4, 2);

        if (st.HasShadow || !showBg)
        {
            CardBorder.Effect = !showBg
                ? new DropShadowEffect { BlurRadius = 5, ShadowDepth = 1.5, Opacity = 0.92, Color = Colors.Black }
                : new DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = st.UseLightBackdrop ? 0.25 : 0.45, Color = Colors.Black };
        }
        else
        {
            CardBorder.Effect = null;
        }

        string cpuColor = TempColor(snap.CpuTempC, st.CpuBaseHex, st);
        string gpuColor = TempColor(snap.GpuTempC, st.GpuBaseHex, st);

        ContentHost.Children.Clear();

        var order = ModuleCatalog.NormalizeOrder(_settings.ModuleOrder);
        var enabledOrder = order.Where(id => _settings.IsModuleEnabled(id)).ToList();

        if (theme == OverlayTheme.VerticalRail)
        {
            ContentHost.Children.Add(RenderVerticalRail(snap, st, cpuColor, gpuColor, enabledOrder));
            return;
        }

        if (theme == OverlayTheme.CompactDuo)
        {
            ContentHost.Children.Add(RenderCompactDuo(snap, st, cpuColor, gpuColor, enabledOrder));
            return;
        }

        // Single-row horizontal bar following the user's exact custom module order!
        var bar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        bool sep = false;

        if (snap.IsRecordingBenchmark)
            AddItem(bar, ref sep, st.DividerHex, BuildRecBadge(snap.BenchmarkElapsedSec));

        foreach (var id in enabledOrder)
        {
            var el = BuildHorizontalModule(id, snap, st, cpuColor, gpuColor);
            if (el is not null)
                AddItem(bar, ref sep, st.DividerHex, el);
        }

        if (bar.Children.Count == 0)
            bar.Children.Add(MakeText("FrameGlass — Enable modules in Settings", 11.5, FontWeights.SemiBold, st.MutedHex, mono: false));

        ContentHost.Children.Add(bar);
    }

    private UIElement? BuildHorizontalModule(OverlayModuleId id, TelemetrySnapshot snap, ThemeStyleSpec st, string cpuColor, string gpuColor) => id switch
    {
        OverlayModuleId.AppName => !string.IsNullOrWhiteSpace(snap.ActiveProcess)
            ? MakeText(TrimName(snap.ActiveProcess, 14), 11, FontWeights.SemiBold, st.MutedHex, mono: false)
            : null,
        OverlayModuleId.Fps => BuildFpsBlock(snap, st.FpsHex, st.FtHex, st.MutedHex, _settings.ShowOnePercentLow),
        OverlayModuleId.Graph => BuildGraph(snap.FrametimeHistory, st.GraphHex, st.GraphBaseLineHex, 64, 18),
        OverlayModuleId.Frametime => BuildTagValue("", snap.FrametimeMs.HasValue ? $"{snap.FrametimeMs.Value:0.0}" : "--", "ms", st.FtHex, st.MutedHex),
        OverlayModuleId.Latency => snap.DisplayLatencyMs.HasValue
            ? BuildTagValue(_settings.ShowLabels ? "LAT" : "", $"{snap.DisplayLatencyMs:0.0}", "ms", st.LatencyHex, st.MutedHex)
            : null,
        OverlayModuleId.Cpu => BuildCpuBlock(snap, cpuColor, st.MutedHex),
        OverlayModuleId.Ram => BuildRamBlock(snap, st.RamHex, st.MutedHex),
        OverlayModuleId.Gpu => BuildGpuBlock(snap, gpuColor, st.MutedHex),
        _ => null
    };

    private UIElement RenderCompactDuo(TelemetrySnapshot snap, ThemeStyleSpec st, string cpuColor, string gpuColor, List<OverlayModuleId> enabledOrder)
    {
        var stack = new StackPanel { Orientation = Orientation.Vertical };
        var row1 = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var row2 = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        // Split the user's custom order cleanly across two balanced rows.
        int splitAt = (int)Math.Ceiling(enabledOrder.Count / 2.0);
        if (enabledOrder.Count <= 2) splitAt = enabledOrder.Count;

        bool d1 = false;
        if (snap.IsRecordingBenchmark) AddItem(row1, ref d1, st.DividerHex, BuildRecBadge(snap.BenchmarkElapsedSec));

        for (int i = 0; i < splitAt && i < enabledOrder.Count; i++)
        {
            var el = BuildHorizontalModule(enabledOrder[i], snap, st, cpuColor, gpuColor);
            if (el is not null) AddItem(row1, ref d1, st.DividerHex, el);
        }

        bool d2 = false;
        for (int i = splitAt; i < enabledOrder.Count; i++)
        {
            var el = BuildHorizontalModule(enabledOrder[i], snap, st, cpuColor, gpuColor);
            if (el is not null) AddItem(row2, ref d2, st.DividerHex, el);
        }

        if (row1.Children.Count > 0) stack.Children.Add(row1);
        if (row1.Children.Count > 0 && row2.Children.Count > 0 && _settings.ShowDividers)
            stack.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 4, 0, 4), Background = GetBrush(st.DividerHex) });
        else if (row1.Children.Count > 0 && row2.Children.Count > 0)
            stack.Children.Add(new Border { Height = 4 });
        if (row2.Children.Count > 0) stack.Children.Add(row2);
        if (stack.Children.Count == 0) stack.Children.Add(MakeText("FrameGlass", 12, FontWeights.SemiBold, st.MutedHex));
        return stack;
    }

    private UIElement RenderVerticalRail(TelemetrySnapshot snap, ThemeStyleSpec st, string cpuColor, string gpuColor, List<OverlayModuleId> enabledOrder)
    {
        var stack = new StackPanel { Orientation = Orientation.Vertical, MinWidth = 148 };

        if (snap.IsRecordingBenchmark)
        {
            stack.Children.Add(BuildRecBadge(snap.BenchmarkElapsedSec));
            if (_settings.ShowDividers)
                stack.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 4, 0, 5), Background = GetBrush(st.DividerHex) });
        }

        foreach (var id in enabledOrder)
        {
            switch (id)
            {
                case OverlayModuleId.AppName:
                    if (!string.IsNullOrWhiteSpace(snap.ActiveProcess))
                        stack.Children.Add(MakeText(TrimName(snap.ActiveProcess, 18), 10, FontWeights.Bold, st.MutedHex, margin: new Thickness(0, 0, 0, 4), mono: false));
                    break;
                case OverlayModuleId.Fps:
                    var top = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
                    var fpsText = snap.Fps.HasValue ? $"{Math.Round(snap.Fps.Value):0}" : "--";
                    top.Children.Add(MakeText(fpsText, 21, FontWeights.Bold, st.FpsHex));
                    var right = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
                    if (_settings.ShowLabels) right.Children.Add(MakeText("FPS", 9, FontWeights.Bold, st.MutedHex, mono: false));
                    if (_settings.ShowOnePercentLow && snap.Fps1Low.HasValue)
                        right.Children.Add(MakeText($"1%L {Math.Round(snap.Fps1Low.Value):0}", 9.5, FontWeights.SemiBold, st.FtHex));
                    DockPanel.SetDock(right, Dock.Right);
                    top.Children.Add(right);
                    stack.Children.Add(top);
                    break;
                case OverlayModuleId.Graph:
                    var g = BuildGraph(snap.FrametimeHistory, st.GraphHex, st.GraphBaseLineHex, 148, 22);
                    stack.Children.Add(new Border { Margin = new Thickness(0, 2, 0, 4), Child = g });
                    break;
                case OverlayModuleId.Frametime:
                    stack.Children.Add(BuildRailRow(_settings.ShowLabels ? "FRAME" : "", snap.FrametimeMs.HasValue ? $"{snap.FrametimeMs.Value:0.0} ms" : "--", st.FtHex, st.MutedHex));
                    break;
                case OverlayModuleId.Latency:
                    if (snap.DisplayLatencyMs.HasValue)
                        stack.Children.Add(BuildRailRow(_settings.ShowLabels ? "LAT" : "", $"{snap.DisplayLatencyMs:0.0} ms", st.LatencyHex, st.MutedHex));
                    break;
                case OverlayModuleId.Gpu:
                    stack.Children.Add(BuildRailRow(_settings.ShowLabels ? "GPU" : "", FormatHardwareParts(snap.GpuUsagePct, snap.GpuTempC, snap.GpuPowerW), gpuColor, st.MutedHex));
                    if (snap.GpuVramUsedMb.HasValue)
                        stack.Children.Add(BuildRailRow(_settings.ShowLabels ? "VRAM" : "", FormatMem(snap.GpuVramUsedMb.Value), gpuColor, st.MutedHex));
                    break;
                case OverlayModuleId.Cpu:
                    stack.Children.Add(BuildRailRow(_settings.ShowLabels ? "CPU" : "", FormatHardwareParts(snap.CpuUsagePct, snap.CpuTempC, snap.CpuPowerW), cpuColor, st.MutedHex));
                    break;
                case OverlayModuleId.Ram:
                    stack.Children.Add(BuildRailRow(_settings.ShowLabels ? "RAM" : "", snap.RamUsedMb.HasValue ? FormatMem(snap.RamUsedMb.Value) : "--", st.RamHex, st.MutedHex));
                    break;
            }
        }

        return stack;
    }

    private string FormatHardwareParts(double? usage, double? temp, double? power)
    {
        var parts = new List<string>(3);
        if (_settings.ShowUsagePct) parts.Add(usage.HasValue ? $"{Math.Round(usage.Value):0}%" : "--%");
        if (_settings.ShowTemps && temp.HasValue) parts.Add($"{Math.Round(temp.Value):0}°C");
        if (_settings.ShowPowerW && power.HasValue) parts.Add($"{Math.Round(power.Value):0}W");
        return parts.Count > 0 ? string.Join("  ", parts) : "--";
    }

    private UIElement BuildRailRow(string label, string value, string valueHex, string mutedHex)
    {
        var dp = new DockPanel { Margin = new Thickness(0, 1.5, 0, 1.5) };
        var lbl = MakeText(label, 9.5, FontWeights.Bold, mutedHex, mono: false);
        DockPanel.SetDock(lbl, Dock.Left);
        var val = MakeText(value, 11.5, FontWeights.SemiBold, valueHex);
        val.HorizontalAlignment = System.Windows.HorizontalAlignment.Right;
        dp.Children.Add(lbl);
        dp.Children.Add(val);
        return dp;
    }

    private string FmtInt(double? val, string unit) => val.HasValue ? $"{Math.Round(val.Value):0}{unit}" : "";

    private string FormatMem(double mb) =>
        _settings.UseGigabytes ? $"{mb / 1024.0:0.0} GB" : $"{Math.Round(mb):0} MB";

    private UIElement BuildRecBadge(double elapsedSec)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, elapsedSec));
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        p.Children.Add(new Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = GetBrush("#FF1744"),
            Margin = new Thickness(0, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        p.Children.Add(MakeText($"REC {(int)ts.TotalMinutes}:{ts.Seconds:00}", 10.5, FontWeights.Bold, "#FF5252"));
        return p;
    }

    private UIElement BuildFpsBlock(TelemetrySnapshot snap, string fpsHex, string lowHex, string mutedHex, bool include1Low)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        string fpsText = snap.Fps.HasValue ? $"{Math.Round(snap.Fps.Value):0}" : "--";
        p.Children.Add(MakeText(fpsText, 14.5, FontWeights.Bold, fpsHex));
        p.Children.Add(MakeText("FPS", 9.5, FontWeights.SemiBold, mutedHex, margin: new Thickness(2.5, 2.5, 0, 0), mono: false));

        if (include1Low && snap.Fps1Low.HasValue)
        {
            p.Children.Add(MakeText($"{Math.Round(snap.Fps1Low.Value):0}", 12, FontWeights.SemiBold, lowHex, margin: new Thickness(8, 0.5, 0, 0)));
            p.Children.Add(MakeText("1%L", 9, FontWeights.SemiBold, mutedHex, margin: new Thickness(2, 2.5, 0, 0), mono: false));
        }
        return p;
    }

    private UIElement BuildCpuBlock(TelemetrySnapshot snap, string colorHex, string mutedHex)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (_settings.ShowLabels)
            p.Children.Add(MakeText("CPU", 9.5, FontWeights.Bold, colorHex, margin: new Thickness(0, 1, 5, 0), mono: false));

        bool hasPrev = false;
        if (_settings.ShowUsagePct)
        {
            string usage = snap.CpuUsagePct.HasValue ? $"{Math.Round(snap.CpuUsagePct.Value):0}" : "--";
            p.Children.Add(MakeText(usage, 12.5, FontWeights.SemiBold, colorHex));
            p.Children.Add(MakeText("%", 9.5, FontWeights.Normal, mutedHex, margin: new Thickness(1, 1.5, 0, 0)));
            hasPrev = true;
        }

        if (_settings.ShowTemps && snap.CpuTempC.HasValue)
        {
            p.Children.Add(MakeText($"{Math.Round(snap.CpuTempC.Value):0}", 12.5, FontWeights.SemiBold, colorHex, margin: new Thickness(hasPrev ? 6 : 0, 0, 0, 0)));
            p.Children.Add(MakeText("°C", 9.5, FontWeights.Normal, mutedHex, margin: new Thickness(1, 1.5, 0, 0)));
            hasPrev = true;
        }

        if (_settings.ShowPowerW && snap.CpuPowerW.HasValue)
        {
            p.Children.Add(MakeText($"{Math.Round(snap.CpuPowerW.Value):0}", 12.5, FontWeights.SemiBold, colorHex, margin: new Thickness(hasPrev ? 6 : 0, 0, 0, 0)));
            p.Children.Add(MakeText("W", 9.5, FontWeights.Normal, mutedHex, margin: new Thickness(1, 1.5, 0, 0)));
            hasPrev = true;
        }

        if (_settings.ShowClocks && snap.CpuClockMhz.HasValue)
        {
            p.Children.Add(MakeText($"{snap.CpuClockMhz.Value:0}", 11.5, FontWeights.Normal, mutedHex, margin: new Thickness(hasPrev ? 6 : 0, 0.5, 0, 0)));
            p.Children.Add(MakeText("MHz", 8.5, FontWeights.Normal, mutedHex, margin: new Thickness(1, 2, 0, 0)));
        }

        return p;
    }

    private UIElement BuildRamBlock(TelemetrySnapshot snap, string colorHex, string mutedHex)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (_settings.ShowLabels)
            p.Children.Add(MakeText("RAM", 9.5, FontWeights.Bold, mutedHex, margin: new Thickness(0, 1, 5, 0), mono: false));

        if (snap.RamUsedMb.HasValue)
        {
            if (_settings.UseGigabytes)
            {
                p.Children.Add(MakeText($"{snap.RamUsedMb.Value / 1024.0:0.0}", 12.5, FontWeights.SemiBold, colorHex));
                p.Children.Add(MakeText("GB", 9.5, FontWeights.Normal, mutedHex, margin: new Thickness(1.5, 1.5, 0, 0)));
            }
            else
            {
                p.Children.Add(MakeText($"{Math.Round(snap.RamUsedMb.Value):0}", 12.5, FontWeights.SemiBold, colorHex));
                p.Children.Add(MakeText("MB", 9.5, FontWeights.Normal, mutedHex, margin: new Thickness(1.5, 1.5, 0, 0)));
            }
        }
        else
        {
            p.Children.Add(MakeText("--", 12.5, FontWeights.SemiBold, colorHex));
        }

        return p;
    }

    private UIElement BuildGpuBlock(TelemetrySnapshot snap, string colorHex, string mutedHex)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (_settings.ShowLabels)
            p.Children.Add(MakeText("GPU", 9.5, FontWeights.Bold, colorHex, margin: new Thickness(0, 1, 5, 0), mono: false));

        bool hasPrev = false;
        if (_settings.ShowUsagePct)
        {
            string usage = snap.GpuUsagePct.HasValue ? $"{Math.Round(snap.GpuUsagePct.Value):0}" : "--";
            p.Children.Add(MakeText(usage, 12.5, FontWeights.SemiBold, colorHex));
            p.Children.Add(MakeText("%", 9.5, FontWeights.Normal, mutedHex, margin: new Thickness(1, 1.5, 0, 0)));
            hasPrev = true;
        }

        if (_settings.ShowTemps && snap.GpuTempC.HasValue)
        {
            p.Children.Add(MakeText($"{Math.Round(snap.GpuTempC.Value):0}", 12.5, FontWeights.SemiBold, colorHex, margin: new Thickness(hasPrev ? 6 : 0, 0, 0, 0)));
            p.Children.Add(MakeText("°C", 9.5, FontWeights.Normal, mutedHex, margin: new Thickness(1, 1.5, 0, 0)));
            hasPrev = true;
        }

        if (_settings.ShowPowerW && snap.GpuPowerW.HasValue)
        {
            p.Children.Add(MakeText($"{Math.Round(snap.GpuPowerW.Value):0}", 12.5, FontWeights.SemiBold, colorHex, margin: new Thickness(hasPrev ? 6 : 0, 0, 0, 0)));
            p.Children.Add(MakeText("W", 9.5, FontWeights.Normal, mutedHex, margin: new Thickness(1, 1.5, 0, 0)));
            hasPrev = true;
        }

        if (snap.GpuVramUsedMb.HasValue)
        {
            p.Children.Add(MakeText(
                _settings.UseGigabytes ? $"{snap.GpuVramUsedMb.Value / 1024.0:0.0}" : $"{Math.Round(snap.GpuVramUsedMb.Value):0}",
                12.5, FontWeights.SemiBold, colorHex, margin: new Thickness(hasPrev ? 6 : 0, 0, 0, 0)));
            p.Children.Add(MakeText(_settings.UseGigabytes ? "GB" : "MB", 9.5, FontWeights.Normal, mutedHex, margin: new Thickness(1.5, 1.5, 0, 0)));
            hasPrev = true;
        }

        if (_settings.ShowClocks && snap.GpuClockMhz.HasValue)
        {
            p.Children.Add(MakeText($"{snap.GpuClockMhz.Value:0}", 11.5, FontWeights.Normal, mutedHex, margin: new Thickness(hasPrev ? 6 : 0, 0.5, 0, 0)));
            p.Children.Add(MakeText("MHz", 8.5, FontWeights.Normal, mutedHex, margin: new Thickness(1, 2, 0, 0)));
        }

        return p;
    }

    private UIElement BuildTagValue(string tag, string value, string unit, string valueHex, string mutedHex)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (!string.IsNullOrEmpty(tag))
            p.Children.Add(MakeText(tag, 9, FontWeights.Bold, mutedHex, margin: new Thickness(0, 1.5, 4, 0), mono: false));
        p.Children.Add(MakeText(value, 12.5, FontWeights.SemiBold, valueHex));
        if (!string.IsNullOrEmpty(unit))
            p.Children.Add(MakeText(unit, 9.5, FontWeights.Normal, mutedHex, margin: new Thickness(1.5, 1.5, 0, 0)));
        return p;
    }

    private static UIElement BuildGraph(double[] history, string lineHex, string baselineHex, double width, double height)
    {
        var canvas = new Canvas
        {
            Width = width,
            Height = height,
            ClipToBounds = true,
            VerticalAlignment = VerticalAlignment.Center
        };

        canvas.Children.Add(new Line
        {
            X1 = 0, X2 = width, Y1 = height - 1, Y2 = height - 1,
            Stroke = GetBrush(baselineHex), StrokeThickness = 1
        });

        if (history.Length < 2)
        {
            canvas.Children.Add(new Line
            {
                X1 = 0, X2 = width, Y1 = height * 0.65, Y2 = height * 0.65,
                Stroke = GetBrush(baselineHex), StrokeThickness = 1, StrokeDashArray = [2, 2]
            });
            return canvas;
        }

        double maxMs = Math.Max(33.3, history.Max() * 1.15);
        maxMs = Math.Min(maxMs, 100.0);

        var linePts = new PointCollection(history.Length);
        var fillPts = new PointCollection(history.Length + 2) { new Point(0, height) };

        double stepX = width / Math.Max(1, history.Length - 1);
        for (int i = 0; i < history.Length; i++)
        {
            double x = i * stepX;
            double clamped = Math.Clamp(history[i], 0, maxMs);
            double y = height - (clamped / maxMs) * (height - 2) - 1;
            var pt = new Point(x, y);
            linePts.Add(pt);
            fillPts.Add(pt);
        }
        fillPts.Add(new Point((history.Length - 1) * stepX, height));

        var baseColor = (Color)ColorConverter.ConvertFromString(lineHex);
        var fillBrush = new LinearGradientBrush(
            Color.FromArgb(90, baseColor.R, baseColor.G, baseColor.B),
            Color.FromArgb(8, baseColor.R, baseColor.G, baseColor.B),
            new Point(0, 0), new Point(0, 1));

        canvas.Children.Add(new Polygon { Points = fillPts, Fill = fillBrush });
        canvas.Children.Add(new Polyline { Points = linePts, Stroke = GetBrush(lineHex), StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round });
        return canvas;
    }

    private void AddItem(StackPanel container, ref bool needDivider, string dividerHex, UIElement element)
    {
        if (needDivider)
        {
            double gap = Math.Clamp(_settings.ElementSpacing, 4, 24);
            if (_settings.ShowDividers)
            {
                container.Children.Add(new Border
                {
                    Width = 1,
                    Height = 14,
                    Margin = new Thickness(gap, 0, gap, 0),
                    Background = GetBrush(dividerHex),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            else
            {
                container.Children.Add(new Border { Width = gap * 1.4 });
            }
        }
        container.Children.Add(element);
        needDivider = true;
    }

    private TextBlock MakeText(string text, double size, FontWeight weight, string hex, Thickness? margin = null, bool mono = true)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = weight,
            FontFamily = mono ? _monoFont : _uiFont,
            Foreground = GetBrush(hex),
            VerticalAlignment = VerticalAlignment.Center
        };
        if (margin.HasValue) tb.Margin = margin.Value;
        return tb;
    }

    private static string TrimName(string name, int maxLen) =>
        name.Length <= maxLen ? name : name[..(maxLen - 1)] + "…";

    private static Brush GetBrush(string hex)
    {
        if (BrushCache.TryGetValue(hex, out var cached)) return cached;
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        BrushCache[hex] = brush;
        return brush;
    }

    public void Cleanup()
    {
        _topmostTimer.Stop();
        if (_hWnd != IntPtr.Zero)
        {
            Win32Interop.UnregisterHotKey(_hWnd, Win32Interop.HOTKEY_TOGGLE_BENCHMARK);
            Win32Interop.UnregisterHotKey(_hWnd, Win32Interop.HOTKEY_TOGGLE_VISIBLE);
            Win32Interop.UnregisterHotKey(_hWnd, Win32Interop.HOTKEY_CYCLE_THEME);
            Win32Interop.UnregisterHotKey(_hWnd, Win32Interop.HOTKEY_TOGGLE_DRAG);
        }
        _hwndSource?.Dispose();
        _hwndSource = null;
    }
}
