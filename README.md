# JoyDesk

<p align="center">
  <strong>Nintendo Switch 手柄 Windows 11 桌面接管与原生 3D 改键中心</strong><br/>
  <strong>Windows 11 Desktop Takeover &amp; Native 3D Key-Mapping Studio for Nintendo Switch Controllers</strong>
</p>

<p align="center">
  <a href="#中文说明">中文</a> ·
  <a href="#english">English</a> ·
  <a href="https://github.com/fsk2142/JoyDesk/releases">Download / 下载安装包</a>
</p>

---

<a id="中文说明"></a>
## 中文说明

**JoyDesk** 是一款面向 Windows 11 的轻量级 Nintendo Switch 手柄桌面控制工具，支持 **Switch Pro**、**双持 Joy-Con** 以及 **单只 Joy-Con (L / R)** 的 USB 有线与蓝牙无线直连。应用基于纯原生 WPF（`.NET 11`）构建，**零第三方 NuGet 依赖**。

### 核心特性

- **原生 3D 手柄交互舞台（`Viewport3D`）**
  - 内置校准后的 JMSH v2 3D 模型（Switch Pro / 双持 Joy-Con / 单左 / 单右），支持 360° 左键旋转、右键平移、滚轮缩放、双击复位、实时摇杆倾角、实体按键下压发光与电量/配对指示灯反馈。
  - 支持官方限定版外观切换，并可通过任天堂 **SPI `0x6050`** 硬件配色字节自动识别斯普拉遁 3、王国之泪、冰川纯白、动森限定版手柄。
- **低延迟桌面接管与手感调校**
  - 高精度 HID 输入主循环，支持 DPI 自适应光标加速曲线、精准减速（`PrecisionMode`）与极速加速（`BoostMode`）、平滑/标准步进滚轮。
  - 双摇杆可自由配置为鼠标光标（`StickCursor`）、滚轮（`StickScroll`）、方向键（`StickArrows`）、`WASD`（`StickWASD`）或媒体控制（`StickMedia`），支持自定义个人手感方案、蓝牙低功耗节能与自动休眠。
- **灵活映射、2~4 键组合快捷键与多步宏**
  - 内置只读预设（`鼠标模式` / `办公模式` / `游戏模式`）与无限自定义模式，支持手柄实体按键直录、2~4 键及摇杆方向组合键、多步键鼠宏，以及自动按键冲突检测。
  - 支持 `L + R + Home` 硬件紧急热键随时一键暂停/恢复桌面接管。
- **游戏模式自动让出与分组硬件自检**
  - 自动检测全屏游戏进程并释放手柄控制权，退出后自动恢复桌面接管。
  - 内置 8 阶段分组硬件自检向导（自检期间完全隔离系统输入，支持视觉 + HD 震动双向反馈），配合系统托盘与 OSD 悬浮提示。
- **单文件 WPF 安装向导**
  - 提供独立单文件安装/卸载程序 `JoyDesk-Setup-1.1.0.exe`（仅 ~5 MB），支持静默安装/卸载与 Windows 已安装应用集成。

### 运行环境

- Windows 11 (x64)
- [.NET 11 Desktop Runtime / SDK](https://dotnet.microsoft.com/)（`net11.0-windows`）

### 下载安装

前往 [GitHub Releases](https://github.com/fsk2142/JoyDesk/releases) 下载最新 `JoyDesk-Setup-1.1.0.exe` 双击安装即可。

### 本地编译、测试与打包

```powershell
# 编译主程序（Release）
dotnet build src/JoyDesk/JoyDesk.csproj -c Release

# 运行单元测试与离屏 WPF 界面回归测试
dotnet run --project tests/JoyDeskTests/JoyDeskTests.csproj

# 打包 payload.zip 与单文件安装器 Releases/JoyDesk-Setup-1.1.0.exe
dotnet run --project tests/Packager/Packager.csproj

# 运行安装前最终预检（含 SHA-256 产物一致性与安装器渲染验证）
dotnet run --project tests/PreFlight/PreFlight.csproj
```

---

<a id="english"></a>
## English

**JoyDesk** is a lightweight Windows 11 desktop takeover and key-mapping studio for **Nintendo Switch Pro Controller** and **Joy-Con (Dual / Single L / Single R)** over USB and Bluetooth — built with pure native WPF (`.NET 11`) and **zero third-party NuGet dependencies**.

### Highlights

- **Native 3D Controller Stage (`Viewport3D`)**
  - Calibrated JMSH v2 3D models for Switch Pro, Dual Joy-Con, and Single Joy-Con L/R with 360° orbit, right-drag pan, zoom, double-click reset, live analog stick tilt, physical button depression/emissive glow, and hardware LED indicators.
  - Instant official edition skin switching plus automatic **SPI `0x6050`** factory color detection (Splatoon 3, Tears of the Kingdom, Glacier White, Animal Crossing).
- **Low-Latency Desktop Takeover & Feel Tuning**
  - Dedicated HID input loop with DPI-aware cursor acceleration curve, precision/boost modifiers, smooth or standard-step wheel scrolling, flexible stick roles (`StickCursor`, `StickScroll`, `StickArrows`, `StickWASD`, `StickMedia`), custom feel presets, and Bluetooth power saving / auto-sleep.
- **Flexible Mapping, 2–4 Key Combos & Multi-Step Macros**
  - Immutable built-in presets (`鼠标模式`, `办公模式`, `游戏模式`), unlimited custom presets, direct controller press-to-focus & chord recording, 2–4 key / stick-direction combo shortcuts, multi-step keyboard/mouse macros, automatic conflict detection, and emergency `L + R + Home` takeover toggle.
- **Auto Game Yield & Guided Hardware Self-Check**
  - Automatically detects running game processes and yields controller control, restoring desktop takeover on exit.
  - Built-in 8-stage grouped hardware self-check wizard with complete OS input isolation and dual visual + HD rumble feedback, paired with system tray and OSD notifications.
- **Single-File WPF Installer**
  - Compact ~5 MB single-file installer/uninstaller (`src/Installer`) with silent CLI modes and Windows Installed Apps integration.

### Requirements

- Windows 11 (x64)
- [.NET 11 Desktop Runtime / SDK](https://dotnet.microsoft.com/) (`net11.0-windows`)

### Installation

Download `JoyDesk-Setup-1.1.0.exe` from [GitHub Releases](https://github.com/fsk2142/JoyDesk/releases) and run the setup wizard.

### Build, Test & Package

```powershell
# Build main app (Release)
dotnet build src/JoyDesk/JoyDesk.csproj -c Release

# Run unit tests & headless WPF UI verification
dotnet run --project tests/JoyDeskTests/JoyDeskTests.csproj

# Package payload.zip and single-file Releases/JoyDesk-Setup-1.1.0.exe
dotnet run --project tests/Packager/Packager.csproj

# Run pre-flight verification suite (including SHA-256 artifact checks)
dotnet run --project tests/PreFlight/PreFlight.csproj
```

### Project Layout

```text
src/
  JoyDesk/        # Main WPF/WinForms tray application, HID driver, engine, 3D stage & models
  Installer/      # Single-file WPF setup wizard & uninstaller
tests/
  JoyDeskTests/   # Unit tests & headless WPF visual/regression harness
  Packager/       # Release payload & single-file installer builder
  PreFlight/      # End-to-end pre-release binary & UI verification suite
```
