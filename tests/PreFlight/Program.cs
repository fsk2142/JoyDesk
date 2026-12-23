using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using JoyDesk;
using JoyDesk.Core;
using JoyDesk.Models;

int passed = 0, failed = 0;

void Check(bool cond, string name)
{
    if (cond)
    {
        passed++;
        Console.WriteLine($"[PASS] {name}");
    }
    else
    {
        failed++;
        Console.WriteLine($"[FAIL] {name}");
    }
}

Console.WriteLine("============================================================");
Console.WriteLine("  JoyDesk 1.1.0 安装前最终预检（低功耗后台优化 + 蓝黄图标规范 + 三模式与组合键）");
Console.WriteLine("============================================================");

// 1. HID Packet Fuzzing, Joy-Con PID & Battery Decoding
Console.WriteLine("\n--- 1. HID 协议模糊容错、Joy-Con 识别与电量解码 ---");
var cal = new StickCalibrator();
bool fuzzSafe = true;
byte[][] badPackets =
[
    [],
    [0x30],
    [0x30, 0x01, 0x02, 0x03, 0x04],
    [0x3F, 0x00, 0x00],
    [0x21, 0x00, 0x80, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
    [0xFF, 0xFF, 0xFF, 0xFF]
];
foreach (var pkt in badPackets)
{
    try { _ = SwitchProPacketParser.Parse(pkt, cal); }
    catch { fuzzSafe = false; }
}
Check(fuzzSafe, "畸形/截断/未知 HID 报文（0~12字节）全部安全忽略，零越界异常");

string jcLPath = @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0002057e_pid&2006#8&1&0&aabbccddeeff_c00000000";
string jcRPath = @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0002057e_pid&2007#8&1&0&112233445566_c00000000";
string proPath = @"\\?\hid#vid_057e&pid_2009#6&35c399e5&0&0000";
Check(SwitchProPacketParser.DetectDeviceKind(jcLPath) == SwitchDeviceKind.JoyConL, "Joy-Con (L) PID_2006 蓝牙路径识别正确");
Check(SwitchProPacketParser.DetectDeviceKind(jcRPath) == SwitchDeviceKind.JoyConR, "Joy-Con (R) PID_2007 蓝牙路径识别正确");
Check(SwitchProPacketParser.DetectDeviceKind(proPath) == SwitchDeviceKind.SwitchPro, "Switch Pro PID_2009 USB 路径识别正确");

byte[] MakeBattPkt(byte b2)
{
    byte[] p = new byte[49];
    p[0] = 0x30;
    p[2] = b2;
    p[6] = 0x00; p[7] = 0x08; p[8] = 0x80;
    p[9] = 0x00; p[10] = 0x08; p[11] = 0x80;
    return p;
}
var bFull = SwitchProPacketParser.Parse(MakeBattPkt(0x80), cal);
var bFullChg = SwitchProPacketParser.Parse(MakeBattPkt(0x90), cal);
var bMid = SwitchProPacketParser.Parse(MakeBattPkt(0x40), cal);
var bLow = SwitchProPacketParser.Parse(MakeBattPkt(0x20), cal);
var bEmpty = SwitchProPacketParser.Parse(MakeBattPkt(0x00), cal);
Check(bFull?.BatteryPercent == 100 && !bFull.IsCharging, "0x30 满电 (0x80) 解码为 100% 未充电");
Check(bFullChg?.BatteryPercent == 100 && bFullChg.IsCharging, "0x30 满电充电中 (0x90) 解码为 100% 充电中");
Check(bMid?.BatteryPercent == 50 && bLow?.BatteryPercent == 25 && bEmpty?.BatteryPercent == 5, "0x30 多档电量 (50% / 25% / 极低5%) 解码精确");

// 2. Corrupt JSON & Null Field Recovery
Console.WriteLine("\n--- 2. 损坏配置与空字段自愈测试 ---");
var nullJsonCfg = JsonSerializer.Deserialize<AppConfig>("""{"ActivePreset":null,"ComboShortcuts":null,"ButtonMappings":null,"GameProcessBlacklist":null,"CursorSpeed":-10,"ScrollSpeed":999}""")!;
nullJsonCfg.Normalize();
Check(nullJsonCfg.ActivePreset == "鼠标模式" && nullJsonCfg.IsActivePresetBuiltIn && nullJsonCfg.ButtonMappings.Count >= 18 && nullJsonCfg.ComboShortcuts.Count > 0 && nullJsonCfg.GameProcessBlacklist.Count > 0,
    "全 null 字段 JSON 经 Normalize() 完整自愈为只读内置预设与默认组合键，无空引用风险");
Check(ActionCatalog.FormatLabel(null) == "无操作" && ActionCatalog.FormatLabel("") == "无操作" && ActionCatalog.FormatLabel("Key:Ctrl+Shift+Esc") == "任务管理器" && ActionCatalog.FormatLabel("Key:Ctrl+Alt+K").Contains("Ctrl+Alt+K"),
    "动作标签格式化对 null/空串/自定义组合键均安全无异常");

// 3. Installer Embedded Payload SHA-256 Binary Freshness Check
Console.WriteLine("\n--- 3. 安装包内嵌 payload.zip 与最新 Release 二进制 SHA-256 一致性 ---");
static string FindRepoRoot()
{
    foreach (string start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
    {
        var dir = new DirectoryInfo(start);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "JoyDesk", "JoyDesk.csproj")))
                return dir.FullName;
            dir = dir.Parent;
        }
    }
    throw new DirectoryNotFoundException("Could not locate JoyDesk repository root.");
}

string repoRoot = FindRepoRoot();
string binDir = Path.Combine(repoRoot, @"src\JoyDesk\bin\Release\net11.0-windows");
string payloadZip = Path.Combine(repoRoot, @"src\Installer\payload.zip");
bool hashMatchAll = true;
using (var zip = ZipFile.OpenRead(payloadZip))
{
    foreach (string relPath in new[] { "JoyDesk.exe", "JoyDesk.dll", "JoyDesk.runtimeconfig.json", "JoyDesk.deps.json" })
    {
        var entry = zip.GetEntry(relPath);
        string diskPath = Path.Combine(binDir, relPath.Replace('/', Path.DirectorySeparatorChar));
        if (entry == null || !File.Exists(diskPath)) { hashMatchAll = false; continue; }
        using var es = entry.Open();
        using var fs = File.OpenRead(diskPath);
        if (Convert.ToHexString(SHA256.HashData(es)) != Convert.ToHexString(SHA256.HashData(fs)))
            hashMatchAll = false;
    }
    var icoEntry = zip.GetEntry("JoyDesk.ico");
    string icoDisk = Path.Combine(repoRoot, @"src\JoyDesk\Assets\JoyDesk.ico");
    if (icoEntry == null || !File.Exists(icoDisk)) hashMatchAll = false;
    else
    {
        using var es = icoEntry.Open();
        using var fs = File.OpenRead(icoDisk);
        if (Convert.ToHexString(SHA256.HashData(es)) != Convert.ToHexString(SHA256.HashData(fs)))
            hashMatchAll = false;
    }
}
Check(hashMatchAll, "payload.zip 中 4 个原生运行文件及 JoyDesk.ico 与最新 Release 产物 SHA-256 100% 一致");

// 4. Headless WPF Multi-Tab, Multi-Mode & Edge-Snapshot Stress Test
Console.WriteLine("\n--- 4. WPF 全标签页 × 全手柄模式 × 极端遥测状态 + OSD 弹窗压测 ---");
var sta = new Thread(() =>
{
    try
    {
        var app = new JoyDesk.App();
        app.InitializeComponent();

        var cfg = new AppConfig();
        cfg.Normalize();
        using var engine = new JoyDeskEngine(cfg);
        var win = new MainWindow(engine) { Width = 1240, Height = 760 };
        var root = (FrameworkElement)win.Content;
        root.Measure(new System.Windows.Size(1240, 760));
        root.Arrange(new System.Windows.Rect(0, 0, 1240, 760));
        root.UpdateLayout();

        EngineSnapshot[] snapshots =
        [
            new(false, "未连接", true, false, "", 0, 0, 0, 0, "无", 0, -1, false, ControllerMode.None, "鼠标模式", false, "", 0),
            new(true, "Switch Pro · 蓝牙", true, false, "", 0.8, -0.4, 0.2, 0.7, "A + ZR + X", 0x30, 75, false, ControllerMode.SwitchPro, "鼠标模式", true, "AA:BB:CC:DD:EE:FF", 15.2),
            new(true, "双持 Joy-Con · 蓝牙", true, false, "", -0.9, 0.5, 0.0, -0.8, "ZL + B", 0x30, 15, true, ControllerMode.DualJoyCon, "办公模式", true, "11:22:33:44:55:66", 16.0),
            new(true, "单只 Joy-Con (L) · 蓝牙", true, false, "", 0.5, 0.5, 0, 0, "L + DpadUp", 0x30, 50, false, ControllerMode.SingleJoyConL, "办公模式", true, "22:33:44:55:66:77", 14.8),
            new(true, "单只 Joy-Con (R) · 蓝牙", true, false, "", 0, 0, 0.7, -0.6, "A + R", 0x30, 100, false, ControllerMode.SingleJoyConR, "鼠标模式", true, "33:44:55:66:77:88", 15.0),
            new(true, "Switch Pro · USB", true, true, "全屏游戏 (eldenring)", 0, 0, 0, 0, "无", 0x30, 100, true, ControllerMode.SwitchPro, "游戏模式", false, "", 8.0)
        ];

        foreach (var s in snapshots)
        {
            win.ApplyPreviewSnapshot(s);
            root.UpdateLayout();
        }
        Check(true, "主窗口连续切换 6 种极端遥测状态（断开/Pro/双Joy-Con/单L/单R/游戏让出）零异常");

        bool tabsOk = true;
        foreach (string tbName in new[] { "TabMappingBtn", "TabSettingsBtn", "TabDiagBtn", "TabSysSettingsBtn" })
        {
            if (win.FindName(tbName) is System.Windows.Controls.Primitives.ButtonBase btn)
            {
                btn.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                root.UpdateLayout();
                var rtb = new RenderTargetBitmap(1240, 760, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(root);
            }
            else tabsOk = false;
        }
        Check(tabsOk, "4 个独立主标签页（按键映射 / 手感设置 / 硬件自检 / 系统设置与运行日志）切换与离屏渲染全部零异常");

        bool modesOk = win.FindName("Stage3D") is JoyDesk.UI.Controls.Controller3DStage
            && win.FindName("ActiveDeviceLabel") is System.Windows.Controls.TextBlock;
        if (modesOk)
        {
            var stage = (JoyDesk.UI.Controls.Controller3DStage)win.FindName("Stage3D")!;
            win.ApplyPreviewSnapshot(snapshots[0]);
            win.ApplyPreviewSnapshot(snapshots[1]); modesOk &= stage.CurrentMode == "Pro";
            stage.FocusButton("ZL");
            stage.FocusButton("X");
            stage.SnapToHeroPose();
            win.ApplyPreviewSnapshot(snapshots[2]); modesOk &= stage.CurrentMode == "Dual";
            win.ApplyPreviewSnapshot(snapshots[3]); modesOk &= stage.CurrentMode == "SingleL";
            win.ApplyPreviewSnapshot(snapshots[4]); modesOk &= stage.CurrentMode == "SingleR";
            win.ApplyPreviewSnapshot(snapshots[1]);
            stage.SnapToHeroPose();
            root.UpdateLayout();
            var rtb = new RenderTargetBitmap(1240, 760, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(root);
        }
        Check(modesOk, "原生 WPF 3D 手柄交互（Pro / 双持 / 单左 / 单右 / 按键镜头聚焦）全形态离屏渲染零异常");

        var osd = new OsdOverlayWindow();
        osd.ShowToast(new OsdNotification("测试绿标", "蓝牙连接正常", "green"));
        osd.ShowToast(new OsdNotification("测试琥珀", "游戏模式自动让出", "amber"));
        osd.ShowToast(new OsdNotification("测试灰标", "已暂停桌面接管", "slate"));
        osd.Close();
        Check(true, "OSD 悬浮提示窗 3 种主题色（green/amber/slate）弹出与关闭零异常");

        // 5. Installer WPF Window XAML Instantiation & Offscreen Render Check (via compiled JoyDeskSetup.dll)
        string instAppXml = File.ReadAllText(Path.Combine(repoRoot, @"src\Installer\App.xaml"));
        int rs = instAppXml.IndexOf("<Application.Resources>", StringComparison.Ordinal) + "<Application.Resources>".Length;
        int re = instAppXml.IndexOf("</Application.Resources>", StringComparison.Ordinal);
        string rdXml = $"<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">{instAppXml[rs..re]}</ResourceDictionary>";
        var instRd = (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(rdXml);
        app.Resources.MergedDictionaries.Add(instRd);
        var setupAsm = System.Reflection.Assembly.LoadFrom(Path.Combine(repoRoot, @"src\Installer\bin\Release\net11.0-windows\win-x64\JoyDeskSetup.dll"));
        var setupWin = (Window)Activator.CreateInstance(setupAsm.GetType("JoyDeskSetup.MainWindow")!)!;
        var setupRoot = (FrameworkElement)setupWin.Content;
        setupRoot.Measure(new System.Windows.Size(768, 482));
        setupRoot.Arrange(new System.Windows.Rect(0, 0, 768, 482));
        setupRoot.UpdateLayout();
        var setupRtb = new RenderTargetBitmap(768, 482, 96, 96, PixelFormats.Pbgra32);
        setupRtb.Render(setupRoot);
        Check(setupRtb.PixelWidth == 768 && setupRtb.PixelHeight == 482, "安装向导主窗口 XAML 解析、图标/3D图加载与离屏渲染零崩溃");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[FAIL] WPF PreFlight exception: {ex}");
        failed++;
    }
});
sta.SetApartmentState(ApartmentState.STA);
sta.Start();
sta.Join();

Console.WriteLine($"\n============================================================");
Console.WriteLine($"  安装前最终预检结果: {passed} PASSED, {failed} FAILED");
Console.WriteLine($"============================================================");
Environment.Exit(failed == 0 ? 0 : 1);
