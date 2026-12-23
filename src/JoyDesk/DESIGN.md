# JoyDesk — Architecture & Design System (v1.1.0)

## 1. Visual Design System
- **Style**: Apple HIG / macOS-inspired Crisp White & Emerald Green Native Windows 11 Peripheral Studio (Light mode, PerMonitorV2 DPI aware, Win11 pure-white DWM chrome).
- **Canvas & Surfaces**:
  - App Canvas: `#FFFFFF` (Crisp White), Deck Surface: `#FAFAFB`
  - Hairline Borders: `#E5E7EB` / Strong `#D1D5DB`
  - Hover Surface: `#F3F4F6`
- **Accent Palette**:
  - Primary Emerald: `#16A34A` (Hover `#15803D`, Soft Fill `#ECFDF5`)
  - Selection Sky Blue: `#0284C7` (Soft Fill `#F0F9FF`)
  - Warning Amber: `#D97706` (Soft Fill `#FEF3C7`)
  - Danger Rose: `#DC2626` (Soft Fill `#FEE2E2`)
- **Typography**: `Segoe UI Variable Text, Microsoft YaHei UI, Segoe UI` with `Tabular` numeral alignment for live readouts.

## 2. Top-Down Modular Architecture
Pure .NET 11 WPF + Win32 HID + Win32 SendInput with **zero third-party NuGet dependencies**:

```text
JoyDesk/
├── App.xaml / App.xaml.cs          # 1. Entry: single-instance mutex, graceful exit IPC, SystemDeviceMonitor, Tray & OSD
├── app.manifest                    #    asInvoker + PerMonitorV2 DPI awareness manifest
├── UI/                             # 2. Presentation Layer (WPF Windows, Controls & Visual Helpers)
│   ├── Controls/
│   │   └── ControllerDualViewStage.cs # Native dual-view controller stage (Front/Top, Pro/Dual/Single Joy-Con, idle anim control)
│   ├── Helpers/
│   │   ├── UiPalette.cs            #    Pre-frozen SolidColorBrush tokens (zero per-frame GC allocation)
│   │   └── MotionHelper.cs         #    Restrained interruptible cubic/spring transitions
│   └── Windows/
│       ├── MainWindow.xaml         #    5-Tab Studio Shell (按键映射 / 手感设置 / 组合按键 / 硬件自检 / 运行日志) + 3 Overlays
│       ├── MainWindow.xaml.cs      #    Win11 DWM chrome, tab routing, visibility-gated telemetry
│       ├── MainWindow.Callouts.cs  #    18-button physical key strip & live press highlights
│       ├── MainWindow.Mapping.cs   #    Action picker overlay, shortcut recorder, Ctrl+Z undo & custom mode manager
│       ├── MainWindow.Settings.cs  #    Feel sliders (debounced save), deadzone radar, Bluetooth power/sleep & combo packs
│       ├── MainWindow.Diagnostics.cs #  Mode-adaptive guided hardware self-check (isolated input) & incremental live log viewer
│       └── OsdOverlayWindow.xaml*  #    Click-through non-activating spring OSD toast overlay
├── Tray/                           # 3. System Tray Layer
│   ├── TrayManager.cs              #    NotifyIcon, dynamic preset menu (built-in + custom), 0-latency 3-line tooltip
│   └── TrayIconRenderer.cs         #    DPI-matched ICO loader (16..128 BMP-DIB + 256 PNG)
├── Engine/                         # 4. Core Orchestration Layer (Single-Writer Adaptive Loop)
│   ├── JoyDeskEngine.cs            #    Command-queued input loop, Tap-Hold combo suppression, adaptive 1ms timer, BT power/sleep
│   ├── SystemDeviceMonitor.cs      #    Hidden HWND WM_DEVICECHANGE (HID) & PowerModeChanged (Suspend/Resume) monitor
│   ├── GameModeDetector.cs         #    D3D fullscreen & QueryFullProcessImageName foreground game detector
│   └── AutoStartHelper.cs          #    Windows HKCU Run registry auto-start management
├── Diagnostics/                    # 5. Hardware Diagnostics & Event Logger
│   └── HardwareDiagnostics.cs      #    Real-time telemetry logger & TXT report exporter
├── Hardware/                       # 6. Nintendo Switch HID Protocol Layer
│   └── SwitchProController.cs      #    ACK-driven fast handshake, IMU power-down, 0x30/0x3F low-power & 0x06 sleep, Dual/Single JC hub
├── Input/                          # 7. OS Input Injection Layer
│   ├── InputInjector.cs            #    Win32 SendInput mouse/scroll/extended-key synthesizer with scan codes
│   └── NativeMethods.cs            #    P/Invoke declarations (HID SafeFileHandle, SetupAPI, User32, WinMM, Kernel32)
├── Config/                         # 8. Configuration & Preset Catalog Layer
│   ├── AppConfig.cs                #    Lock + atomic temp-move JSON persistence, corrupt backup & range clamping
│   ├── ActionCatalog.cs            #    Action ID <-> Chinese display label catalog
│   └── PresetCatalog.cs            #    3 immutable built-in presets (鼠标模式 / 办公模式 / 游戏模式) & combo packs
└── Assets/                         # 9. Brand Icons & Controller Product Renders
```
