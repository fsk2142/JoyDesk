# JoyDesk

Windows 11 desktop takeover & key-mapping studio for Nintendo Switch Pro Controller and Joy-Con (Dual / Single L / Single R) over USB and Bluetooth — built with pure native WPF (.NET 11) with zero third-party NuGet dependencies.

## Highlights

- **Native 3D Controller Stage (`Viewport3D`)**: Calibrated JMSH v2 3D models for Switch Pro, Dual Joy-Con, and Single Joy-Con L/R with 360° orbit, pan, zoom, live stick tilt, button depression, hardware LED indicators, and official edition skin switching (including automatic SPI `0x6050` color detection for Splatoon 3, Tears of the Kingdom, Glacier White, and Animal Crossing).
- **Desktop Takeover & Feel Tuning**: Low-latency HID input loop with DPI-aware cursor acceleration curve, precision/boost modifiers, smooth or standard-step scrolling, stick roles (`StickCursor`, `StickScroll`, `StickArrows`, `StickWASD`, `StickMedia`), custom feel presets, and Bluetooth power saving / auto-sleep.
- **Flexible Mapping, 2–4 Key Combos & Macros**: Built-in read-only presets (`鼠标模式`, `办公模式`, `游戏模式`), unlimited custom presets, 2–4 key/stick-direction combo chords, multi-step keyboard/mouse macros, automatic conflict detection, and emergency `L + R + Home` takeover toggle.
- **Game Mode & Hardware Self-Check**: Automatic game process detection & controller yield, guided 8-stage hardware self-check wizard with OS input isolation and HD rumble feedback, plus system tray & OSD notifications.
- **Single-File WPF Installer**: Clean Windows 11 installer (`src/Installer`) with silent install/uninstall modes and Windows Installed Apps integration.

## Requirements

- Windows 11 (x64)
- [.NET 11 SDK / Desktop Runtime](https://dotnet.microsoft.com/) (`net11.0-windows`)

## Build, Test & Package

```powershell
# Build main app (Debug / Release)
dotnet build src/JoyDesk/JoyDesk.csproj -c Release

# Run unit tests & headless WPF UI verification
dotnet run --project tests/JoyDeskTests/JoyDeskTests.csproj

# Package payload.zip and single-file Releases/JoyDesk-Setup-1.0.0.exe
dotnet run --project tests/Packager/Packager.csproj

# Run pre-flight verification suite
dotnet run --project tests/PreFlight/PreFlight.csproj
```

## Project Layout

```text
src/
  JoyDesk/        # Main WPF/WinForms tray application, HID driver, engine, 3D stage & models
  Installer/      # Single-file WPF setup wizard & uninstaller
tests/
  JoyDeskTests/   # Unit tests & headless WPF visual/regression harness
  Packager/       # Release payload & single-file installer builder
  PreFlight/      # End-to-end pre-release binary & UI verification suite
```
