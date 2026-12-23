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
using CheckBox = System.Windows.Controls.CheckBox;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using DataFormats = System.Windows.DataFormats;
using DragDropEffects = System.Windows.DragDropEffects;
using DragEventArgs = System.Windows.DragEventArgs;
using Orientation = System.Windows.Controls.Orientation;

namespace FrameGlass.UI;

public partial class SettingsWindow : Window
{
    private const string DragDataFormat = "FrameGlass.ModuleId";

    private readonly TelemetryHub _hub;
    private readonly OverlayWindow _overlay;
    private readonly DispatcherTimer _statusTimer;
    private readonly List<(Border Card, OverlayTheme Theme)> _themeCards = [];
    private readonly List<(Border Swatch, string? Hex)> _accentSwatches = [];
    private OverlaySettings _settings;
    private bool _suppressEvents = true;
    private System.Windows.Point _dragStartPt;

    public SettingsWindow(OverlaySettings settings, TelemetryHub hub, OverlayWindow overlay)
    {
        _suppressEvents = true;
        InitializeComponent();
        _settings = settings.Clone();
        _hub = hub;
        _overlay = overlay;

        BuildThemeCards();
        BuildFontList();
        BuildAccentSwatches();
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

            var swatch = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(6),
                Background = MakeBrush(desc.SurfaceHex),
                BorderBrush = MakeBrush(desc.AccentHex),
                BorderThickness = new Thickness(2),
                Margin = new Thickness(0, 0, 9, 0),
                Child = new Ellipse { Width = 6, Height = 6, Fill = MakeBrush(desc.AccentHex) }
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

    private void BuildFontList()
    {
        CmbFont.Items.Clear();
        foreach (var font in FontCatalog.Presets)
            CmbFont.Items.Add(font);
    }

    private void BuildAccentSwatches()
    {
        AccentSwatchPanel.Children.Clear();
        _accentSwatches.Clear();

        foreach (var (name, hex) in AccentCatalog.Presets)
        {
            var border = new Border
            {
                Height = 24,
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1.5),
                Padding = new Thickness(hex is null ? 8 : 4, 2, hex is null ? 8 : 4, 2),
                Margin = new Thickness(0, 0, 6, 4),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = hex is null ? "Use Theme Default Accent" : $"{name} ({hex})"
            };

            if (hex is null)
            {
                border.Child = new TextBlock
                {
                    Text = "Theme",
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = MakeBrush("#CBD5E1"),
                    VerticalAlignment = VerticalAlignment.Center
                };
                border.Background = MakeBrush("#1E2532");
            }
            else
            {
                border.Width = 24;
                border.Background = MakeBrush(hex);
            }

            var chosenHex = hex;
            border.MouseLeftButtonUp += (_, _) =>
            {
                _settings.CustomAccentHex = chosenHex;
                HighlightActiveAccent();
                SettingsChanged?.Invoke(_settings.Clone());
            };

            AccentSwatchPanel.Children.Add(border);
            _accentSwatches.Add((border, chosenHex));
        }
    }

    private void BuildModuleOrderList()
    {
        ModuleOrderList.Children.Clear();
        var order = ModuleCatalog.NormalizeOrder(_settings.ModuleOrder);
        _settings.ModuleOrder = order;

        for (int i = 0; i < order.Count; i++)
        {
            int idx = i;
            var id = order[i];
            var desc = ModuleCatalog.Get(id);
            bool isEnabled = _settings.IsModuleEnabled(id);

            var rowBorder = new Border
            {
                Background = MakeBrush(isEnabled ? "#1B2230" : "#131822"),
                BorderBrush = MakeBrush("#2A3344"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(8, 4, 6, 4),
                Margin = new Thickness(0, 0, 0, 4),
                AllowDrop = true,
                Tag = id
            };

            // Drag & drop reordering handlers
            rowBorder.PreviewMouseLeftButtonDown += (_, e) => _dragStartPt = e.GetPosition(null);
            rowBorder.MouseMove += (s, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed) return;
                if (e.OriginalSource is CheckBox or Button) return;
                var pos = e.GetPosition(null);
                if (Math.Abs(pos.X - _dragStartPt.X) > 6 || Math.Abs(pos.Y - _dragStartPt.Y) > 6)
                {
                    var data = new System.Windows.DataObject(DragDataFormat, id);
                    DragDrop.DoDragDrop((DependencyObject)s, data, DragDropEffects.Move);
                }
            };
            rowBorder.DragOver += (_, e) =>
            {
                if (e.Data.GetDataPresent(DragDataFormat))
                {
                    e.Effects = DragDropEffects.Move;
                    rowBorder.BorderBrush = MakeBrush("#00E5FF");
                }
                else
                {
                    e.Effects = DragDropEffects.None;
                }
                e.Handled = true;
            };
            rowBorder.DragLeave += (_, _) => rowBorder.BorderBrush = MakeBrush("#2A3344");
            rowBorder.Drop += (_, e) =>
            {
                rowBorder.BorderBrush = MakeBrush("#2A3344");
                if (!e.Data.GetDataPresent(DragDataFormat)) return;
                var draggedId = (OverlayModuleId)e.Data.GetData(DragDataFormat);
                int fromIdx = _settings.ModuleOrder.IndexOf(draggedId);
                if (ModuleCatalog.MoveItem(_settings.ModuleOrder, fromIdx, idx))
                {
                    BuildModuleOrderList();
                    SettingsChanged?.Invoke(_settings.Clone());
                }
            };

            var dock = new DockPanel { LastChildFill = true };

            // ▲ / ▼ buttons
            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(btnPanel, Dock.Right);

            var btnUp = MakeArrowButton("▲", idx > 0, "Move left / up");
            btnUp.Click += (_, _) =>
            {
                if (ModuleCatalog.MoveItem(_settings.ModuleOrder, idx, idx - 1))
                {
                    BuildModuleOrderList();
                    SettingsChanged?.Invoke(_settings.Clone());
                }
            };

            var btnDown = MakeArrowButton("▼", idx < order.Count - 1, "Move right / down");
            btnDown.Click += (_, _) =>
            {
                if (ModuleCatalog.MoveItem(_settings.ModuleOrder, idx, idx + 1))
                {
                    BuildModuleOrderList();
                    SettingsChanged?.Invoke(_settings.Clone());
                }
            };

            btnPanel.Children.Add(btnUp);
            btnPanel.Children.Add(btnDown);
            dock.Children.Add(btnPanel);

            // Drag handle + color dot + checkbox
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock
            {
                Text = "⋮⋮",
                FontSize = 12,
                Foreground = MakeBrush("#64748B"),
                Margin = new Thickness(2, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = System.Windows.Input.Cursors.SizeNS
            });
            left.Children.Add(new Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = MakeBrush(desc.ColorHex),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            });

            var chk = new CheckBox
            {
                Content = desc.DisplayName,
                IsChecked = isEnabled,
                FontSize = 12,
                Foreground = MakeBrush(isEnabled ? "#E5EAF2" : "#7E8CA0"),
                Margin = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center
            };
            chk.Checked += (_, _) =>
            {
                _settings.SetModuleEnabled(id, true);
                BuildModuleOrderList();
                SettingsChanged?.Invoke(_settings.Clone());
            };
            chk.Unchecked += (_, _) =>
            {
                _settings.SetModuleEnabled(id, false);
                BuildModuleOrderList();
                SettingsChanged?.Invoke(_settings.Clone());
            };
            left.Children.Add(chk);

            dock.Children.Add(left);
            rowBorder.Child = dock;
            ModuleOrderList.Children.Add(rowBorder);
        }
    }

    private static Button MakeArrowButton(string label, bool enabled, string tooltip) => new()
    {
        Content = label,
        IsEnabled = enabled,
        Width = 24,
        Height = 22,
        FontSize = 9,
        Margin = new Thickness(2, 0, 0, 0),
        Padding = new Thickness(0),
        Background = MakeBrush(enabled ? "#252E3F" : "#161C27"),
        Foreground = MakeBrush(enabled ? "#CBD5E1" : "#475569"),
        BorderBrush = MakeBrush("#334155"),
        BorderThickness = new Thickness(1),
        Cursor = enabled ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow,
        ToolTip = tooltip
    };

    public void SyncFromSettings(OverlaySettings settings)
    {
        _suppressEvents = true;
        _settings = settings.Clone();

        SliderScale.Value = _settings.Scale;
        TxtScaleVal.Text = $"{_settings.Scale:0.00}×";
        SliderOpacity.Value = _settings.Opacity;
        TxtOpacityVal.Text = $"{Math.Round(_settings.Opacity * 100):0}%";
        SliderSpacing.Value = _settings.ElementSpacing;
        TxtSpacingVal.Text = $"{Math.Round(_settings.ElementSpacing):0}px";
        SliderRadius.Value = _settings.CornerRadiusOverride;
        TxtRadiusVal.Text = _settings.CornerRadiusOverride < 0 ? "Auto" : $"{Math.Round(_settings.CornerRadiusOverride):0}px";
        SliderRefresh.Value = _settings.RefreshMs;
        TxtRefreshVal.Text = $"{_settings.RefreshMs}ms";
        SliderTempWarn.Value = _settings.TempWarnC;
        TxtTempWarnVal.Text = $"{Math.Round(_settings.TempWarnC):0}°C";
        SliderTempCrit.Value = _settings.TempCritC;
        TxtTempCritVal.Text = $"{Math.Round(_settings.TempCritC):0}°C";

        CmbFont.SelectedItem = FontCatalog.Presets.FirstOrDefault(f => string.Equals(f, _settings.FontFamilyName, StringComparison.OrdinalIgnoreCase)) ?? FontCatalog.Presets[0];

        ChkGameOnly.IsChecked = _settings.OnlyShowInGames;
        ChkPreview.IsChecked = _settings.PreviewWhenSettingsOpen;
        Chk1Low.IsChecked = _settings.ShowOnePercentLow;
        ChkUsagePct.IsChecked = _settings.ShowUsagePct;
        ChkTemps.IsChecked = _settings.ShowTemps;
        ChkPowerW.IsChecked = _settings.ShowPowerW;
        ChkClocks.IsChecked = _settings.ShowClocks;
        ChkGB.IsChecked = _settings.UseGigabytes;
        ChkBg.IsChecked = _settings.ShowBackground;
        ChkDividers.IsChecked = _settings.ShowDividers;
        ChkLabels.IsChecked = _settings.ShowLabels;
        ChkLhm.IsChecked = _settings.UseLibreHardwareMonitor;
        ChkMahm.IsChecked = _settings.UseMahmFallback;
        ChkRtss.IsChecked = _settings.UseRtssFpsFallback;

        BuildModuleOrderList();
        HighlightActiveTheme();
        HighlightActiveAccent();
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

    private void HighlightActiveAccent()
    {
        foreach (var (swatch, hex) in _accentSwatches)
        {
            bool active = string.Equals(_settings.CustomAccentHex, hex, StringComparison.OrdinalIgnoreCase);
            swatch.BorderBrush = MakeBrush(active ? "#FFFFFF" : (hex is null ? "#334155" : "#202020"));
            swatch.BorderThickness = new Thickness(active ? 2.2 : 1.0);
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

    private void OnFontChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents || !IsLoaded || CmbFont.SelectedItem is not string font) return;
        _settings.FontFamilyName = font;
        SettingsChanged?.Invoke(_settings.Clone());
    }

    private void OnResetOrderClick(object sender, RoutedEventArgs e)
    {
        _settings.ModuleOrder = [.. ModuleCatalog.DefaultOrder];
        BuildModuleOrderList();
        SettingsChanged?.Invoke(_settings.Clone());
    }

    private void OnResetAppearanceClick(object sender, RoutedEventArgs e)
    {
        _settings.ResetAppearance();
        SyncFromSettings(_settings);
        SettingsChanged?.Invoke(_settings.Clone());
    }

    private void OnSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressEvents || !IsLoaded || SliderScale is null || SliderOpacity is null ||
            SliderSpacing is null || SliderRadius is null || SliderRefresh is null ||
            SliderTempWarn is null || SliderTempCrit is null) return;

        _settings.Scale = SliderScale.Value;
        _settings.Opacity = SliderOpacity.Value;
        _settings.ElementSpacing = SliderSpacing.Value;
        _settings.CornerRadiusOverride = SliderRadius.Value;
        _settings.RefreshMs = (int)Math.Round(SliderRefresh.Value);
        _settings.TempWarnC = SliderTempWarn.Value;
        _settings.TempCritC = Math.Max(SliderTempCrit.Value, _settings.TempWarnC + 1);

        if (TxtScaleVal is not null) TxtScaleVal.Text = $"{_settings.Scale:0.00}×";
        if (TxtOpacityVal is not null) TxtOpacityVal.Text = $"{Math.Round(_settings.Opacity * 100):0}%";
        if (TxtSpacingVal is not null) TxtSpacingVal.Text = $"{Math.Round(_settings.ElementSpacing):0}px";
        if (TxtRadiusVal is not null) TxtRadiusVal.Text = _settings.CornerRadiusOverride < 0 ? "Auto" : $"{Math.Round(_settings.CornerRadiusOverride):0}px";
        if (TxtRefreshVal is not null) TxtRefreshVal.Text = $"{_settings.RefreshMs}ms";
        if (TxtTempWarnVal is not null) TxtTempWarnVal.Text = $"{Math.Round(_settings.TempWarnC):0}°C";
        if (TxtTempCritVal is not null) TxtTempCritVal.Text = $"{Math.Round(_settings.TempCritC):0}°C";

        SettingsChanged?.Invoke(_settings.Clone());
    }

    private void OnToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents || !IsLoaded || ChkGameOnly is null || Chk1Low is null || ChkBg is null) return;
        _settings.OnlyShowInGames = ChkGameOnly.IsChecked == true;
        _settings.PreviewWhenSettingsOpen = ChkPreview.IsChecked == true;
        _settings.ShowOnePercentLow = Chk1Low.IsChecked == true;
        _settings.ShowUsagePct = ChkUsagePct.IsChecked == true;
        _settings.ShowTemps = ChkTemps.IsChecked == true;
        _settings.ShowPowerW = ChkPowerW.IsChecked == true;
        _settings.ShowClocks = ChkClocks.IsChecked == true;
        _settings.UseGigabytes = ChkGB.IsChecked == true;
        _settings.ShowBackground = ChkBg.IsChecked == true;
        _settings.ShowDividers = ChkDividers.IsChecked == true;
        _settings.ShowLabels = ChkLabels.IsChecked == true;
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
