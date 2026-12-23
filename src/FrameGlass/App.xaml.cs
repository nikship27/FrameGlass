using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Forms;
using FrameGlass.Interop;
using FrameGlass.Models;
using FrameGlass.Telemetry;
using FrameGlass.UI;
using Application = System.Windows.Application;

namespace FrameGlass;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private OverlaySettings _settings = new();
    private TelemetryHub? _hub;
    private OverlayWindow? _overlay;
    private SettingsWindow? _settingsWindow;
    private NotifyIcon? _trayIcon;
    private ToolStripMenuItem? _gameOnlyItem;
    private Icon? _generatedIcon;

    // null = automatic, true = force shown via F10, false = force hidden via F10
    private bool? _manualVisibilityOverride;
    private DateTime? _lastGameSeenUtc;
    private bool _lastGameActive;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            try
            {
                var logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FrameGlass");
                Directory.CreateDirectory(logDir);
                File.AppendAllText(Path.Combine(logDir, "error.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {args.Exception}{Environment.NewLine}");
            }
            catch { }
            args.Handled = true;
        };

        _singleInstanceMutex = new Mutex(true, "Local\\FrameGlassOverlaySingleton", out bool createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show(
                "FrameGlass Overlay is already running in the system tray.",
                "FrameGlass",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _settings = SettingsStore.Load();
        _hub = new TelemetryHub(_settings);
        _overlay = new OverlayWindow(_settings, _hub);

        _overlay.ToggleBenchmarkRequested += ToggleBenchmark;
        _overlay.ToggleRequested += ToggleOverlayVisibility;
        _overlay.CycleThemeRequested += CycleTheme;
        _overlay.ToggleDragRequested += ToggleDragMode;
        _overlay.SettingsChanged += OnSettingsChanged;

        _trayIcon = CreateTrayIcon();

        // Register global hotkeys without flashing overlay on the desktop.
        _overlay.EnsureHotkeysReady();

        _hub.SnapshotUpdated += snap =>
        {
            Dispatcher.BeginInvoke(() => EvaluateOverlayVisibility(snap));
        };

        _hub.Start();

        if (!_settings.OnlyShowInGames)
            _overlay.ShowAndRaise();

        if (e.Args.Any(a => string.Equals(a, "--settings", StringComparison.OrdinalIgnoreCase)))
            OpenSettings();
    }

    private void EvaluateOverlayVisibility(TelemetrySnapshot snap)
    {
        if (_overlay is null) return;

        bool isGame = snap.IsGameActive;
        if (isGame)
            _lastGameSeenUtc = DateTime.UtcNow;

        // Reset manual hide/show override only when transitioning into a newly focused game.
        if (isGame && !_lastGameActive && _manualVisibilityOverride == false)
            _manualVisibilityOverride = null;
        _lastGameActive = isGame;

        bool shouldShow;
        bool settingsPreview = _settingsWindow is { IsVisible: true } && _settings.PreviewWhenSettingsOpen;

        if (_overlay.IsDragMode || settingsPreview)
        {
            shouldShow = true;
        }
        else if (_manualVisibilityOverride.HasValue)
        {
            shouldShow = _manualVisibilityOverride.Value;
        }
        else if (!_settings.OnlyShowInGames)
        {
            shouldShow = true;
        }
        else
        {
            // Small grace period avoids flicker during transient OS popups.
            bool inGrace = _lastGameSeenUtc.HasValue && (DateTime.UtcNow - _lastGameSeenUtc.Value).TotalSeconds < 1.2;
            shouldShow = isGame || inGrace;
        }

        if (shouldShow && !_overlay.IsVisible)
            _overlay.ShowAndRaise();
        else if (!shouldShow && _overlay.IsVisible)
            _overlay.Hide();
    }

    private NotifyIcon CreateTrayIcon()
    {
        _generatedIcon = BuildTrayIcon();
        var menu = new ContextMenuStrip();

        menu.Items.Add("Settings...", null, (_, _) => Dispatcher.Invoke(OpenSettings));
        menu.Items.Add(new ToolStripSeparator());

        _gameOnlyItem = new ToolStripMenuItem("Only Show In Games")
        {
            Checked = _settings.OnlyShowInGames,
            CheckOnClick = false
        };
        _gameOnlyItem.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            _settings.OnlyShowInGames = !_settings.OnlyShowInGames;
            _manualVisibilityOverride = null;
            OnSettingsChanged(_settings);
            _settingsWindow?.SyncFromSettings(_settings);
        });
        menu.Items.Add(_gameOnlyItem);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Start / Stop Benchmark  (F9)", null, (_, _) => Dispatcher.Invoke(ToggleBenchmark));
        menu.Items.Add("Open Benchmarks Folder", null, (_, _) => Dispatcher.Invoke(OpenBenchmarksFolder));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Show / Hide  (F10)", null, (_, _) => Dispatcher.Invoke(ToggleOverlayVisibility));
        menu.Items.Add("Cycle Theme  (F11)", null, (_, _) => Dispatcher.Invoke(CycleTheme));
        menu.Items.Add("Unlock / Drag  (F12)", null, (_, _) => Dispatcher.Invoke(ToggleDragMode));

        if (!Win32Interop.IsAdministrator())
        {
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Restart as Admin (ETW FPS / LHM)", null, (_, _) => Dispatcher.Invoke(RestartAsAdmin));
        }

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit FrameGlass", null, (_, _) => Dispatcher.Invoke(Shutdown));

        var icon = new NotifyIcon
        {
            Icon = _generatedIcon,
            Text = "FrameGlass Overlay — F9 Rec · F10 Hide · F11 Theme · F12 Move",
            ContextMenuStrip = menu,
            Visible = true
        };
        icon.DoubleClick += (_, _) => Dispatcher.Invoke(OpenSettings);
        return icon;
    }

    private static Icon BuildTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using var bg = new SolidBrush(Color.FromArgb(245, 17, 20, 27));
        using var border = new Pen(Color.FromArgb(255, 0, 229, 255), 2f);
        g.FillEllipse(bg, 2, 2, 28, 28);
        g.DrawEllipse(border, 2, 2, 28, 28);

        using var linePen = new Pen(Color.FromArgb(255, 118, 185, 0), 2.5f)
        {
            LineJoin = LineJoin.Round,
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        g.DrawLines(linePen,
        [
            new PointF(7, 20),
            new PointF(12, 16),
            new PointF(15, 21),
            new PointF(19, 10),
            new PointF(25, 15)
        ]);

        var hIcon = bmp.GetHicon();
        return Icon.FromHandle(hIcon);
    }

    public void OpenSettings()
    {
        if (_hub is null || _overlay is null) return;

        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_settings, _hub, _overlay);
        _settingsWindow.SettingsChanged += OnSettingsChanged;
        _settingsWindow.RestartAsAdminRequested += RestartAsAdmin;
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            if (_hub is not null)
                EvaluateOverlayVisibility(_hub.Latest);
        };
        _settingsWindow.Show();
        EvaluateOverlayVisibility(_hub.Latest);
    }

    private void OnSettingsChanged(OverlaySettings updated)
    {
        _settings = updated.Clone();
        _settings.Clamp();
        SettingsStore.Save(_settings);
        if (_gameOnlyItem is not null)
            _gameOnlyItem.Checked = _settings.OnlyShowInGames;
        _hub?.UpdateSettings(_settings);
        _overlay?.ApplySettings(_settings);
        if (_hub is not null)
            EvaluateOverlayVisibility(_hub.Latest);
    }

    private void ToggleBenchmark()
    {
        if (_hub is null) return;
        var summary = _hub.ToggleBenchmark();
        if (_trayIcon is not null)
        {
            if (summary is null)
            {
                _trayIcon.ShowBalloonTip(2000, "FrameGlass Recording", "Benchmark CSV logging started (press F9 to stop).", ToolTipIcon.Info);
            }
            else
            {
                string detail = summary.AvgFps.HasValue
                    ? $"{summary.Application}: Avg {summary.AvgFps:0.0} | 1%L {summary.Fps1Low:0.0} | 0.1%L {summary.Fps01Low:0.0} FPS ({summary.SampleCount} samples)"
                    : $"{summary.Application}: Saved {summary.SampleCount} telemetry samples.";
                _trayIcon.ShowBalloonTip(3500, "Benchmark Saved", detail, ToolTipIcon.Info);
            }
        }
    }

    private void OpenBenchmarksFolder()
    {
        if (_hub is null) return;
        try
        {
            Directory.CreateDirectory(_hub.BenchmarkDirectory);
            Process.Start(new ProcessStartInfo { FileName = _hub.BenchmarkDirectory, UseShellExecute = true });
        }
        catch { }
    }

    private void ToggleOverlayVisibility()
    {
        if (_overlay is null || _hub is null) return;
        bool currentlyVisible = _overlay.IsVisible;
        _manualVisibilityOverride = !currentlyVisible;
        EvaluateOverlayVisibility(_hub.Latest);
    }

    private void CycleTheme()
    {
        var values = Enum.GetValues<OverlayTheme>();
        int next = ((int)_settings.Theme + 1) % values.Length;
        _settings.Theme = values[next];
        OnSettingsChanged(_settings);
        _settingsWindow?.SyncFromSettings(_settings);
    }

    private void ToggleDragMode()
    {
        _overlay?.ToggleDragMode();
        _settingsWindow?.UpdateDragState(_overlay?.IsDragMode ?? false);
        if (_hub is not null)
            EvaluateOverlayVisibility(_hub.Latest);
    }

    private void RestartAsAdmin()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
            Shutdown();
        }
        catch
        {
            // User canceled UAC prompt.
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            if (_trayIcon is not null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            _generatedIcon?.Dispose();
            _overlay?.Cleanup();
            _hub?.Dispose();
            _singleInstanceMutex?.ReleaseMutex();
            _singleInstanceMutex?.Dispose();
        }
        catch { }

        base.OnExit(e);
    }
}
