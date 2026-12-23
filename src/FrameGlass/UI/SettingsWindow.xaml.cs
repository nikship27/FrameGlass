using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using FrameGlass.Interop;
using FrameGlass.Models;
using FrameGlass.Telemetry;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Orientation = System.Windows.Controls.Orientation;

namespace FrameGlass.UI;

public partial class SettingsWindow : Window
{
    private readonly TelemetryHub _hub;
    private readonly OverlayWindow _overlay;
    private readonly DispatcherTimer _statusTimer;
    private readonly List<(Border Card, OverlayTheme Theme)> _themeCards = [];
    private OverlaySettings _settings;
    private bool _suppressEvents = true;

    public SettingsWindow(OverlaySettings settings, TelemetryHub hub, OverlayWindow overlay)
    {
        _suppressEvents = true;
        InitializeComponent();
        _settings = settings.Clone();
        _hub = hub;
        _overlay = overlay;

        BuildThemeCards();
        SyncFromSettings(_settings);
        UpdateDragState(_overlay.IsDragMode);
        AdminBanner.Visibility = Win32Interop.IsAdministrator() ? Visibility.Collapsed : Visibility.Visible;
        TxtConfigPath.Text = $"Config: {SettingsStore.DefaultPath}";

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _statusTimer.Tick += (_, _) => UpdateStatusBadges();
        _statusTimer.Start();
        UpdateStatusBadges();

        Closed += (_, _) => _statusTimer.Stop();
    }

    public event Action<OverlaySettings>? SettingsChanged;
    public event Action? RestartAsAdminRequested;

    private void BuildThemeCards()
    {
        ThemeGrid.Children.Clear();
        _themeCards.Clear();

        foreach (var desc in ThemeCatalog.All)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1.2),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 0, 7, 7),
                Cursor = System.Windows.Input.Cursors.Hand,
                Tag = desc.Theme
            };

            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            // Mini color swatch pill representing surface + accent
            var swatch = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(6),
                Background = MakeBrush(desc.SurfaceHex),
                BorderBrush = MakeBrush(desc.AccentHex),
                BorderThickness = new Thickness(2),
                Margin = new Thickness(0, 0, 9, 0),
                Child = new Ellipse
                {
                    Width = 6,
                    Height = 6,
                    Fill = MakeBrush(desc.AccentHex)
                }
            };

            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            textStack.Children.Add(new TextBlock
            {
                Text = desc.DisplayName,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = MakeBrush("#E5EAF2")
            });
            textStack.Children.Add(new TextBlock
            {
                Text = desc.Subtitle,
                FontSize = 10,
                Foreground = MakeBrush("#8896AA")
            });

            row.Children.Add(swatch);
            row.Children.Add(textStack);
            card.Child = row;

            var chosen = desc.Theme;
            card.MouseLeftButtonUp += (_, _) =>
            {
                _settings.Theme = chosen;
                HighlightActiveTheme();
                SettingsChanged?.Invoke(_settings.Clone());
            };

            ThemeGrid.Children.Add(card);
            _themeCards.Add((card, chosen));
        }
    }

    public void SyncFromSettings(OverlaySettings settings)
    {
        _suppressEvents = true;
        _settings = settings.Clone();

        SliderScale.Value = _settings.Scale;
        TxtScaleVal.Text = $"{_settings.Scale:0.00}×";
        SliderOpacity.Value = _settings.Opacity;
        TxtOpacityVal.Text = $"{Math.Round(_settings.Opacity * 100):0}%";
        SliderRefresh.Value = _settings.RefreshMs;
        TxtRefreshVal.Text = $"{_settings.RefreshMs}ms";

        ChkGameOnly.IsChecked = _settings.OnlyShowInGames;
        ChkPreview.IsChecked = _settings.PreviewWhenSettingsOpen;
        ChkFps.IsChecked = _settings.ShowFps;
        Chk1Low.IsChecked = _settings.ShowOnePercentLow;
        ChkFrametime.IsChecked = _settings.ShowFrametime;
        ChkGraph.IsChecked = _settings.ShowGraph;
        ChkCpu.IsChecked = _settings.ShowCpu;
        ChkRam.IsChecked = _settings.ShowRam;
        ChkGpu.IsChecked = _settings.ShowGpu;
        ChkClocks.IsChecked = _settings.ShowClocks;
        ChkLatency.IsChecked = _settings.ShowLatency;
        ChkAppName.IsChecked = _settings.ShowProcessName;
        ChkGB.IsChecked = _settings.UseGigabytes;
        ChkLhm.IsChecked = _settings.UseLibreHardwareMonitor;
        ChkMahm.IsChecked = _settings.UseMahmFallback;
        ChkRtss.IsChecked = _settings.UseRtssFpsFallback;

        HighlightActiveTheme();
        _suppressEvents = false;
    }

    public void UpdateDragState(bool isDragMode)
    {
        BtnDrag.Content = isDragMode ? "Lock Overlay (F12)" : "Unlock Drag (F12)";
        BtnDrag.Background = MakeBrush(isDragMode ? "#00E5FF" : "#1E293B");
        BtnDrag.Foreground = MakeBrush(isDragMode ? "#0A0D12" : "#00E5FF");
    }

    private void UpdateStatusBadges()
    {
        var snap = _hub.Latest;
        TxtGameState.Text = snap.IsGameActive ? $"Game: {snap.GameDetectionReason}" : $"Hidden: {snap.GameDetectionReason}";
        TxtGameState.Foreground = MakeBrush(snap.IsGameActive ? "#4ADE80" : "#A78BFA");
        TxtFpsSource.Text = $"FPS: {snap.FpsSource}";
        TxtGpuSource.Text = $"GPU: {snap.GpuSource}";
        TxtCpuSource.Text = $"CPU: {snap.CpuSource} ({_hub.LhmStatus})";

        if (snap.IsRecordingBenchmark)
        {
            var ts = TimeSpan.FromSeconds(Math.Max(0, snap.BenchmarkElapsedSec));
            TxtBenchStatus.Text = $"● REC {(int)ts.TotalMinutes}:{ts.Seconds:00} · {snap.BenchmarkSamples} samples";
            TxtBenchStatus.Foreground = MakeBrush("#FF5252");
            BtnBenchToggle.Content = "Stop (F9)";
            BtnBenchToggle.Background = MakeBrush("#475569");
        }
        else
        {
            TxtBenchStatus.Text = "Ready to record per-game FPS & telemetry CSV";
            TxtBenchStatus.Foreground = MakeBrush("#D8DEE9");
            BtnBenchToggle.Content = "Record (F9)";
            BtnBenchToggle.Background = MakeBrush("#DC2626");
        }

        if (_hub.LastBenchmarkSummary is { } s)
        {
            string fpsPart = s.AvgFps.HasValue ? $"Avg {s.AvgFps:0.0} | 1%L {s.Fps1Low:0.0} | 0.1%L {s.Fps01Low:0.0}" : "No FPS samples";
            TxtBenchSummary.Text = $"Last: {s.Application} ({s.DurationSec:0.0}s) · {fpsPart}";
        }
    }

    private void HighlightActiveTheme()
    {
        foreach (var (card, theme) in _themeCards)
        {
            bool active = _settings.Theme == theme;
            card.BorderBrush = MakeBrush(active ? "#00E5FF" : "#283141");
            card.Background = MakeBrush(active ? "#122636" : "#1A202C");
        }
    }

    private void OnAnchorClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse<OverlayAnchor>(tag, out var anchor))
        {
            _settings.Anchor = anchor;
            SettingsChanged?.Invoke(_settings.Clone());
        }
    }

    private void OnSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents || !IsLoaded || SliderScale is null || SliderOpacity is null || SliderRefresh is null) return;
        _settings.Scale = SliderScale.Value;
        _settings.Opacity = SliderOpacity.Value;
        _settings.RefreshMs = (int)Math.Round(SliderRefresh.Value);

        if (TxtScaleVal is not null) TxtScaleVal.Text = $"{_settings.Scale:0.00}×";
        if (TxtOpacityVal is not null) TxtOpacityVal.Text = $"{Math.Round(_settings.Opacity * 100):0}%";
        if (TxtRefreshVal is not null) TxtRefreshVal.Text = $"{_settings.RefreshMs}ms";
        SettingsChanged?.Invoke(_settings.Clone());
    }

    private void OnToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents || !IsLoaded || ChkFps is null) return;
        _settings.OnlyShowInGames = ChkGameOnly.IsChecked == true;
        _settings.PreviewWhenSettingsOpen = ChkPreview.IsChecked == true;
        _settings.ShowFps = ChkFps.IsChecked == true;
        _settings.ShowOnePercentLow = Chk1Low.IsChecked == true;
        _settings.ShowFrametime = ChkFrametime.IsChecked == true;
        _settings.ShowGraph = ChkGraph.IsChecked == true;
        _settings.ShowCpu = ChkCpu.IsChecked == true;
        _settings.ShowRam = ChkRam.IsChecked == true;
        _settings.ShowGpu = ChkGpu.IsChecked == true;
        _settings.ShowClocks = ChkClocks.IsChecked == true;
        _settings.ShowLatency = ChkLatency.IsChecked == true;
        _settings.ShowProcessName = ChkAppName.IsChecked == true;
        _settings.UseGigabytes = ChkGB.IsChecked == true;
        _settings.UseLibreHardwareMonitor = ChkLhm.IsChecked == true;
        _settings.UseMahmFallback = ChkMahm.IsChecked == true;
        _settings.UseRtssFpsFallback = ChkRtss.IsChecked == true;
        SettingsChanged?.Invoke(_settings.Clone());
    }

    private void OnBenchmarkToggleClick(object sender, RoutedEventArgs e)
    {
        _hub.ToggleBenchmark();
        UpdateStatusBadges();
    }

    private void OnOpenBenchFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_hub.BenchmarkDirectory);
            Process.Start(new ProcessStartInfo { FileName = _hub.BenchmarkDirectory, UseShellExecute = true });
        }
        catch { }
    }

    private void OnToggleDragClick(object sender, RoutedEventArgs e)
    {
        _overlay.ToggleDragMode();
        UpdateDragState(_overlay.IsDragMode);
    }

    private void OnRestartAdminClick(object sender, RoutedEventArgs e) =>
        RestartAsAdminRequested?.Invoke();

    private static SolidColorBrush MakeBrush(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
