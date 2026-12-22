using System.IO;
using System.Text;

namespace JoyDesk.Core;

public enum DiagStatus
{
    Pending,
    Passed,
    Failed
}

public sealed class DiagItemState
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public DiagStatus Status { get; set; } = DiagStatus.Pending;
    public string Detail { get; set; } = "等待测试";
}

/// <summary>
/// Built-in phone-style hardware diagnostics & real-time event logger for JoyDesk.
/// Tracks live controller connection, 4-way stick throw + recenter, right stick,
/// button coverage, takeover toggle, HD rumble confirmation, and packet cadence.
/// </summary>
public sealed class HardwareDiagnostics
{
    private static readonly HashSet<string> EmptyButtons = new(StringComparer.OrdinalIgnoreCase);

    private readonly List<string> _logs = new();
    private readonly HashSet<string> _testedButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _prevPressed = new(StringComparer.OrdinalIgnoreCase);

    private bool _lUp, _lDown, _lLeft, _lRight;
    private bool _rMoved;
    private bool? _initialTakeoverState;
    private int _connectedPacketCount;
    private long _rateWindowStartMs;
    private int _rateWindowPackets;
    private double _lastHz;

    public bool HasChanges { get; private set; } = true;

    public DiagItemState Connection { get; } = new() { Id = "Connection", Title = "1. 手柄连接与协议握手", Detail = "请通过 USB 或蓝牙连接 Switch 手柄" };
    public DiagItemState LeftStick { get; } = new() { Id = "LeftStick", Title = "2. 左摇杆全向行程与回中", Detail = "请将左摇杆推向 ↑ ↓ ← → 并自然松手回中" };
    public DiagItemState RightStick { get; } = new() { Id = "RightStick", Title = "3. 右摇杆滚轮行程检测", Detail = "请上下或左右推动右摇杆（单只 Joy-Con 可点通过）" };
    public DiagItemState Buttons { get; } = new() { Id = "Buttons", Title = "4. 实体按键触发覆盖", Detail = "请依次按下任意实体按键（已触发 0 / 18 键）" };
    public DiagItemState TakeoverToggle { get; } = new() { Id = "TakeoverToggle", Title = "5. 桌面接管开关响应", Detail = "按截图键 / L+R+Home 或顶部按钮切换一次接管" };
    public DiagItemState Rumble { get; } = new() { Id = "Rumble", Title = "6. HD 震动马达反馈", Detail = "点击「发震动」后确认手柄是否有清晰震感" };
    public DiagItemState PollingRate { get; } = new() { Id = "PollingRate", Title = "7. 实时通信稳定性监控", Detail = "等待接收稳定实时数据包..." };

    public IReadOnlyList<DiagItemState> AllItems => [Connection, LeftStick, RightStick, Buttons, TakeoverToggle, Rumble, PollingRate];

    public int PassedCount => AllItems.Count(i => i.Status == DiagStatus.Passed);
    public int FailedCount => AllItems.Count(i => i.Status == DiagStatus.Failed);
    public int TotalCount => AllItems.Count;

    public HardwareDiagnostics()
    {
        AddLog("INFO", "硬件自检模块已就绪，连接手柄并按提示操作即可自动判定通过。");
    }

    public void ResetAll()
    {
        _testedButtons.Clear();
        _prevPressed.Clear();
        _lUp = _lDown = _lLeft = _lRight = false;
        _rMoved = false;
        _initialTakeoverState = null;
        _connectedPacketCount = 0;
        _rateWindowStartMs = 0;
        _rateWindowPackets = 0;
        _lastHz = 0;

        Connection.Status = DiagStatus.Pending;
        Connection.Detail = "请通过 USB 或蓝牙连接 Switch 手柄";

        LeftStick.Status = DiagStatus.Pending;
        LeftStick.Detail = "请将左摇杆推向 ↑ ↓ ← → 并自然松手回中";

        RightStick.Status = DiagStatus.Pending;
        RightStick.Detail = "请上下或左右推动右摇杆（单只 Joy-Con 可点通过）";

        Buttons.Status = DiagStatus.Pending;
        Buttons.Detail = "请依次按下任意实体按键（已触发 0 / 18 键）";

        TakeoverToggle.Status = DiagStatus.Pending;
        TakeoverToggle.Detail = "按截图键 / L+R+Home 或顶部按钮切换一次接管";

        Rumble.Status = DiagStatus.Pending;
        Rumble.Detail = "点击「发震动」后确认手柄是否有清晰震感";

        PollingRate.Status = DiagStatus.Pending;
        PollingRate.Detail = "等待接收稳定实时数据包...";

        AddLog("INFO", "已重置全部 7 项硬件自检状态，开始新一轮检测。");
        HasChanges = true;
    }

    public void ProcessSnapshot(EngineSnapshot snap)
    {
        long nowMs = Environment.TickCount64;

        // 1. Connection check
        if (snap.IsConnected && Connection.Status != DiagStatus.Passed)
        {
            string modeLabel = snap.Mode switch
            {
                ControllerMode.DualJoyCon => "双持 Joy-Con",
                ControllerMode.SingleJoyConL => "单只 Joy-Con (L)",
                ControllerMode.SingleJoyConR => "单只 Joy-Con (R)",
                _ => "Switch Pro"
            };
            string bat = snap.BatteryPercent >= 0 ? $" · 电量 {snap.BatteryPercent}%" : "";
            string btInfo = snap.IsBluetooth
                ? (!string.IsNullOrEmpty(snap.BluetoothMac) ? $" · MAC {snap.BluetoothMac}" : "") + (snap.PacketIntervalMs > 0 ? $" · {snap.PacketIntervalMs:0}ms" : "")
                : (snap.PacketIntervalMs > 0 ? $" · USB {snap.PacketIntervalMs:0}ms" : "");
            Connection.Status = DiagStatus.Passed;
            Connection.Detail = $"已识别 {modeLabel} ({snap.ConnectionType}){bat}{btInfo}";
            AddLog("PASS", $"[连接握手] {Connection.Detail}");
            HasChanges = true;
        }

        // 5. Takeover toggle check (works even without controller connected)
        if (_initialTakeoverState is null)
        {
            _initialTakeoverState = snap.IsTakeoverEnabled;
        }
        else if (TakeoverToggle.Status == DiagStatus.Pending && snap.IsTakeoverEnabled != _initialTakeoverState.Value)
        {
            TakeoverToggle.Status = DiagStatus.Passed;
            TakeoverToggle.Detail = snap.IsTakeoverEnabled ? "已响应切换（当前：桌面接管中）" : "已响应切换（当前：已暂停接管）";
            AddLog("PASS", $"[接管开关] {TakeoverToggle.Detail}");
            HasChanges = true;
        }

        if (!snap.IsConnected) return;

        // 2. Left stick (or active single Joy-Con stick) 4-way full throw + return to center
        double lx = snap.Mode == ControllerMode.SingleJoyConR ? snap.RightX : snap.LeftX;
        double ly = snap.Mode == ControllerMode.SingleJoyConR ? snap.RightY : snap.LeftY;
        if (LeftStick.Status == DiagStatus.Pending)
        {
            bool dirChanged = false;
            if (!_lUp && ly > 0.72) { _lUp = true; dirChanged = true; }
            if (!_lDown && ly < -0.72) { _lDown = true; dirChanged = true; }
            if (!_lLeft && lx < -0.72) { _lLeft = true; dirChanged = true; }
            if (!_lRight && lx > 0.72) { _lRight = true; dirChanged = true; }

            bool allDirs = _lUp && _lDown && _lLeft && _lRight;
            if (allDirs && Math.Abs(lx) < 0.14 && Math.Abs(ly) < 0.14)
            {
                LeftStick.Status = DiagStatus.Passed;
                LeftStick.Detail = "↑ ↓ ← → 全向行程与自然回中均正常";
                AddLog("PASS", "[左摇杆] 全向极限行程与回中检测通过");
                HasChanges = true;
            }
            else if (dirChanged)
            {
                string marks = $"{(_lUp ? "↑✓" : "↑·")} {(_lDown ? "↓✓" : "↓·")} {(_lLeft ? "←✓" : "←·")} {(_lRight ? "→✓" : "→·")}";
                LeftStick.Detail = allDirs ? $"方向已齐 ({marks})，请松手回中" : $"方向进度：{marks}";
                HasChanges = true;
            }
        }

        // 3. Right stick throw check
        if (RightStick.Status == DiagStatus.Pending)
        {
            if (snap.Mode is ControllerMode.SingleJoyConL or ControllerMode.SingleJoyConR)
            {
                RightStick.Detail = "当前为单只 Joy-Con（无独立右摇杆），可直接点击通过";
            }
            else if (!_rMoved && (Math.Abs(snap.RightX) > 0.65 || Math.Abs(snap.RightY) > 0.65))
            {
                _rMoved = true;
                RightStick.Status = DiagStatus.Passed;
                RightStick.Detail = $"右摇杆响应正常 (X:{snap.RightX:+0.00;-0.00}, Y:{snap.RightY:+0.00;-0.00})";
                AddLog("PASS", $"[右摇杆] {RightStick.Detail}");
                HasChanges = true;
            }
        }

        // 4. Physical buttons coverage & live press log
        var currentButtons = snap.PressedButtonsText == "无"
            ? EmptyButtons
            : snap.PressedButtonsText.Split(" + ", StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var btn in currentButtons)
        {
            if (!_prevPressed.Contains(btn))
            {
                AddLog("BTN", $"按下实体键：{btn}");
                if (_testedButtons.Add(btn))
                {
                    int count = _testedButtons.Count;
                    if (Buttons.Status == DiagStatus.Pending && count >= 6)
                    {
                        Buttons.Status = DiagStatus.Passed;
                        Buttons.Detail = $"已验证 {count} / 18 键（达标通过，可继续按满 18 键）";
                        AddLog("PASS", $"[实体按键] 已连续触发 {count} 个不同按键，检测通过");
                    }
                    else if (Buttons.Status == DiagStatus.Passed)
                    {
                        Buttons.Detail = count >= 18
                            ? "全部 18 个实体按键均已验证通过！"
                            : $"已验证 {count} / 18 键（{string.Join(" ", _testedButtons.TakeLast(5))}）";
                    }
                    else if (Buttons.Status == DiagStatus.Pending)
                    {
                        Buttons.Detail = $"已触发 {count} / 6 个按键（{string.Join(" ", _testedButtons)}）";
                    }
                    HasChanges = true;
                }
            }
        }
        _prevPressed.Clear();
        foreach (var b in currentButtons) _prevPressed.Add(b);

        // 7. Live packet cadence & stability check
        _connectedPacketCount++;
        if (_rateWindowStartMs == 0) _rateWindowStartMs = nowMs;
        _rateWindowPackets++;
        long elapsed = nowMs - _rateWindowStartMs;
        if (elapsed >= 1000)
        {
            _lastHz = _rateWindowPackets * 1000.0 / elapsed;
            _rateWindowStartMs = nowMs;
            _rateWindowPackets = 0;

            string hwHzText = snap.PacketIntervalMs > 0.5
                ? $"实测硬件 {1000.0 / snap.PacketIntervalMs:0} Hz"
                : "硬件实时流";
            if (PollingRate.Status == DiagStatus.Pending && _connectedPacketCount >= 12)
            {
                PollingRate.Status = DiagStatus.Passed;
                PollingRate.Detail = $"实时数据流稳定（UI 遥测 {_lastHz:0} Hz / {hwHzText}）";
                AddLog("PASS", $"[通信监控] {PollingRate.Detail}");
                HasChanges = true;
            }
            else if (PollingRate.Status == DiagStatus.Passed)
            {
                PollingRate.Detail = $"实时数据流稳定（UI 遥测 {_lastHz:0} Hz / {hwHzText}）";
                HasChanges = true;
            }
        }
    }

    public void MarkStatus(string id, DiagStatus status, string detail)
    {
        var item = AllItems.FirstOrDefault(i => i.Id == id);
        if (item is null) return;
        item.Status = status;
        item.Detail = detail;
        AddLog(status == DiagStatus.Passed ? "PASS" : status == DiagStatus.Failed ? "FAIL" : "INFO", $"[{item.Title}] {detail}");
        HasChanges = true;
    }

    private int _logSeq;
    private int _logClearGeneration;

    public int LogSeq => _logSeq;
    public int LogCount => _logs.Count;

    public void AddLog(string level, string message)
    {
        string line = $"[{DateTime.Now:HH:mm:ss.fff}] [{level}] {message}";
        _logs.Add(line);
        _logSeq++;
        if (_logs.Count > 250) _logs.RemoveAt(0);
        HasChanges = true;
    }

    public void ClearLogs()
    {
        _logs.Clear();
        _logClearGeneration++;
        AddLog("INFO", "日志已清空。");
    }

    public string GetLogsText() => string.Join(Environment.NewLine, _logs);

    public string? GetIncrementalLogs(ref int cursorSeq, ref int cursorGen, out bool fullReset)
    {
        if (cursorGen != _logClearGeneration || cursorSeq <= 0 || cursorSeq > _logSeq || (_logSeq - cursorSeq) >= _logs.Count)
        {
            fullReset = true;
            cursorGen = _logClearGeneration;
            cursorSeq = _logSeq;
            return GetLogsText();
        }

        int delta = _logSeq - cursorSeq;
        if (delta == 0)
        {
            fullReset = false;
            return null;
        }

        fullReset = false;
        cursorSeq = _logSeq;
        int startIndex = Math.Max(0, _logs.Count - delta);
        return string.Join(Environment.NewLine, _logs.Skip(startIndex));
    }

    public void AcknowledgeChanges() => HasChanges = false;

    public string ExportReportToFile()
    {
        string logDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "JoyDesk", "logs");
        Directory.CreateDirectory(logDir);

        string filePath = Path.Combine(logDir, $"joydesk-diag-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        var sb = new StringBuilder();
        sb.AppendLine("========================================");
        sb.AppendLine("JoyDesk 硬件自检与诊断报告");
        sb.AppendLine($"生成时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"总体结果：通过 {PassedCount} / {TotalCount} 项，失败 {FailedCount} 项");
        sb.AppendLine("========================================");
        sb.AppendLine();
        foreach (var item in AllItems)
        {
            string tag = item.Status switch
            {
                DiagStatus.Passed => "[PASS]",
                DiagStatus.Failed => "[FAIL]",
                _ => "[待测]"
            };
            sb.AppendLine($"{tag} {item.Title} — {item.Detail}");
        }
        sb.AppendLine();
        sb.AppendLine("--- 实时诊断日志 ---");
        sb.AppendLine(GetLogsText());

        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        AddLog("INFO", $"已导出诊断报告：{Path.GetFileName(filePath)}");
        return filePath;
    }
}
