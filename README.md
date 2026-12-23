<p align="center">
  <img src="assets/icon.png" alt="FrameGlass Overlay" width="112" />
</p>

<h1 align="center">FrameGlass Overlay</h1>

<p align="center">
  A lightweight, <strong>zero-injection</strong> Windows game telemetry overlay built with <strong>.NET 10 WPF</strong> — a modern, anti-cheat-safe alternative to legacy hooking overlays.
</p>

<p align="center">
  <a href="https://github.com/nikship27/FrameGlass/releases/latest">
    <img src="https://img.shields.io/github/v/release/nikship27/FrameGlass?label=Download%20Portable%20EXE&style=for-the-badge&color=00E5FF" alt="Download Latest Release" />
  </a>
  <a href="LICENSE">
    <img src="https://img.shields.io/badge/License-MIT-76B900?style=for-the-badge" alt="MIT License" />
  </a>
  <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-111318?style=for-the-badge" alt="Windows 10/11 x64" />
</p>

<p align="center">
  <img src="assets/demo.gif" alt="FrameGlass Overlay Live Demo" width="840" />
</p>

<p align="center">
  <a href="https://youtu.be/SDmv-0qsidU">Watch full 1080p demo on YouTube</a> · <a href="assets/FrameGlass-Demo.mp4">Download MP4</a>
</p>

---

Instead of injecting DLLs into DirectX/Vulkan swapchains, FrameGlass combines **Intel PresentMon ETW** frame capture, **direct NVIDIA NVML P/Invoke**, **standalone LibreHardwareMonitor 0.9.6**, and **Win32 system counters** inside a click-through topmost layered window (`WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE`).

## Screenshots

### All 10 Built-In Overlay Styles (`F11` to Cycle)
<p align="center">
  <img src="assets/screenshots/themes-showcase.png" alt="All 10 FrameGlass Overlay Styles" width="900" />
</p>

### Control Panel — Live Styles & Drag-and-Drop Element Reordering
<p align="center">
  <img src="assets/screenshots/control-panel.png" alt="FrameGlass Control Panel" width="540" />
</p>

## Highlights

| Feature | Legacy Hooking Overlays | FrameGlass Overlay |
| --- | --- | --- |
| FPS & Frame Capture | Detours DLL injection | **Intel PresentMon ETW** (zero injection, anti-cheat safe) |
| GPU Telemetry | Requires companion app | **Direct `nvml.dll` P/Invoke** (NVIDIA GPUs, no admin needed) |
| CPU Temp & Power | Requires companion app | **Standalone LibreHardwareMonitor 0.9.6** (+ optional `MAHM` fallback) |
| CPU / RAM Usage | Requires companion app | **Direct Win32** (`GetSystemTimes` + `GlobalMemoryStatusEx`) |
| Non-Admin FPS Fallback | N/A | Optional read-only `RTSSSharedMemoryV2` fallback |
| Benchmark Logging | External tools | Built-in **per-game CSV logging** (`F9`) with Avg / 1% Low / 0.1% Low summary |
| Styling & Layout | Monospace grid INI files | **10 modern WPF themes** + live vector frametime sparkline + drag-to-move |
| Desktop Behavior | Always-on unless toggled | **Game-only auto-show** (auto-hides on desktop, browsers, editors, launchers) |
| Packaging | Multiple services/installers | **Single-file portable `.exe`** |

## 10 Built-In Overlay Styles (`F11` to Cycle)

1. **Pill Dock** — Sleek dark rounded glass bar
2. **Cyber Neon** — Obsidian chassis with cyan/mint neon glow
3. **Esports** — High-contrast compact bar with dynamic FPS color grading
4. **Compact Duo** — Two-row stacked card
5. **Minimal** — Borderless floating numbers with drop shadow
6. **Vertical Rail** — Slim side-column stack for screen edges
7. **Frosted Light** — Translucent ice-glass card for dark games
8. **Retro Amber** — CRT phosphor terminal aesthetic
9. **OLED Stealth** — True black low-glare pill
10. **Vaporwave** — Synthwave indigo, magenta, and electric cyan

## Full Layout & Appearance Customization

Open the Control Panel from the system tray to personalize every part of your overlay live:
- **Rearrange Elements:** Drag and drop rows (`⋮⋮`) or use `▲` / `▼` buttons to reorder `App Name`, `FPS & 1% Low`, `Frametime Graph`, `Frametime (ms)`, `Display Latency`, `CPU`, `RAM`, and `GPU` in any sequence — works across single-row bars, `Compact Duo`, and `Vertical Rail`.
- **Sub-Metrics:** Toggle `1% Low`, `Usage %`, `Temps (°C)`, `Power (W)`, `Clocks (MHz)`, and `GB vs MB`.
- **Typography & Styling:** Pick font family, element spacing, corner radius (`Auto` or `0–22px`), custom accent color swatch, card background visibility, dividers, labels, and thermal warning/critical thresholds (`Temp Warn` / `Temp Crit`).
- **One-Click Resets:** `Reset Order` and `Reset Appearance` restore defaults anytime.

## Smart Game-Only Auto-Show

Enabled by default (`OnlyShowInGames = true`), FrameGlass stays hidden on the desktop, browsers, terminals, IDEs, media players, and game launchers. It appears automatically when a game is focused via:
1. Active FPS stream from PresentMon ETW or RTSS shared memory (supports windowed games).
2. Game executable inside common library paths (`steamapps\common`, Epic, GOG, XboxGames, Riot, Ubisoft, EA, Battle.net).
3. Fullscreen / borderless-fullscreen non-excluded window.

Opening **Settings** previews the overlay live on desktop (`PreviewWhenSettingsOpen = true`), and **`F12`** unlocks drag mode for positioning anywhere.

## Global Hotkeys

- **`F9`** — Start / stop per-game benchmark CSV logging (shows a live `● REC` indicator on the overlay)
- **`F10`** — Show / hide overlay (manual override)
- **`F11`** — Cycle through all 10 overlay styles
- **`F12`** — Unlock / lock drag mode (reposition anywhere; auto-saves custom coordinates)
- **System Tray Icon** — Double-click for Control Panel, right-click for quick actions, game-only toggle, benchmarks folder, or **Restart as Admin** (for standalone ETW FPS + Ring0 CPU temp/power)

> **Display Mode Note:** Because FrameGlass renders as a topmost click-through layered window without injecting into game graphics APIs, it works over **Borderless Windowed**, **Windowed**, and **DX12 Flip-model Fullscreen Optimizations** (standard on Windows 10/11). Legacy exclusive fullscreen D3D9/D3D11 bypasses DWM.

## Data & Config Locations

- **Settings:** `%APPDATA%\FrameGlass\settings.json`
- **Benchmarks:** `%USERPROFILE%\Documents\FrameGlass Benchmarks\`
  - `<Game>_<timestamp>_frames.csv` — per-sample raw telemetry log
  - `benchmarks_summary.csv` — appended session summary (Avg / 1% Low / 0.1% Low / Min / Max / Avg Temps & Power)
- **Error log (only created on unhandled UI exceptions):** `%APPDATA%\FrameGlass\error.log`

## Optional External Dependencies

- **Intel PresentMon** (`PresentMon.exe` placed next to `FrameGlass.exe`, or auto-discovered from `C:\Program Files\Intel\PresentMon\` or an existing RTSS `PresentMonDataProvider` installation) for zero-injection ETW FPS/latency capture (requires Administrator privileges).
- **NVIDIA Driver (`nvml.dll`)** for direct NVIDIA GPU telemetry (included automatically with NVIDIA drivers).

## Download & Checksum

Download the self-contained single-file binary from [Releases (`v1.0.0`)](https://github.com/nikship27/FrameGlass/releases/tag/v1.0.0).

- **File:** `FrameGlass.exe` (`77,823,542` bytes, `win-x64` self-contained)
- **SHA-256:** `6215AB46B576C35369D61D391D3B157CA3FF7B43765BE4515213D79B15B3F021`

## Build From Source

Requires the **.NET 10 SDK** on Windows x64.

```powershell
# Run unit tests
dotnet run --project .\tests\FrameGlass.Tests\FrameGlass.Tests.csproj -c Release

# Build
dotnet build .\src\FrameGlass\FrameGlass.csproj -c Release

# Publish single-file portable EXE
dotnet publish .\src\FrameGlass\FrameGlass.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o .\dist
```

## License

[MIT](LICENSE)
