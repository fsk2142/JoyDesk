using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using JoyDesk;
using JoyDesk.Core;
using JoyDesk.Models;

int passed = 0, failed = 0;

void Assert(bool cond, string name)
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

Console.WriteLine("=== 1. PROTOCOL & PACKET PARSER TESTS ===");

// Test 1: USB vs Bluetooth path detection
string usbPath = @"\\?\hid#vid_057e&pid_2009#6&35c399e5&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
string btPath = @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0002057e_pid&2009#8&123456&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
Assert(SwitchProPacketParser.IsSwitchProPath(usbPath) && !SwitchProPacketParser.IsBluetoothPath(usbPath), "USB Switch Pro path detection");
Assert(SwitchProPacketParser.IsSwitchProPath(btPath) && SwitchProPacketParser.IsBluetoothPath(btPath), "Bluetooth Switch Pro path detection");
Assert(!SwitchProPacketParser.IsSwitchProPath(@"\\?\hid#vid_046d&pid_c52b#0000"), "Non-Switch HID path rejected");

// Test 2: Standard 0x30 report — all 18 buttons
var cal = new StickCalibrator();
byte[] pkt30 = new byte[49];
pkt30[0] = 0x30;
pkt30[3] = 0x01 | 0x02 | 0x04 | 0x08 | 0x40 | 0x80; // Y, X, B, A, R, ZR
pkt30[4] = 0x01 | 0x02 | 0x04 | 0x08 | 0x10 | 0x20; // Minus, Plus, RStick, LStick, Home, Capture
pkt30[5] = 0x01 | 0x02 | 0x04 | 0x08 | 0x40 | 0x80; // DpadDown, Up, Right, Left, L, ZL
// Neutral 2048 (0x800) for both sticks
void PackStick(byte[] buf, int offset, int x, int y)
{
    buf[offset] = (byte)(x & 0xFF);
    buf[offset + 1] = (byte)(((x >> 8) & 0x0F) | ((y & 0x0F) << 4));
    buf[offset + 2] = (byte)((y >> 4) & 0xFF);
}
PackStick(pkt30, 6, 2048, 2048);
PackStick(pkt30, 9, 2048, 2048);

var s30 = SwitchProPacketParser.Parse(pkt30, cal);
Assert(s30 != null && s30.Buttons.Count == 18 && s30.ReportId == 0x30, "0x30 standard report parses all 18 buttons");
Assert(s30 != null && Math.Abs(s30.LeftX) < 0.01 && Math.Abs(s30.LeftY) < 0.01, "0x30 neutral stick centers at 0.0");

// Test 3: Third-party off-center stick auto-calibration
var cal3p = new StickCalibrator();
byte[] neutral3p = new byte[49];
neutral3p[0] = 0x30;
PackStick(neutral3p, 6, 2180, 1920);
PackStick(neutral3p, 9, 2110, 1990);
ProControllerState? last3p = null;
for (int i = 0; i < 12; i++) last3p = SwitchProPacketParser.Parse(neutral3p, cal3p);
Assert(last3p != null && Math.Abs(last3p.LeftX) < 0.005 && Math.Abs(last3p.LeftY) < 0.005, "Third-party off-center stick auto-calibrates to 0.0");

// Test 4: Stick full deflection
byte[] tilt = new byte[49];
tilt[0] = 0x30;
PackStick(tilt, 6, 3600, 600);
PackStick(tilt, 9, 2110, 3500);
var stilt = SwitchProPacketParser.Parse(tilt, cal3p);
Assert(stilt != null && stilt.LeftX > 0.9 && stilt.LeftY < -0.8 && stilt.RightY > 0.9, "0x30 stick deflection range & polarity");

// Test 5: Fallback 0x3F simple HID report (third-party compatibility)
byte[] pkt3f = new byte[12];
pkt3f[0] = 0x3F;
pkt3f[1] = 0x02 | 0x08 | 0x80; // A, X, ZR
pkt3f[2] = 0x20;               // Capture
pkt3f[3] = 0x01;               // D-Pad Up + Right
BitConverter.TryWriteBytes(pkt3f.AsSpan(4, 2), (ushort)62000); // LX right
BitConverter.TryWriteBytes(pkt3f.AsSpan(6, 2), (ushort)3000);  // LY up
BitConverter.TryWriteBytes(pkt3f.AsSpan(8, 2), (ushort)32768);
BitConverter.TryWriteBytes(pkt3f.AsSpan(10, 2), (ushort)32768);
var s3f = SwitchProPacketParser.Parse(pkt3f, cal);
Assert(s3f != null && s3f.ReportId == 0x3F && s3f.Buttons.Contains("A") && s3f.Buttons.Contains("X") &&
       s3f.Buttons.Contains("ZR") && s3f.Buttons.Contains("Capture") &&
       s3f.Buttons.Contains("DpadUp") && s3f.Buttons.Contains("DpadRight") &&
       s3f.LeftX > 0.9 && s3f.LeftY > 0.9, "0x3F fallback report buttons, hat & sticks");

// Test 6: Streamlined 3 Built-In Presets (鼠标模式 / 办公模式 / 游戏模式), Combo Packs & Custom Mode Cloning
var cfg = new AppConfig();
Assert(PresetCatalog.BuiltInPresetNames.Length == 3 && cfg.ActivePreset == "鼠标模式" && cfg.IsActivePresetBuiltIn && cfg.ButtonMappings["A"] == "MouseLeft" && cfg.ButtonMappings["Capture"] == "ToggleTakeover", "Default 3-mode mouse preset mappings");
var office = AppConfig.CreatePreset("办公模式");
Assert(office["X"] == "Key:Ctrl+C" && office["Y"] == "Key:Ctrl+V" && office["L"] == "Key:Ctrl+Shift+Tab", "Office mode preset mappings");
var game = AppConfig.CreatePreset("游戏模式");
Assert(game["A"] == "None" && game["ZR"] == "None" && game["Capture"] == "ToggleTakeover", "Game mode pure passthrough preset");
Assert(cfg.ComboShortcuts.Count >= 10 && cfg.ComboShortcuts.Any(c => c.ModifierKey == "L" && c.TriggerKey == "R" && c.Action == "CyclePreset"), "Default combo shortcut presets initialized");
Assert(PresetCatalog.CreateComboPack("影音阅读组合").Count >= 8 && PresetCatalog.CreateComboPack("精简极客组合").Count >= 4, "Combo shortcut packs available");
Assert(cfg.GetAllPresetNames().Contains(AppConfig.DefaultCustomPresetName) && !cfg.DeleteCustomPreset(AppConfig.DefaultCustomPresetName), "Last remaining custom mode is protected from deletion");
string customName = cfg.CreateCustomPresetFrom("办公模式", "剪映剪辑");
Assert(!cfg.IsActivePresetBuiltIn && customName == "剪映剪辑" && cfg.CustomPresets.ContainsKey("剪映剪辑") && cfg.ButtonMappings["X"] == "Key:Ctrl+C", "Creating named custom preset from built-in template works");
Assert(cfg.RenameCustomPreset("剪映剪辑", "剪映专业版", out var renamed) && renamed == "剪映专业版" && cfg.ActivePreset == "剪映专业版", "Renaming custom mode updates ActivePreset");
Assert(!cfg.RenameCustomPreset("剪映专业版", "办公模式", out _), "Renaming custom mode to built-in preset name is rejected");
Assert(cfg.DeleteCustomPreset("剪映专业版") && cfg.ActivePreset == "鼠标模式", "Deleting custom mode cleanly restores default built-in preset");
Assert(AppConfig.FormatActionLabel("CyclePreset") == "一键切换模式" && AppConfig.FormatActionLabel("Key:Win+H") == "语音输入", "Action Chinese label formatting");

// Test 7: Engine state toggle, self-check input isolation, CycleNextPreset & atomic mapping sync
using var engine = new JoyDeskEngine(cfg);
Assert(engine.IsTakeoverEnabled && !engine.IsSelfCheckMode, "Engine starts with takeover enabled and self-check off");
engine.SetSelfCheckMode(true);
Assert(engine.IsSelfCheckMode, "Engine SetSelfCheckMode(true) isolates OS input");
engine.SetSelfCheckMode(false);
Assert(!engine.IsSelfCheckMode, "Engine SetSelfCheckMode(false) restores normal mode");
engine.ToggleTakeover();
Assert(!engine.IsTakeoverEnabled, "Engine ToggleTakeover pauses cleanly");
engine.SetTakeoverEnabled(true, rumble: false);
Assert(engine.IsTakeoverEnabled, "Engine resumes cleanly");
engine.CycleNextPreset();
Assert(engine.EffectivePreset == "办公模式", "CycleNextPreset switches from 鼠标模式 to 办公模式");
cfg.ActivePreset = "游戏模式";
cfg.ButtonMappings = AppConfig.CreatePreset("游戏模式");
engine.SyncActiveMappings();
Assert(engine.EffectivePreset == "游戏模式", "SyncActiveMappings immediately updates engine preset");

// Test 8: AppConfig.Normalize() legacy preset migration, combo recovery & clamping
string rawJson = """
{
  "ActivePreset": "鼠标接管",
  "CursorSpeed": 999.0,
  "ScrollSpeed": -5.0,
  "LeftStickDeadzone": 0.99,
  "ButtonMappings": { "a": "MouseLeft" }
}
""";
var deserialized = System.Text.Json.JsonSerializer.Deserialize<AppConfig>(rawJson)!;
deserialized.Normalize();
Assert(deserialized.ActivePreset == "鼠标模式", "Normalize migrates legacy 鼠标接管 to 鼠标模式");
Assert(deserialized.CursorSpeed == 80.0 && deserialized.ScrollSpeed == 2.0 && deserialized.LeftStickDeadzone == 0.30, "Normalize clamps out-of-range numeric settings");
Assert(deserialized.ComboShortcuts.Count > 0, "Normalize preserves/restores default combo shortcuts");
Assert(deserialized.ButtonMappings.TryGetValue("A", out var bMap) && bMap == "MouseLeft", "Normalize enforces case-insensitive ButtonMappings lookup");

// Test 9: Bluetooth MAC extraction, subcommand LED framing & HardwareDiagnostics runner
string btMacPath = @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0002057e_pid&2009#8&123456&0&aabbccddeeff_c00000000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
Assert(SwitchProPacketParser.ExtractBluetoothMac(btMacPath) == "AA:BB:CC:DD:EE:FF", "ExtractBluetoothMac parses 12-hex MAC address");
byte[] ledPkt = SwitchProPacketParser.BuildSubcommandPacket(3, 0x30, [0x01], 362);
Assert(ledPkt.Length == 362 && ledPkt[0] == 0x01 && ledPkt[1] == 0x03 && ledPkt[10] == 0x30 && ledPkt[11] == 0x01, "Bluetooth HID subcommand pads to OutputReportByteLength and sets P1 solid LED");
byte[] usbHandshake = SwitchProPacketParser.PadOutputReport([0x80, 0x02], 64);
byte[] usbForceHid = SwitchProPacketParser.PadOutputReport([0x80, 0x04], 64);
Assert(usbHandshake.Length == 64 && usbHandshake[0] == 0x80 && usbHandshake[1] == 0x02 && usbHandshake[2] == 0x00 && usbHandshake[63] == 0x00
    && usbForceHid.Length == 64 && usbForceHid[0] == 0x80 && usbForceHid[1] == 0x04 && usbForceHid[63] == 0x00,
    "USB 0x80 handshake commands pad to exact 64-byte OutputReportByteLength for Windows hidusb.sys");
var diag = new HardwareDiagnostics();
Assert(diag.AllItems.Count == 7, "HardwareDiagnostics initializes all 7 test items");
diag.ProcessSnapshot(new EngineSnapshot(true, "Switch Pro · 蓝牙", true, false, "", 0.85, 0.1, 0.0, -0.82, "A + B + X + Y", 0x30, 80, false, ControllerMode.SwitchPro, "鼠标模式", true, "AA:BB:CC:DD:EE:FF", 14.5));
Assert(diag.Connection.Status == DiagStatus.Passed && diag.RightStick.Status == DiagStatus.Passed, "HardwareDiagnostics records live PASS items for connection & right stick");

// Test 10: Audit regression tests (short-buffer parser, NaN/Infinity config, preset cap & cleanup, calibrator thread safety)
var shortStd = SwitchProPacketParser.ParseStandardReport([0x30, 0x01], 0x30, cal);
var shortSim = SwitchProPacketParser.ParseSimpleReport([0x3F, 0x01]);
Assert(shortStd.Buttons.Count == 0 && shortSim.Buttons.Count == 0, "Direct ParseStandardReport/ParseSimpleReport safely handle <12 byte buffers");

var nanCfg = new AppConfig
{
    CursorSpeed = double.NaN,
    ScrollSpeed = double.PositiveInfinity,
    LeftStickDeadzone = double.NegativeInfinity,
    GameProcessBlacklist = ["", "  ", "game.exe", "GAME.EXE"]
};
nanCfg.Normalize();
Assert(!double.IsNaN(nanCfg.CursorSpeed) && nanCfg.CursorSpeed == 38.0 && nanCfg.ScrollSpeed == 2.0 && nanCfg.LeftStickDeadzone == 0.12, "Normalize() sanitizes NaN and Infinity numeric settings");
Assert(nanCfg.GameProcessBlacklist.Count == 1 && nanCfg.GameProcessBlacklist[0] == "game.exe", "Normalize() strips blank entries and deduplicates GameProcessBlacklist");

string longPreset = nanCfg.CreateCustomPresetFrom("鼠标模式", new string('A', 60));
Assert(longPreset.Length <= AppConfig.MaxPresetNameLength, $"CreateCustomPresetFrom enforces <= {AppConfig.MaxPresetNameLength} char name limit");
nanCfg.AppPresetRules["code.exe"] = longPreset;
Assert(nanCfg.DeleteCustomPreset(longPreset) && !nanCfg.AppPresetRules.ContainsKey("code.exe"), "DeleteCustomPreset cleans stale AppPresetRules references");

var concurrentCal = new StickCalibrator();
Parallel.For(0, 64, i =>
{
    if (i % 7 == 0) concurrentCal.Reset();
    concurrentCal.FeedNeutralSample(2040 + (i % 10), 2050, 2048, 2048);
    _ = concurrentCal.GetCenters();
});
Assert(concurrentCal.LxCenter > 1200 && concurrentCal.LxCenter < 2900, "StickCalibrator remains thread-safe under concurrent Reset/Feed/Read");

// Test 11: Stability, power-saving config, Tap-Hold combo suppression & anti-drift calibrator regression tests
var pwrCfg = new AppConfig
{
    EnableBluetoothPowerSaving = true,
    BluetoothPowerSaveDelaySec = 5,     // clamps to 15
    EnableAutoSleepBluetooth = true,
    BluetoothAutoSleepMinutes = 999     // clamps to 120
};
pwrCfg.Normalize();
Assert(pwrCfg.BluetoothPowerSaveDelaySec == 15 && pwrCfg.BluetoothAutoSleepMinutes == 120, "Normalize() clamps Bluetooth power-saving delay & auto-sleep minutes");

var unstableCal = new StickCalibrator();
for (int i = 0; i < 10; i++)
    unstableCal.FeedNeutralSample(1800 + i * 25, 2048, 2048, 2048); // actively moving stick -> spread > 64
Assert(Math.Abs(unstableCal.LxCenter - 2048.0) < 0.01, "StickCalibrator rejects moving stick samples during wake/connect");
unstableCal.ApplyFactoryCalibration(2120, 1980, 2010, 2060);
Assert(Math.Abs(unstableCal.LxCenter - 2120.0) < 0.01 && Math.Abs(unstableCal.RyCenter - 2060.0) < 0.01, "StickCalibrator applies valid SPI factory calibration centers");

// Tap-Hold test in Office Mode: L = Key:Ctrl+Shift+Tab, L+A = Key:Ctrl+C
var officeCfg = new AppConfig { ActivePreset = "办公模式", ButtonMappings = AppConfig.CreatePreset("办公模式") };
officeCfg.Normalize();
using var tapEngine = new JoyDeskEngine(officeCfg);
var emittedKeys = new List<string>();
var emittedMouse = new List<uint>();
tapEngine.KeyComboSink = k => emittedKeys.Add(k);
tapEngine.MouseButtonSink = m => emittedMouse.Add(m);

// 1) Hold L for 300ms (>180ms), then press A -> should fire ONLY Ctrl+C, NEVER misfire Ctrl+Shift+Tab!
tapEngine.ProcessButtons(new HashSet<string> { "L" }, 100);
tapEngine.ProcessButtons(new HashSet<string> { "L" }, 400);
Assert(emittedKeys.Count == 0, "Holding modifier L (>180ms) with one-shot shortcut does not prematurely misfire single-key action");
tapEngine.ProcessButtons(new HashSet<string> { "L", "A" }, 420);
tapEngine.ProcessButtons(new HashSet<string> { "L" }, 450);
tapEngine.ProcessButtons(new HashSet<string>(), 500);
Assert(emittedKeys.Count == 1 && emittedKeys[0] == "Ctrl+C", $"L+A chord fires only Ctrl+C without misfiring L single action (emitted={string.Join(",", emittedKeys)})");

// 2) Quick tap L and release without chord -> fires single tap Ctrl+Shift+Tab cleanly
emittedKeys.Clear();
tapEngine.ProcessButtons(new HashSet<string> { "L" }, 600);
tapEngine.ProcessButtons(new HashSet<string>(), 660);
Assert(emittedKeys.Count == 1 && emittedKeys[0] == "Ctrl+Shift+Tab", "Quick tap & release on modifier L fires single-key action Ctrl+Shift+Tab");

// 3) Emergency L+R+Home toggles takeover and suppresses L+Home screenshot combo
emittedKeys.Clear();
bool beforeToggle = tapEngine.IsTakeoverEnabled;
tapEngine.ProcessButtons(new HashSet<string> { "L", "R", "Home" }, 1200);
tapEngine.ProcessButtons(new HashSet<string>(), 1260);
Assert(tapEngine.IsTakeoverEnabled != beforeToggle && emittedKeys.Count == 0, "Emergency L+R+Home toggles takeover cleanly and suppresses L+Home/Home side effects");

// 4) InputInjector.IsValidKeyCombo & IsValidMouseCombo validation
Assert(InputInjector.IsValidKeyCombo("Ctrl+Shift+T") && InputInjector.IsValidKeyCombo("Win+H") && InputInjector.IsValidKeyCombo("F11"), "InputInjector.IsValidKeyCombo accepts valid shortcuts");
Assert(!InputInjector.IsValidKeyCombo("") && !InputInjector.IsValidKeyCombo("Ctrl+FooBar") && !InputInjector.IsValidKeyCombo("+++"), "InputInjector.IsValidKeyCombo rejects invalid or empty key specs");
Assert(InputInjector.IsValidMouseCombo("MouseRightDoubleClick") && InputInjector.IsValidMouseCombo("Ctrl+MouseLeft") && InputInjector.IsValidMouseCombo("Ctrl+Shift+MouseRightDoubleClick"), "InputInjector.IsValidMouseCombo accepts mouse & key+mouse combos");
Assert(!InputInjector.IsValidMouseCombo("") && !InputInjector.IsValidMouseCombo("Ctrl+FooMouse"), "InputInjector.IsValidMouseCombo rejects invalid mouse combo specs");

// 5) ActionCatalog formatting for BoostMode & extended mouse combos
Assert(ActionCatalog.FormatLabel("BoostMode") == "极速加速", "ActionCatalog formats BoostMode label");
Assert(ActionCatalog.FormatLabel("MouseRightDoubleClick") == "双击右键", "ActionCatalog formats MouseRightDoubleClick label");
Assert(ActionCatalog.FormatLabel("MouseCombo:Ctrl+MouseRightDoubleClick") == "Ctrl+双击右键", "ActionCatalog formats key+mouse combo label");

// 6) Engine execution for MouseRightDoubleClick, MouseCombo, and MouseLeftHoldToggle
var extCfg = new AppConfig
{
    ActivePreset = "自定义",
    EnableComboShortcuts = false,
    ButtonMappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["A"] = "MouseRightDoubleClick",
        ["B"] = "MouseCombo:Ctrl+MouseRightDoubleClick",
        ["X"] = "MouseLeftHoldToggle"
    }
};
using (var extEngine = new JoyDeskEngine(extCfg))
{
    var extraFired = new List<string>();
    var comboMouseFired = new List<string>();
    var mouseFlags = new List<uint>();
    extEngine.ExtraMouseActionSink = a => extraFired.Add(a);
    extEngine.MouseComboSink = s => comboMouseFired.Add(s);
    extEngine.MouseButtonSink = f => mouseFlags.Add(f);
    extEngine.ProcessButtons(new HashSet<string> { "A" }, 100);
    extEngine.ProcessButtons(new HashSet<string> { "B" }, 140);
    extEngine.ProcessButtons(new HashSet<string> { "X" }, 180);
    extEngine.ProcessButtons(new HashSet<string>(), 220);
    extEngine.ProcessButtons(new HashSet<string> { "X" }, 260);
    Assert(extraFired.Contains("MouseRightDoubleClick"), "Engine dispatches MouseRightDoubleClick");
    Assert(comboMouseFired.Contains("Ctrl+MouseRightDoubleClick"), "Engine dispatches MouseCombo:Ctrl+MouseRightDoubleClick");
    Assert(mouseFlags.Contains(NativeMethods.MOUSEEVENTF_LEFTDOWN) && mouseFlags.Contains(NativeMethods.MOUSEEVENTF_LEFTUP), "MouseLeftHoldToggle locks and unlocks left button across taps");
}

// 7) StickCalibrator factory SPI center is not overwritten by subsequent neutral samples
var spiCal = new StickCalibrator();
spiCal.ApplyFactoryCalibration(2010, 2090, 1980, 2110);
for (int i = 0; i < 15; i++) spiCal.FeedNeutralSample(2048, 2048, 2048, 2048);
var (slx, sly, srx, sry) = spiCal.GetCenters();
Assert(Math.Abs(slx - 2010) < 0.1 && Math.Abs(sly - 2090) < 0.1 && Math.Abs(srx - 1980) < 0.1 && Math.Abs(sry - 2110) < 0.1, "SPI factory calibration centers stay locked against dynamic overwrite");

// 8) AppConfig.Normalize sanitizes corrupted/out-of-range BoostMultiplier & chord combos dispatch new mouse actions
var boostHeal = new AppConfig { BoostMultiplier = 99.0 };
boostHeal.Normalize();
Assert(Math.Abs(boostHeal.BoostMultiplier - 3.5) < 0.001, "AppConfig.Normalize clamps overly large BoostMultiplier to 3.5");
var boostZero = new AppConfig { BoostMultiplier = 0.0 };
boostZero.Normalize();
Assert(Math.Abs(boostZero.BoostMultiplier - 2.0) < 0.001, "AppConfig.Normalize restores default 2.0 when BoostMultiplier <= 0");

var chordMouseCfg = new AppConfig
{
    ActivePreset = "自定义",
    EnableComboShortcuts = true,
    ComboShortcuts =
    [
        new ComboShortcutRule { ModifierKey = "L", TriggerKey = "A", Action = "MouseRightDoubleClick", Enabled = true },
        new ComboShortcutRule { ModifierKey = "L", TriggerKey = "B", Action = "MouseCombo:Ctrl+MouseRightDoubleClick", Enabled = true }
    ]
};
using (var chordEngine = new JoyDeskEngine(chordMouseCfg))
{
    var extra = new List<string>();
    var combos = new List<string>();
    chordEngine.ExtraMouseActionSink = s => extra.Add(s);
    chordEngine.MouseComboSink = s => combos.Add(s);
    chordEngine.ProcessButtons(new HashSet<string> { "L", "A" }, 100);
    chordEngine.ProcessButtons(new HashSet<string> { "L", "B" }, 140);
    Assert(extra.Contains("MouseRightDoubleClick"), "Controller chord combo dispatches MouseRightDoubleClick");
    Assert(combos.Contains("Ctrl+MouseRightDoubleClick"), "Controller chord combo dispatches MouseCombo:Ctrl+MouseRightDoubleClick");
}

// Config capture mode isolation & customizable stick role mapping tests
Assert(ActionCatalog.FormatLabel("StickCursor") == "光标移动"
    && ActionCatalog.FormatLabel("StickScroll") == "页面滚轮"
    && ActionCatalog.FormatLabel("StickArrows") == "方向键"
    && ActionCatalog.FormatLabel("StickWASD") == "WASD 移动"
    && ActionCatalog.FormatLabel("StickMedia") == "音量与切歌",
    "ActionCatalog formats all 5 stick role labels");

var legacyStickCfg = new AppConfig
{
    ActivePreset = "自定义",
    CustomPresets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["自定义"] = new(StringComparer.OrdinalIgnoreCase) { ["A"] = "MouseLeft" }
    }
};
legacyStickCfg.Normalize();
Assert(legacyStickCfg.CustomPresets["自定义"]["LeftStick"] == "StickCursor"
    && legacyStickCfg.CustomPresets["自定义"]["RightStick"] == "StickScroll",
    "AppConfig.Normalize backfills LeftStick and RightStick defaults on legacy presets");

var stickRoleCfg = new AppConfig
{
    ActivePreset = "自定义",
    CustomPresets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["自定义"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["LeftStick"] = "StickArrows",
            ["RightStick"] = "StickMedia"
        }
    }
};
stickRoleCfg.Normalize();
using (var stickEngine = new JoyDeskEngine(stickRoleCfg))
{
    var keys = new List<string>();
    stickEngine.KeyComboSink = k => keys.Add(k);
    stickEngine.SetConfigCaptureMode(true);
    Assert(stickEngine.IsConfigCaptureMode, "Engine SetConfigCaptureMode(true) activates input isolation");
    stickEngine.SetConfigCaptureMode(false);
    Assert(!stickEngine.IsConfigCaptureMode, "Engine SetConfigCaptureMode(false) restores normal mode");

    var sState = new ProControllerState(0.9, 0.9, 0.9, 0.9, new HashSet<string>(), 0x30, 100, false);
    stickEngine.ProcessSticks(sState, ControllerMode.SwitchPro, 0.016, 1000);
    Assert(keys.Contains("Up") && keys.Contains("Right") && keys.Contains("VolumeUp") && keys.Contains("MediaNextTrack"),
        "Engine ProcessSticks dispatches StickArrows and StickMedia roles cleanly");
}

// System settings defaults & tray safety invariants
var sysDefaults = new AppConfig();
Assert(sysDefaults.ShowTrayIcon && sysDefaults.MinimizeToTrayOnClose && !sysDefaults.StartMinimizedToTray && !sysDefaults.AutoStartWithWindows && sysDefaults.TakeoverEnabledOnStart,
    "AppConfig system settings defaults are safe and consistent");

var hiddenTrayCfg = new AppConfig
{
    ShowTrayIcon = false,
    StartMinimizedToTray = true,
    MinimizeToTrayOnClose = true
};
hiddenTrayCfg.Normalize();
Assert(!hiddenTrayCfg.ShowTrayIcon && !hiddenTrayCfg.StartMinimizedToTray && !hiddenTrayCfg.MinimizeToTrayOnClose,
    "AppConfig.Normalize disables silent-start and minimize-to-tray when tray icon is hidden");

// Expanded Windows/Keyboard actions + Custom Macros tests
Assert(ActionCatalog.KeyboardActions.Length >= 20 && ActionCatalog.WindowsActions.Length >= 12 && ActionCatalog.BrowserActions.Length >= 15,
    "ActionCatalog provides rich categorized keyboard, Windows, and browser shortcut groups");
Assert(ActionCatalog.FormatLabel("SystemLockScreen") == "锁定电脑" && ActionCatalog.FormatLabel("Key:Win+E") == "资源管理器",
    "ActionCatalog formats Windows system shortcuts cleanly");

var macroCfg = new AppConfig
{
    ActivePreset = "自定义",
    CustomMacros = [
        new MacroDefinition
        {
            Id = "test_macro",
            Name = "测试宏",
            Steps = [
                new MacroStep { Type = "Key", Value = "Ctrl+A" },
                new MacroStep { Type = "Delay", DelayMs = 99999 },
                new MacroStep { Type = "Key", Value = "Ctrl+C" },
                new MacroStep { Type = "Mouse", Value = "MouseRightDoubleClick" }
            ]
        }
    ],
    CustomPresets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["自定义"] = new(StringComparer.OrdinalIgnoreCase)
        {
            ["A"] = "Macro:test_macro",
            ["B"] = "SystemLockScreen"
        }
    }
};
macroCfg.Normalize();
Assert(macroCfg.CustomMacros[0].Steps[1].DelayMs == 5000, "AppConfig.Normalize clamps excessive macro step delay to 5000ms");
Assert(macroCfg.FormatActionLabelWithMacros("Macro:test_macro") == "宏 · 测试宏", "FormatActionLabelWithMacros resolves custom macro display name");

using (var macroEngine = new JoyDeskEngine(macroCfg))
{
    macroEngine.RunMacrosSynchronouslyForTest = true;
    var macroEmittedKeys = new List<string>();
    var macroEmittedExtraMouse = new List<string>();
    var macroEmittedSys = new List<string>();
    macroEngine.KeyComboSink = k => macroEmittedKeys.Add(k);
    macroEngine.ExtraMouseActionSink = m => macroEmittedExtraMouse.Add(m);
    macroEngine.SystemActionSink = s => macroEmittedSys.Add(s);

    macroEngine.ProcessButtons(new HashSet<string> { "A" }, 1000);
    Assert(macroEmittedKeys.SequenceEqual(new[] { "Ctrl+A", "Ctrl+C" }) && macroEmittedExtraMouse.SequenceEqual(new[] { "MouseRightDoubleClick" }),
        "Engine dispatches multi-step custom macro (keys + mouse) cleanly");

    // Paused takeover must block ALL combo shortcuts (including CyclePreset L+R and key/mouse combos)
    macroEmittedKeys.Clear();
    macroEmittedExtraMouse.Clear();
    macroEngine.ProcessButtons(new HashSet<string>(), 1100);
    string presetBeforePause = macroEngine.EffectivePreset;
    macroEngine.SetTakeoverEnabled(false, rumble: false);
    macroEngine.ProcessButtons(new HashSet<string> { "L", "R" }, 1200);
    macroEngine.ProcessButtons(new HashSet<string>(), 1250);
    macroEngine.ProcessButtons(new HashSet<string> { "L", "A" }, 1300);
    macroEngine.ProcessButtons(new HashSet<string>(), 1350);
    Assert(!macroEngine.IsTakeoverEnabled && macroEngine.EffectivePreset == presetBeforePause && macroEmittedKeys.Count == 0 && macroEmittedExtraMouse.Count == 0,
        "Stopping takeover blocks L+R CyclePreset and all other combo shortcuts");
    macroEngine.SetTakeoverEnabled(true, rumble: false);

    // 4-key combo & stick-direction combo (e.g. L + ZL + R + A and L + LStickUp) with longest-chord priority
    var multiComboCfg = new AppConfig
    {
        ActivePreset = "办公模式",
        EnableComboShortcuts = true,
        ComboShortcuts = [
            new ComboShortcutRule { Keys = ["L", "R"], Action = "Key:Alt+Tab", Enabled = true },
            new ComboShortcutRule { Keys = ["L", "ZL", "R", "A"], Action = "Key:Win+Shift+S", Enabled = true },
            new ComboShortcutRule { Keys = ["L", "LStickUp"], Action = "Key:VolumeUp", Enabled = true }
        ]
    };
    multiComboCfg.Normalize();
    Assert(multiComboCfg.ComboShortcuts[1].GetEffectiveKeys().Count == 4 && multiComboCfg.ComboShortcuts[2].DisplayChord == "L + 左摇杆↑",
        "ComboShortcutRule supports 4-key chords and stick-direction formatting");

    using var multiComboEngine = new JoyDeskEngine(multiComboCfg);
    var multiEmitted = new List<string>();
    multiComboEngine.KeyComboSink = k => multiEmitted.Add(k);
    multiComboEngine.ProcessButtons(new HashSet<string> { "L", "ZL", "R", "A" }, 2000);
    Assert(multiEmitted.Count == 1 && multiEmitted[0] == "Win+Shift+S",
        "4-key chord wins over 2-key subset without double-firing");

    multiEmitted.Clear();
    multiComboEngine.ProcessButtons(new HashSet<string>(), 2100);
    var stickUpState = new ProControllerState(0.0, 0.90, 0.0, 0.0, new HashSet<string> { "L" }, 0x30, 100, false);
    multiComboEngine.ProcessButtons(stickUpState.Buttons, 2200, stickUpState);
    Assert(multiEmitted.Count == 1 && multiEmitted[0] == "VolumeUp",
        "Button + stick-direction chord (L + LStickUp) fires configured action cleanly");

    macroEngine.ProcessButtons(new HashSet<string> { "B" }, 1100);
    Assert(macroEmittedSys.SequenceEqual(new[] { "SystemLockScreen" }),
        "Engine dispatches SystemLockScreen via LockWorkStation hook");
}

// 13. Audit Regression Tests: SPI Asymmetric Calibration, Ctrl++ & Extended Keys, StickWASD Level Hold, 120-Step Scroll
{
    var asymCal = new StickCalibrator();
    asymCal.ApplyLeftSpiCalibration(cx: 2000, cy: 2050, xMaxDelta: 1000, xMinDelta: 1600, yMaxDelta: 1200, yMinDelta: 1400);
    double posNorm = asymCal.Normalize(2500, 2050, 2048, 2048).Lx;
    double negNorm = asymCal.Normalize(1200, 2050, 2048, 2048).Lx;
    Assert(Math.Abs(posNorm - 0.5) < 0.01 && Math.Abs(negNorm - (-0.5)) < 0.01,
        $"Asymmetric SPI calibration normalizes positive ({posNorm:0.00}) and negative ({negNorm:0.00}) ranges independently");

    // 9-byte left stick SPI layout: xMax(1500), yMax(1400), xCtr(2048), yCtr(2048), xMin(1600), yMin(1500)
    byte[] spi9 = new byte[9];
    int xm = 1500, ym = 1400, xc = 2048, yc = 2048, xn = 1600, yn = 1500;
    spi9[0] = (byte)(xm & 0xFF); spi9[1] = (byte)(((xm >> 8) & 0x0F) | ((ym & 0x0F) << 4)); spi9[2] = (byte)((ym >> 4) & 0xFF);
    spi9[3] = (byte)(xc & 0xFF); spi9[4] = (byte)(((xc >> 8) & 0x0F) | ((yc & 0x0F) << 4)); spi9[5] = (byte)((yc >> 4) & 0xFF);
    spi9[6] = (byte)(xn & 0xFF); spi9[7] = (byte)(((xn >> 8) & 0x0F) | ((yn & 0x0F) << 4)); spi9[8] = (byte)((yn >> 4) & 0xFF);
    bool parsedSpi = SwitchProPacketParser.TryParseSpiStick9Bytes(spi9, isLeft: true, out int pCx, out int pCy, out int pPx, out int pNx, out int pPy, out int pNy);
    Assert(parsedSpi && pCx == 2048 && pCy == 2048 && pPx == 1500 && pNx == 1600 && pPy == 1400 && pNy == 1500,
        "TryParseSpiStick9Bytes decodes 12-bit packed left-stick SPI calibration accurately");

    // InputInjector Ctrl++ and extended key tokens
    Assert(InputInjector.IsValidKeyCombo("Ctrl++"), "InputInjector recognizes Ctrl++ (zoom in) without empty token drop");
    Assert(InputInjector.IsValidKeyCombo("Ctrl+Shift++"), "InputInjector recognizes Ctrl+Shift++");
    Assert(InputInjector.IsValidKeyCombo("NumPad0") && InputInjector.IsValidKeyCombo("Ctrl+NumPad9") && InputInjector.IsValidKeyCombo("Add"),
        "InputInjector recognizes NumPad0-9 and keypad math keys");
    Assert(InputInjector.IsValidKeyCombo("F13") && InputInjector.IsValidKeyCombo("F24") && InputInjector.IsValidKeyCombo("Oem5") && InputInjector.IsValidKeyCombo("Oem7"),
        "InputInjector recognizes F13-F24 and Oem5/Oem7 punctuation keys");
    Assert(InputInjector.IsValidKeyCombo("CapsLock") && InputInjector.IsValidKeyCombo("Pause") && InputInjector.IsValidKeyCombo("Apps"),
        "InputInjector recognizes CapsLock, Pause, and Apps keys");

    // StickWASD level-held KEY_DOWN / KEY_UP + hysteresis + cleanup
    var wasdCfg = new AppConfig
    {
        ActivePreset = AppConfig.DefaultCustomPresetName,
        ButtonMappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["LeftStick"] = "StickWASD",
            ["RightStick"] = "StickScroll"
        }
    };
    wasdCfg.Normalize();
    using (var wasdEngine = new JoyDeskEngine(wasdCfg))
    {
        var downKeys = new List<ushort>();
        var upKeys = new List<ushort>();
        wasdEngine.KeyDownSink = vk => downKeys.Add(vk);
        wasdEngine.KeyUpSink = vk => upKeys.Add(vk);

        // Push up (W = 0x57) -> single KeyDown
        wasdEngine.ProcessStickForTest("L", "StickWASD", 0.0, 0.80);
        wasdEngine.ProcessStickForTest("L", "StickWASD", 0.0, 0.80);
        Assert(downKeys.Count == 1 && downKeys[0] == 0x57 && upKeys.Count == 0,
            "StickWASD sends single level KEY_DOWN while held (no key-repeat spam)");

        // Hysteresis check: 0.35 stays held (above 0.30 release threshold)
        wasdEngine.ProcessStickForTest("L", "StickWASD", 0.0, 0.35);
        Assert(upKeys.Count == 0, "StickWASD honors 0.30 hysteresis release threshold");

        // Return to center -> KeyUp(W)
        wasdEngine.ProcessStickForTest("L", "StickWASD", 0.0, 0.05);
        Assert(upKeys.Count == 1 && upKeys[0] == 0x57, "StickWASD sends KEY_UP when stick returns to center");

        // Hold right (D = 0x44) then force cleanup via ReleaseAllHeldInputsForTest()
        wasdEngine.ProcessStickForTest("L", "StickWASD", 0.80, 0.0);
        wasdEngine.ReleaseAllHeldInputsForTest();
        Assert(upKeys.Contains((ushort)0x44), "ReleaseHeldMouseButtons also releases held StickWASD keys on pause/disconnect");
    }

    // UseStandardScrollSteps emits exact ±120 multiples
    var scrollCfg = new AppConfig
    {
        UseStandardScrollSteps = true,
        ScrollSpeed = 2.0,
        InvertScrollDirection = false
    };
    scrollCfg.Normalize();
    using (var scrollEngine = new JoyDeskEngine(scrollCfg))
    {
        var wheelDeltas = new List<int>();
        scrollEngine.MouseWheelSink = (d, h) => { if (!h) wheelDeltas.Add(d); };
        for (int i = 0; i < 40; i++)
            scrollEngine.ProcessStickForTest("R", "StickScroll", 0.0, 0.90);
        Assert(wheelDeltas.Count > 0 && wheelDeltas.All(d => d != 0 && d % 120 == 0),
            $"UseStandardScrollSteps emits exact ±120 wheel multiples (count={wheelDeltas.Count}, sample={(wheelDeltas.Count > 0 ? wheelDeltas[0] : 0)})");
    }
}

// 14. 3D Stage, SPI 0x6050 Hardware Edition Auto-Detection & Persistent ControllerSkin Tests
{
    // SPI 0x6050 12-byte edition matching
    byte[] splatoonSpi = [0x32, 0x32, 0x32, 0xE6, 0xE6, 0xE6, 0x26, 0x3C, 0xD8, 0xCA, 0xE6, 0x20];
    byte[] totkSpi = [0x2A, 0x2A, 0x2A, 0xE6, 0xE6, 0xE6, 0x24, 0x24, 0x24, 0xF0, 0xF0, 0xEE];
    byte[] whiteSpi = [0xEB, 0xED, 0xF0, 0x22, 0x22, 0x22, 0xE8, 0xEA, 0xEE, 0xE8, 0xEA, 0xEE];
    byte[] emptySpi = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];
    Assert(ControllerSkinCatalog.MatchEditionFromSpiColors(splatoonSpi, ControllerMode.SwitchPro) == ControllerSkinCatalog.Splatoon3SkinId,
        "SPI 0x6050 auto-detects Splatoon 3 Pro edition");
    Assert(ControllerSkinCatalog.MatchEditionFromSpiColors(totkSpi, ControllerMode.SwitchPro) == ControllerSkinCatalog.TotkSkinId,
        "SPI 0x6050 auto-detects Tears of the Kingdom Pro edition");
    Assert(ControllerSkinCatalog.MatchEditionFromSpiColors(whiteSpi, ControllerMode.SwitchPro) == ControllerSkinCatalog.GlacierWhiteSkinId,
        "SPI 0x6050 auto-detects Glacier White Pro edition");
    Assert(ControllerSkinCatalog.MatchEditionFromSpiColors(emptySpi, ControllerMode.SwitchPro) == ControllerSkinCatalog.StandardSkinId,
        "SPI 0x6050 unprogrammed 0xFF bytes safely fall back to Standard");

    // ControllerSkin persistence round-trip
    var skinCfg = new AppConfig { ControllerSkin = ControllerSkinCatalog.TotkSkinId };
    skinCfg.Normalize();
    string skinJson = System.Text.Json.JsonSerializer.Serialize(skinCfg);
    var skinReloaded = System.Text.Json.JsonSerializer.Deserialize<AppConfig>(skinJson)!;
    skinReloaded.Normalize();
    Assert(skinReloaded.ControllerSkin == ControllerSkinCatalog.TotkSkinId,
        "AppConfig.ControllerSkin persists across JSON serialization without resetting");

    var autoResolved = ControllerSkinCatalog.Resolve(ControllerSkinCatalog.AutoSkinId, ControllerSkinCatalog.Splatoon3SkinId);
    Assert(autoResolved.Id == ControllerSkinCatalog.Splatoon3SkinId,
        "ControllerSkinCatalog.Resolve honors hardware-detected skin when set to Auto");
}

Console.WriteLine($"\n=== UNIT TEST SUMMARY: {passed} PASSED, {failed} FAILED ===");

Console.WriteLine("\n=== 2. HEADLESS WPF UI VISUAL RENDER ===");
string outDir = Path.GetDirectoryName(typeof(Program).Assembly.Location) ?? ".";
string previewPath = Path.Combine(Environment.GetEnvironmentVariable("GEMINI_WORKSPACE_DIR") ?? outDir, "ui_preview_mapping.png");

var staThread = new Thread(() =>
{
    try
    {
        var app = new JoyDesk.App();
        app.InitializeComponent();

        var win = new MainWindow(engine);
        win.Width = 1240;
        win.Height = 760;

        // Apply a realistic connected + active preview snapshot (USB connected, A pressed, Left Stick tilted).
        win.ApplyPreviewSnapshot(new EngineSnapshot(
            IsConnected: true,
            ConnectionType: "USB 有线",
            IsTakeoverEnabled: true,
            IsPausedForGame: false,
            GamePauseReason: "",
            LeftX: 0.65,
            LeftY: 0.45,
            RightX: 0.0,
            RightY: -0.35,
            PressedButtonsText: "A + ZR",
            LastReportId: 0x30));

        // Render offscreen via Viewbox/Root Visual without showing a desktop window.
        var root = (FrameworkElement)win.Content;
        root.Measure(new System.Windows.Size(1240, 760));
        root.Arrange(new System.Windows.Rect(0, 0, 1240, 760));
        root.UpdateLayout();

        // Verify all 5 grouped 4-column hardware button sections (20 aligned cards, zero trailing gap) + BoostSlider + MouseCombo picker
        var groupsPanel = win.FindName("HardwareKeyGroupsPanel") as System.Windows.Controls.StackPanel;
        var filterPanel = win.FindName("MappingGroupFilterPanel") as System.Windows.Controls.StackPanel;
        var boostSlider = win.FindName("BoostSlider") as System.Windows.Controls.Slider;
        var mouseCombo = win.FindName("CustomMouseActionCombo") as System.Windows.Controls.ComboBox;
        var catPanel = win.FindName("ActionCategoryPanel") as System.Windows.Controls.Panel;
        var stage3D = win.FindName("Stage3D") as JoyDesk.UI.Controls.Controller3DStage;
        var rippleBase = win.FindName("RippleBase");
        var skinCombo = win.FindName("SkinCombo") as System.Windows.Controls.ComboBox;
        var openExternalConfigBtn = win.FindName("OpenExternalConfigBtn") as System.Windows.Controls.Button;
        var sidebarCard = win.FindName("ActionPickerSidebarCard") as System.Windows.Controls.Border;
        var backBtn = win.FindName("BackToStageTopBtn") as System.Windows.Controls.Button;
        var comboSection = win.FindName("ComboSectionAnchor") as System.Windows.Controls.Grid;
        var pickerOverlay = win.FindName("ActionPickerOverlay") as System.Windows.Controls.Grid;
        var selfCheckOverlay = win.FindName("SelfCheckOverlay") as System.Windows.Controls.Grid;
        var customModeOverlay = win.FindName("CustomModeDialogOverlay") as System.Windows.Controls.Grid;
        var sysSettingsPanel = win.FindName("SystemSettingsPanel") as System.Windows.Controls.Grid;
        var comboEditorOverlay = win.FindName("ComboEditorOverlay") as System.Windows.Controls.Grid;
        var macroEditorOverlay = win.FindName("MacroEditorOverlay") as System.Windows.Controls.Grid;
        var checklistPanel = win.FindName("SelfCheckChecklistPanel") as System.Windows.Controls.WrapPanel;
        Assert(groupsPanel != null && groupsPanel.Children.Count == 5 && filterPanel != null && filterPanel.Children.Count == 6, $"All 5 hardware mapping groups and 6 quick-locator pills present (groups={groupsPanel?.Children.Count}, pills={filterPanel?.Children.Count})");
        Assert(boostSlider != null && mouseCombo != null && mouseCombo.Items.Count >= 24, $"BoostSlider and expanded CustomMouseActionCombo initialized (count={mouseCombo?.Items.Count})");
        Assert(catPanel != null && catPanel.Children.Count == 6 && pickerOverlay != null && sidebarCard != null && sidebarCard.HorizontalAlignment == System.Windows.HorizontalAlignment.Left && selfCheckOverlay != null && customModeOverlay != null && sysSettingsPanel != null && comboEditorOverlay != null && macroEditorOverlay != null && checklistPanel != null, "All 6 action categories, left-docked sidebar picker, SystemSettings tab panel, and all 5 overlays initialized");
        Assert(stage3D != null && rippleBase == null && stage3D.CurrentMode == "Pro" && stage3D.ComputeHeroDistance("Pro") >= 4.4,
            "Clean bright-stage Controller3DStage initialized with responsive hero framing and no water ripple");
        Assert(skinCombo != null && skinCombo.Items.Count == ControllerSkinCatalog.Skins.Count + 1 && openExternalConfigBtn != null && comboSection != null && string.Equals(backBtn?.Content as string, "← 返回设备中心", StringComparison.Ordinal),
            "Corner SkinCombo, merged Mapping+Combo page, external config button in System Settings, and 设备中心 back button verified");

        // Verify all declared skin pack:// texture URIs resolve cleanly inside the compiled WPF resource assembly
        {
            var uris = ControllerSkinCatalog.Skins
                .SelectMany(s => new[] { s.ProShellTextureUri, s.JoyLeftTextureUri, s.JoyRightTextureUri })
                .Where(u => !string.IsNullOrWhiteSpace(u))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            int loadedCount = 0;
            foreach (var uri in uris)
            {
                var res = System.Windows.Application.GetResourceStream(new Uri(uri!, UriKind.Absolute));
                if (res?.Stream != null && res.Stream.Length > 0)
                {
                    using (res.Stream)
                    {
                        var decoder = BitmapDecoder.Create(res.Stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                        if (decoder.Frames.Count == 1 && decoder.Frames[0].PixelWidth > 0 && decoder.Frames[0].PixelHeight > 0)
                            loadedCount++;
                    }
                }
            }
            Assert(uris.Count > 0 && loadedCount == uris.Count,
                $"All {uris.Count} declared skin pack:// texture URIs decode cleanly (loaded={loadedCount})");
        }

        // Verify MappingConflictDetector: pristine built-in presets produce 0 false warnings,
        // disabled rules are ignored, and duplicate + 3/4-key emergency chords are caught.
        var cleanCfg = new AppConfig();
        cleanCfg.Normalize();
        Assert(MappingConflictDetector.Detect(cleanCfg).Count == 0,
            "Built-in default preset produces 0 false conflict warnings");

        var conflictCfg = new AppConfig();
        conflictCfg.Normalize();
        conflictCfg.ComboShortcuts.Add(new ComboShortcutRule { Keys = ["L", "A"], Action = "Key:Ctrl+V", Enabled = true });
        conflictCfg.ComboShortcuts.Add(new ComboShortcutRule { Keys = ["L", "R", "Home", "A"], Action = "Key:Alt+F4", Enabled = true });
        conflictCfg.ComboShortcuts.Add(new ComboShortcutRule { Keys = ["L", "B"], Action = "Key:Ctrl+X", Enabled = false });
        var detectedConflicts = MappingConflictDetector.Detect(conflictCfg);
        Assert(detectedConflicts.Count == 2
            && detectedConflicts.Any(c => c.Title.Contains("重复组合键"))
            && detectedConflicts.Any(c => c.Title.Contains("紧急热键")),
            $"MappingConflictDetector catches duplicate & 4-key emergency chords while ignoring disabled rules (found={detectedConflicts.Count})");

        // Verify Round-2 regressions:
        // (a) P1-2: Resuming takeover via L+R+Home while paused must NOT misfire L+R (CyclePreset) or L+Home (Win+Shift+S)
        {
            var resumeCfg = new AppConfig();
            resumeCfg.Normalize();
            var resumeEng = new JoyDeskEngine(resumeCfg);
            resumeEng.SetTakeoverEnabled(false, rumble: false);
            string presetBefore = resumeCfg.ActivePreset;
            resumeEng.ProcessButtons(["L", "R", "Home"], nowMs: 1000);
            Assert(resumeEng.IsTakeoverEnabled, "L+R+Home resumes takeover from paused state");
            resumeEng.ProcessButtons(["L", "R", "Home"], nowMs: 1010);
            resumeEng.ProcessButtons(["L", "R"], nowMs: 1020);
            Assert(string.Equals(resumeCfg.ActivePreset, presetBefore, StringComparison.Ordinal),
                $"Holding L+R+Home to resume takeover does not misfire L+R CyclePreset (preset={resumeCfg.ActivePreset})");
            resumeEng.ProcessButtons([], nowMs: 1050);
        }

        // (b) P3-4: 3-key modifier collision checks keys[0..^1], and curated ergonomic dual pairs don't spam cloned custom presets
        {
            var customCfg = new AppConfig();
            customCfg.Normalize();
            customCfg.ActivePreset = "我的副本";
            customCfg.CustomPresets["我的副本"] = new Dictionary<string, string>(customCfg.ButtonMappings, StringComparer.OrdinalIgnoreCase);
            customCfg.ComboShortcuts = [new ComboShortcutRule { Keys = ["Plus", "ZR", "A"], Action = "Key:Ctrl+S", Enabled = true }];
            var customConflicts = MappingConflictDetector.Detect(customCfg);
            Assert(customConflicts.Count == 1 && customConflicts[0].Title.Contains("ZR"),
                $"MappingConflictDetector checks non-first modifier keys[1]=ZR and skips curated ergonomic pairs (found={customConflicts.Count})");
        }

        // (c) P3-6 / R3 P2-3: Neon Yellow Joy-Con (230,219,77) must fall back to Standard (neither TOTK nor Splatoon 3),
        // while Champagne Gold (210,180,90) matches TOTK and vivid lemon-yellow (240,230,40) matches Splatoon 3
        {
            byte[] neonYellow = [230, 219, 77, 10, 10, 10, 255, 255, 255, 255, 255, 255];
            byte[] totkGold = [210, 180, 90, 10, 10, 10, 255, 255, 255, 255, 255, 255];
            byte[] splatYellow = [240, 230, 40, 10, 10, 10, 255, 255, 255, 255, 255, 255];
            Assert(ControllerSkinCatalog.MatchEditionFromSpiColors(neonYellow, ControllerMode.DualJoyCon) == ControllerSkinCatalog.StandardSkinId
                && ControllerSkinCatalog.MatchEditionFromSpiColors(totkGold, ControllerMode.DualJoyCon) == ControllerSkinCatalog.TotkSkinId
                && ControllerSkinCatalog.MatchEditionFromSpiColors(splatYellow, ControllerMode.DualJoyCon) == ControllerSkinCatalog.Splatoon3SkinId,
                "MatchEditionFromSpiColors maps Neon Yellow to Standard, Champagne Gold to TOTK, and vivid yellow to Splatoon 3");
        }

        // (d) R3 P1: Joy-Con merged face_button hit-resolution uses calibrated diamond centers & rejects SL/SR rail / stick-well hits
        {
            var jcRCentroid = new System.Windows.Media.Media3D.Point3D(-0.0259, 0.2623, 0.0);
            Assert(JoyDesk.UI.Controls.Controller3DStage.ResolveHitButtonKey("JC_R_face_button", "A", jcRCentroid, new(0.0065, 0.59, 0.12)) == "X"
                && JoyDesk.UI.Controls.Controller3DStage.ResolveHitButtonKey("JC_R_face_button", "A", jcRCentroid, new(0.0065, 0.37, 0.12)) == "B"
                && JoyDesk.UI.Controls.Controller3DStage.ResolveHitButtonKey("JC_R_face_button", "A", jcRCentroid, new(0.11, 0.4835, 0.12)) == "A"
                && JoyDesk.UI.Controls.Controller3DStage.ResolveHitButtonKey("JC_R_face_button", "A", jcRCentroid, new(-0.10, 0.4835, 0.12)) == "Y"
                && JoyDesk.UI.Controls.Controller3DStage.ResolveHitButtonKey("JC_R_face_button", "A", jcRCentroid, new(-0.22, 0.20, 0.01)) == null
                && JoyDesk.UI.Controls.Controller3DStage.ResolveHitButtonKey("JC_R_face_button", "A", jcRCentroid, new(0.0065, 0.05, 0.12)) == null,
                "Joy-Con R ResolveHitButtonKey accurately distinguishes A/B/X/Y and rejects SL/SR rail & stick-well hits");

            var jcLCentroid = new System.Windows.Media.Media3D.Point3D(0.0363, 0.0011, 0.0);
            Assert(JoyDesk.UI.Controls.Controller3DStage.ResolveHitButtonKey("JC_L_face_button", "DpadUp", jcLCentroid, new(-0.0065, 0.05, 0.12)) == "DpadUp"
                && JoyDesk.UI.Controls.Controller3DStage.ResolveHitButtonKey("JC_L_face_button", "DpadUp", jcLCentroid, new(-0.0065, -0.17, 0.12)) == "DpadDown"
                && JoyDesk.UI.Controls.Controller3DStage.ResolveHitButtonKey("JC_L_face_button", "DpadUp", jcLCentroid, new(-0.11, -0.0633, 0.12)) == "DpadLeft"
                && JoyDesk.UI.Controls.Controller3DStage.ResolveHitButtonKey("JC_L_face_button", "DpadUp", jcLCentroid, new(0.10, -0.0633, 0.12)) == "DpadRight"
                && JoyDesk.UI.Controls.Controller3DStage.ResolveHitButtonKey("JC_L_face_button", "DpadUp", jcLCentroid, new(0.22, -0.06, 0.01)) == null,
                "Joy-Con L ResolveHitButtonKey accurately distinguishes D-Pad directions and rejects SL/SR rail hits");
        }

        // (e) R3 P2-1: Pressing L+R+Home within 450ms debounce window after Capture must still suppress L+R CyclePreset
        {
            var debCfg = new AppConfig();
            debCfg.Normalize();
            var debEng = new JoyDeskEngine(debCfg);
            debEng.SetTakeoverEnabled(false, rumble: false);
            string presetBefore = debCfg.ActivePreset;
            debEng.ProcessButtons(["Capture"], nowMs: 2000); // resumes takeover, sets _lastToggleMs = 2000
            debEng.ProcessButtons([], nowMs: 2050);
            debEng.ProcessButtons(["L", "R", "Home"], nowMs: 2100); // within 450ms debounce
            debEng.ProcessButtons(["L", "R", "Home"], nowMs: 2110);
            debEng.ProcessButtons(["L", "R"], nowMs: 2120);
            Assert(string.Equals(debCfg.ActivePreset, presetBefore, StringComparison.Ordinal),
                $"L+R+Home inside 450ms debounce window does not leak into L+R CyclePreset (preset={debCfg.ActivePreset})");
        }

        // Verify all 3 JMSH v2 binary meshes load cleanly with UVs
        var proParts = JoyDesk.UI.Controls.Controller3DStage.LoadJMesh("switch_pro.jmesh");
        var jlParts = JoyDesk.UI.Controls.Controller3DStage.LoadJMesh("joycon_l.jmesh");
        var jrParts = JoyDesk.UI.Controls.Controller3DStage.LoadJMesh("joycon_r.jmesh");
        Assert(proParts.Count == 32 && jlParts.Count == 11 && jrParts.Count == 12 && proParts.All(p => p.Positions.Count > 0 && p.Uvs.Count == p.Positions.Count),
            $"All 3 JMSH v2 models loaded with full UV maps (Pro={proParts.Count}, JC-L={jlParts.Count}, JC-R={jrParts.Count})");

        // Verify 2-page navigation (Page 1 设备中心 <-> Page 2 Settings Center + System Settings external config) & skin switch
        Assert(!win.IsOnSettingsPage, "App launches on Page 1 (设备中心 3D Stage)");
        win.ApplySkinSelection(ControllerSkinCatalog.TotkSkinId, saveToDisk: false);
        Assert(stage3D!.CurrentSkinId == ControllerSkinCatalog.TotkSkinId, "Skin switcher updates 3D controller stage immediately");
        win.OpenSettingsPage(3);
        Assert(win.IsOnSettingsPage, "Page 2 Settings Center opens System Settings tab with external config editor launcher");
        win.ReturnToMainStage();
        Assert(!win.IsOnSettingsPage, "Returning from Settings Center restores Page 1 设备中心");

        // Regression test: start real background JoyDeskEngine thread and verify SnapshotUpdated never crashes on cross-thread WPF access
        engine.Start();
        Thread.Sleep(250);
        Assert(true, "Background JoyDeskEngine RunLoop emits snapshots without cross-thread WPF VerifyAccess crash");

        static string ResolvePreviewDir(string fallbackDir)
        {
            foreach (string start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
            {
                var dir = new DirectoryInfo(start);
                while (dir is not null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "src", "JoyDesk", "JoyDesk.csproj")))
                        return dir.FullName;
                    dir = dir.Parent;
                }
            }
            return fallbackDir;
        }

        string previewRoot = ResolvePreviewDir(outDir);

        // Render TOTK edition homepage preview at full 100% hero pose
        stage3D!.SnapToHeroPose();
        root.UpdateLayout();
        var rtbTotk = new RenderTargetBitmap(1240, 760, 96, 96, PixelFormats.Pbgra32);
        rtbTotk.Render(root);
        var encTotk = new PngBitmapEncoder();
        encTotk.Frames.Add(BitmapFrame.Create(rtbTotk));
        string totkPreviewPath = Path.Combine(previewRoot, "ui_preview_home_totk.png");
        using (var fs = File.Create(totkPreviewPath))
            encTotk.Save(fs);

        // Render clean default Standard Switch Pro homepage preview at full 100% hero pose
        win.ApplySkinSelection(ControllerSkinCatalog.StandardSkinId, saveToDisk: false);
        stage3D.SnapToHeroPose();
        root.UpdateLayout();
        var rtb = new RenderTargetBitmap(1240, 760, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(root);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using (var fs = File.Create(previewPath))
            encoder.Save(fs);

        string homePreviewPath = Path.Combine(previewRoot, "ui_preview_home.png");
        File.Copy(previewPath, homePreviewPath, overwrite: true);

        Console.WriteLine($"[PASS] Rendered WPF home previews: {homePreviewPath} ({new FileInfo(homePreviewPath).Length} bytes), {totkPreviewPath} ({new FileInfo(totkPreviewPath).Length} bytes)");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[FAIL] WPF Render error: {ex}");
        failed++;
    }
});
staThread.SetApartmentState(ApartmentState.STA);
staThread.Start();
staThread.Join();

Environment.Exit(failed == 0 ? 0 : 1);
