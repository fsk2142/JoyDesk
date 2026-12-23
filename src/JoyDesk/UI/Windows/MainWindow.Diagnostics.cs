using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using JoyDesk.Core;
using JoyDesk.UI.Helpers;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;

namespace JoyDesk;

/// <summary>
/// Full-coverage guided hardware self-check wizard (grouped by hardware cluster):
/// - Completely isolates OS input during self-check via JoyDeskEngine.SetSelfCheckMode(true)
///   so pressing any button or moving sticks never triggers shortcuts or switches windows.
/// - 8 concise grouped stages (max 4–5 items each): Connection (1), Left Stick + L3 (5),
///   Right Stick + R3 (5), Face ABXY (4), D-Pad (4), Shoulders & Triggers (4), System Keys (4),
///   and HD Rumble (1) = 28 checkpoints (15 on Single Joy-Con L/R).
/// - Provides dual visual + quiet HD rumble pulse feedback on every passed item.
/// </summary>
public partial class MainWindow
{
    private const int TotalSelfCheckStages = 8;
    private sealed record SelfCheckResult(string Title, string Status, string Detail, bool Passed);

    private static readonly (string Id, string Label)[] LeftStickCheckItems =
    [
        ("Up", "↑ 上"), ("Down", "↓ 下"), ("Left", "← 左"), ("Right", "→ 右"), ("LStick", "L3 按压")
    ];

    private static readonly (string Id, string Label)[] RightStickCheckItems =
    [
        ("Up", "↑ 上"), ("Down", "↓ 下"), ("Left", "← 左"), ("Right", "→ 右"), ("RStick", "R3 按压")
    ];

    private static readonly (string Key, string Label)[] FaceAbxyButtons =
    [
        ("A", "A"), ("B", "B"), ("X", "X"), ("Y", "Y")
    ];

    private static readonly (string Key, string Label)[] DpadCheckButtons =
    [
        ("DpadUp", "↑ 方向上"), ("DpadDown", "↓ 方向下"), ("DpadLeft", "← 方向左"), ("DpadRight", "→ 方向右")
    ];

    private static readonly (string Key, string Label)[] TopCheckButtons =
    [
        ("L", "L 肩键"), ("ZL", "ZL 扳机"), ("R", "R 肩键"), ("ZR", "ZR 扳机")
    ];

    private static readonly (string Key, string Label)[] SystemCheckButtons =
    [
        ("Minus", "− 减号"), ("Plus", "+ 加号"), ("Capture", "截图"), ("Home", "Home")
    ];

    private static readonly (string Key, string Label)[] SingleLeftTopButtons = [("L", "L 肩键"), ("ZL", "ZL 扳机")];
    private static readonly (string Key, string Label)[] SingleRightTopButtons = [("R", "R 肩键"), ("ZR", "ZR 扳机")];
    private static readonly (string Key, string Label)[] SingleLeftSystemButtons = [("Minus", "− 减号"), ("Capture", "截图")];
    private static readonly (string Key, string Label)[] SingleRightSystemButtons = [("Plus", "+ 加号"), ("Home", "Home")];

    private static readonly WpfBrush PillIdleBg = FreezeCheckBrush(0xF8, 0xFA, 0xFC);
    private static readonly WpfBrush PillIdleBorder = FreezeCheckBrush(0xE2, 0xE8, 0xF0);
    private static readonly WpfBrush CardHoverBorder = FreezeCheckBrush(0xCB, 0xD5, 0xE1);
    private static readonly WpfBrush PillPassBg = FreezeCheckBrush(0xEC, 0xFD, 0xF5);
    private static readonly WpfBrush PillPassBorder = FreezeCheckBrush(0x16, 0xA3, 0x4A);

    private static SolidColorBrush FreezeCheckBrush(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(WpfColor.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    private static readonly HashSet<string> EmptyPressedSet = new(StringComparer.OrdinalIgnoreCase);

    private int _totalSelfCheckPoints = 28; // Dynamically adjusted for Single Joy-Con L/R
    private ControllerMode _selfCheckHardwareMode = ControllerMode.SwitchPro;
    private bool _selfCheckActive;
    private int _selfCheckStep; // 0..7 = interactive grouped stages, 8 = final report
    private bool _stepRumbleSent;
    private bool _rumbleWaitRelease;
    private long _selfCheckAdvanceLockMs;
    private EngineSnapshot? _latestDiagSnap;
    private readonly List<SelfCheckResult> _selfCheckResults = new();
    private readonly HashSet<string> _stageCompletedItems = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (Border Pill, TextBlock Text)> _checklistPills = new(StringComparer.OrdinalIgnoreCase);
    private int _passedCheckpointsTotal;
    private bool _diagInlineDirty = true;
    private string _lastDiagSummaryKey = "";

    private (string Key, string Label)[] ActiveTopCheckButtons => _selfCheckHardwareMode switch
    {
        ControllerMode.SingleJoyConL => SingleLeftTopButtons,
        ControllerMode.SingleJoyConR => SingleRightTopButtons,
        _ => TopCheckButtons
    };

    private (string Key, string Label)[] ActiveSystemCheckButtons => _selfCheckHardwareMode switch
    {
        ControllerMode.SingleJoyConL => SingleLeftSystemButtons,
        ControllerMode.SingleJoyConR => SingleRightSystemButtons,
        _ => SystemCheckButtons
    };

    private void ConfigureSelfCheckTargets(ControllerMode mode)
    {
        if (_selfCheckHardwareMode != mode)
            _diagInlineDirty = true;
        _selfCheckHardwareMode = mode;
        int stickPts = mode is ControllerMode.SingleJoyConL or ControllerMode.SingleJoyConR ? 5 : 10;
        int facePts = mode == ControllerMode.SingleJoyConL ? 0 : FaceAbxyButtons.Length;
        int dpadPts = mode == ControllerMode.SingleJoyConR ? 0 : DpadCheckButtons.Length;
        _totalSelfCheckPoints = 1 + stickPts + facePts + dpadPts + ActiveTopCheckButtons.Length + ActiveSystemCheckButtons.Length + 1;
    }

    private void BuildDiagnosticsRows()
    {
        _diagInlineDirty = true;
        RefreshDiagnosticsUi();
        RefreshRuntimeLogsUi(force: true);
    }

    private void RefreshDiagnosticsUi()
    {
        string summaryTitle;
        string summarySubtitle;
        Visibility exportVis = Visibility.Collapsed;

        if (_selfCheckResults.Count > 0)
        {
            int passStages = _selfCheckResults.Count(r => r.Passed);
            summaryTitle = $"最近一次硬件自检：{_passedCheckpointsTotal} / {_totalSelfCheckPoints} 项通过（{passStages} / {_selfCheckResults.Count} 阶段）";
            summarySubtitle = _passedCheckpointsTotal >= _totalSelfCheckPoints
                ? $"全部 {_totalSelfCheckPoints} 项检测（连接、摇杆与按压、实体按键与 HD 震动）均已通过。"
                : "部分项目已跳过或未完成，可随时重新运行一键分组自检。";
            exportVis = Visibility.Visible;
        }
        else if (_latestDiagSnap is { IsConnected: true } s)
        {
            string link = s.IsBluetooth ? $"蓝牙 {s.PacketIntervalMs:0}ms" : $"USB {s.PacketIntervalMs:0}ms";
            string batt = s.BatteryPercent >= 0 ? $" · 电量 {s.BatteryPercent}%" : "";
            summaryTitle = $"手柄已就绪（{link}{batt}）";
            summarySubtitle = "自检期间自动隔离全部鼠标/快捷键映射（不切换窗口、不误触发），按 8 个硬件分组逐项检测。";
        }
        else
        {
            summaryTitle = "一键分组硬件自检（8 组 · 28 项检测，单组 4~5 项）";
            summarySubtitle = "请先连接 Switch 手柄，自检期间将自动拦截映射输出，避免误触切屏。";
        }

        string summaryKey = $"{summaryTitle}|{summarySubtitle}|{exportVis}";
        if (!string.Equals(_lastDiagSummaryKey, summaryKey, StringComparison.Ordinal))
        {
            _lastDiagSummaryKey = summaryKey;
            DiagSummaryTitle.Text = summaryTitle;
            DiagStatusSubtitle.Text = summarySubtitle;
            ExportDiagReportBtn.Visibility = exportVis;
        }

        if (_diagInlineDirty)
        {
            _diagInlineDirty = false;
            RenderInlineStageResults();
        }
    }

    private void RenderInlineStageResults()
    {
        if (DiagInlineResultsGrid is null) return;
        DiagInlineResultsGrid.Children.Clear();

        for (int i = 0; i < TotalSelfCheckStages; i++)
        {
            string title = GetStepTitle(i);
            SelfCheckResult? res = i < _selfCheckResults.Count ? _selfCheckResults[i] : null;
            bool passed = res?.Passed == true;
            bool skipped = res != null && !res.Passed;

            string statusText = passed ? "✓ 通过" : skipped ? "— 已跳过" : "待检测";
            WpfBrush statusFg = passed ? UiPalette.EmeraldDarkText : skipped ? UiPalette.AmberWarn : UiPalette.TextMuted;
            WpfBrush cardBg = passed ? PillPassBg : System.Windows.Media.Brushes.White;
            WpfBrush cardBorder = passed ? PillPassBorder : UiPalette.BorderHairline;
            string detail = res?.Detail ?? i switch
            {
                0 => "检测 HID 通讯、回报间隔与电量",
                1 => "左摇杆四向行程 + L3 按压（5 项）",
                2 => "右摇杆四向行程 + R3 按压（5 项）",
                3 => "验证正面右侧 A / B / X / Y（4 项）",
                4 => "验证十字方向键 ↑ ↓ ← →（4 项）",
                5 => "验证顶部肩键与扳机 L/ZL/R/ZR",
                6 => "验证 − / + / 截图 / Home 中控键",
                _ => "发送 HD 震动脉冲并确认双反馈"
            };

            var header = new DockPanel { Height = 20, Margin = new Thickness(0, 0, 0, 6) };
            var badge = new TextBlock
            {
                Text = statusText,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = statusFg,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(badge, Dock.Right);
            header.Children.Add(badge);
            header.Children.Add(new TextBlock
            {
                Text = $"{i + 1}. {title}",
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiPalette.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            body.Children.Add(header);
            body.Children.Add(new TextBlock
            {
                Text = detail,
                FontSize = 11,
                Foreground = UiPalette.TextSecondary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var card = new Border
            {
                MinHeight = 72,
                Background = cardBg,
                BorderBrush = cardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 12, 14, 12),
                Margin = new Thickness(0, 0, i % 4 == 3 ? 0 : 12, 12),
                Child = body
            };
            if (!passed)
            {
                card.MouseEnter += (_, _) => card.BorderBrush = CardHoverBorder;
                card.MouseLeave += (_, _) => card.BorderBrush = cardBorder;
            }
            DiagInlineResultsGrid.Children.Add(card);
        }
    }

    private int _renderedLogSeq;
    private int _renderedLogGen = -1;

    private void RefreshRuntimeLogsUi(bool force)
    {
        if (RuntimeLogBox is null) return;
        if (!force && _renderedLogSeq == _diagnostics.LogSeq && _renderedLogGen >= 0) return;

        bool wasNearBottom = RuntimeLogBox.ExtentHeight <= RuntimeLogBox.ViewportHeight + 24
            || (RuntimeLogBox.VerticalOffset + RuntimeLogBox.ViewportHeight >= RuntimeLogBox.ExtentHeight - 28);

        if (force && _renderedLogGen < 0)
        {
            _renderedLogSeq = 0;
        }

        string? chunk = _diagnostics.GetIncrementalLogs(ref _renderedLogSeq, ref _renderedLogGen, out bool fullReset);
        if (chunk is not null)
        {
            if (fullReset || RuntimeLogBox.Text.Length == 0)
            {
                RuntimeLogBox.Text = chunk;
            }
            else if (chunk.Length > 0)
            {
                RuntimeLogBox.AppendText(Environment.NewLine + chunk);
            }

            if (force || wasNearBottom)
                RuntimeLogBox.ScrollToEnd();
        }

        if (LogCountText is not null)
            LogCountText.Text = $"已记录 {_diagnostics.LogCount} 条事件 · 实时追加";
        _diagnostics.AcknowledgeChanges();
    }

    private void CopyLogsBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string text = _diagnostics.GetLogsText();
            if (!string.IsNullOrEmpty(text))
                System.Windows.Clipboard.SetText(text);
            ShowToast("已复制全部运行日志到剪贴板");
        }
        catch { }
    }

    private void ExportLogsBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string path = _diagnostics.ExportReportToFile();
            RefreshRuntimeLogsUi(force: true);
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
            ShowToast("已导出诊断与运行日志");
        }
        catch { }
    }

    private void ClearLogsBtn_Click(object sender, RoutedEventArgs e)
    {
        _diagnostics.ClearLogs();
        RefreshRuntimeLogsUi(force: true);
        ShowToast("运行日志已清空");
    }

    private void StartSelfCheck_Click(object sender, RoutedEventArgs e)
    {
        ActionPickerOverlay.Visibility = Visibility.Collapsed;
        CustomModeDialogOverlay.Visibility = Visibility.Collapsed;
        _selfCheckResults.Clear();
        _diagInlineDirty = true;
        _stageCompletedItems.Clear();
        _passedCheckpointsTotal = 0;
        ConfigureSelfCheckTargets(_latestDiagSnap?.Mode ?? ControllerMode.SwitchPro);
        _selfCheckActive = true;
        _selfCheckStep = 0;
        _stepRumbleSent = false;
        _selfCheckAdvanceLockMs = 0;

        // Completely isolate OS input while self-check is running.
        _engine.SetSelfCheckMode(true);
        _diagnostics.AddLog("INFO", "启动一键分组硬件自检（已开启映射隔离）");

        SelfCheckStepPanel.Visibility = Visibility.Visible;
        SelfCheckReportPanel.Visibility = Visibility.Collapsed;
        MotionHelper.OverlayOpen(SelfCheckOverlay, SelfCheckCardScale, SelfCheckCardSlide);

        RenderCurrentSelfCheckStep();

        if (_latestDiagSnap != null)
            ProcessSelfCheckSnapshot(_latestDiagSnap);
    }

    private void CloseSelfCheck_Click(object sender, RoutedEventArgs e)
    {
        _selfCheckActive = false;
        _selfCheckStep = 0;
        _stageCompletedItems.Clear();
        _rumbleWaitRelease = false;
        _stepRumbleSent = false;
        _engine.SetSelfCheckMode(false);
        MotionHelper.OverlayClose(SelfCheckOverlay, SelfCheckCardScale, SelfCheckCardSlide);
        _diagInlineDirty = true;
        RefreshDiagnosticsUi();
        SyncVisibilityToEngine();
    }

    private void AbortSelfCheckOnDisconnect()
    {
        if (!_selfCheckActive)
            return;

        _selfCheckActive = false;
        _selfCheckStep = 0;
        _passedCheckpointsTotal = 0;
        _stageCompletedItems.Clear();
        _selfCheckResults.Clear();
        _rumbleWaitRelease = false;
        _stepRumbleSent = false;
        _engine.SetSelfCheckMode(false);
        MotionHelper.OverlayClose(SelfCheckOverlay, SelfCheckCardScale, SelfCheckCardSlide);
        _diagInlineDirty = true;
        RefreshDiagnosticsUi();
        SyncVisibilityToEngine();
    }

    private void SkipSelfCheckStep_Click(object sender, RoutedEventArgs e)
    {
        if (!_selfCheckActive || _selfCheckStep >= TotalSelfCheckStages) return;
        string title = GetStepTitle(_selfCheckStep);
        string detail = _selfCheckStep switch
        {
            1 => $"已完成 {_stageCompletedItems.Count}/{LeftStickCheckItems.Length} 项（左摇杆与 L3），剩余已跳过",
            2 => $"已完成 {_stageCompletedItems.Count}/{RightStickCheckItems.Length} 项（右摇杆与 R3），剩余已跳过",
            3 => $"已完成 {_stageCompletedItems.Count}/{FaceAbxyButtons.Length} 枚面键 ABXY，剩余已跳过",
            4 => $"已完成 {_stageCompletedItems.Count}/{DpadCheckButtons.Length} 枚十字方向键，剩余已跳过",
            5 => $"已完成 {_stageCompletedItems.Count}/{ActiveTopCheckButtons.Length} 枚肩键与扳机，剩余已跳过",
            6 => $"已完成 {_stageCompletedItems.Count}/{ActiveSystemCheckButtons.Length} 枚中控系统键，剩余已跳过",
            _ => "用户主动跳过此项检测"
        };
        _selfCheckResults.Add(new SelfCheckResult(title, "已跳过", detail, false));
        AdvanceSelfCheckStep(triggerRumble: false);
    }

    private void RetryRumbleStep_Click(object sender, RoutedEventArgs e)
    {
        _engine.PulseRumbleQuiet();
        SelfCheckLiveReadout.Text = "已再次发送 HD 震动脉冲，请确认手柄是否震动";
    }

    private void ConfirmRumbleStep_Click(object sender, RoutedEventArgs e)
    {
        if (!_selfCheckActive || _selfCheckStep != TotalSelfCheckStages - 1) return;
        _passedCheckpointsTotal++;
        _diagnostics.MarkStatus("Rumble", DiagStatus.Passed, "视觉提示 + 手柄 HD 震动反馈均已确认");
        _selfCheckResults.Add(new SelfCheckResult("HD 震动双反馈", "通过", "视觉提示 + 手柄 HD 震动反馈均已确认", true));
        AdvanceSelfCheckStep(triggerRumble: false);
    }

    private string GetStepTitle(int step) => step switch
    {
        0 => "连接与供电通讯",
        1 => "左摇杆与 L3",
        2 => "右摇杆与 R3",
        3 => "面键 ABXY",
        4 => "十字方向键",
        5 => "肩键与扳机",
        6 => "中控系统键",
        _ => "HD 震动双反馈"
    };

    private void BuildStageChecklist((string Id, string Label)[] items)
    {
        SelfCheckChecklistPanel.Children.Clear();
        _checklistPills.Clear();
        SelfCheckChecklistPanel.Visibility = items.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        foreach (var (id, label) in items)
        {
            var txt = new TextBlock
            {
                Text = $"○ {label}",
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Foreground = UiPalette.TextSecondary
            };
            var pillScale = new ScaleTransform(1.0, 1.0);
            var pill = new Border
            {
                Background = PillIdleBg,
                BorderBrush = PillIdleBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(0, 0, 6, 6),
                RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
                RenderTransform = pillScale,
                Child = txt
            };
            SelfCheckChecklistPanel.Children.Add(pill);
            _checklistPills[id] = (pill, txt);
        }
    }

    private bool MarkChecklistItemPassed(string id, string label)
    {
        if (!_stageCompletedItems.Add(id))
            return false;

        _passedCheckpointsTotal++;
        if (_checklistPills.TryGetValue(id, out var entry))
        {
            entry.Pill.Background = PillPassBg;
            entry.Pill.BorderBrush = PillPassBorder;
            entry.Text.Text = $"✓ {label}";
            entry.Text.Foreground = UiPalette.EmeraldDarkText;
            entry.Text.FontWeight = FontWeights.SemiBold;
            if (entry.Pill.RenderTransform is ScaleTransform sc)
                MotionHelper.PopBounce(sc);
        }
        SelfCheckFeedbackText.Text = $"✓ 已通过：{label}（视觉 + 震动双反馈）";
        SelfCheckFeedbackText.Visibility = Visibility.Visible;
        UpdateSelfCheckProgressBar();
        _engine.PulseRumbleQuiet();
        return true;
    }

    private void UpdateSelfCheckProgressBar()
    {
        double ratio = Math.Clamp((double)_passedCheckpointsTotal / Math.Max(1, _totalSelfCheckPoints), 0.0, 1.0);
        MotionHelper.SmoothScaleX(SelfCheckProgressScale, ratio);
    }

    private void RenderCurrentSelfCheckStep()
    {
        _stageCompletedItems.Clear();

        if (_selfCheckStep >= TotalSelfCheckStages)
        {
            ShowSelfCheckReport();
            return;
        }

        SelfCheckStepBadge.Text = $"一键分组自检（映射已隔离） · 阶段 {_selfCheckStep + 1} / {TotalSelfCheckStages}";
        UpdateSelfCheckProgressBar();
        bool isRumbleStep = _selfCheckStep == TotalSelfCheckStages - 1;
        SelfCheckConfirmBtn.Visibility = isRumbleStep ? Visibility.Visible : Visibility.Collapsed;
        SelfCheckPulseBtn.Visibility = isRumbleStep ? Visibility.Visible : Visibility.Collapsed;
        SelfCheckFeedbackText.Text = "自检期间所有按键映射与光标控制已安全暂停，不会切出当前窗口";
        SelfCheckFeedbackText.Visibility = Visibility.Visible;

        switch (_selfCheckStep)
        {
            case 0:
                BuildStageChecklist([]);
                SelfCheckTitleText.Text = "1. 检测手柄连接与供电状态";
                SelfCheckPromptText.Text = "正在自动验证 HID 通讯链路、回报间隔与电池电量，若尚未连接请开启手柄。";
                SelfCheckLiveReadout.Text = "正在检测手柄连接...";
                break;
            case 1:
                if (_selfCheckHardwareMode == ControllerMode.SingleJoyConR)
                {
                    _selfCheckResults.Add(new SelfCheckResult("左摇杆与 L3", "跳过", "单只 Joy-Con (R) 无左摇杆，已自动跳过", true));
                    AdvanceSelfCheckStep(triggerRumble: false);
                    return;
                }
                Stage3D.FocusButton("LeftStick");
                BuildStageChecklist(LeftStickCheckItems);
                SelfCheckTitleText.Text = "2. 左摇杆四向与 L3 按压（5 项）";
                SelfCheckPromptText.Text = "请将左摇杆依次向上、下、左、右推至 70% 以上，并垂直按下左摇杆（L3）。";
                SelfCheckLiveReadout.Text = "左摇杆实时位置：X 0.00  Y 0.00（已完成 0 / 5）";
                break;
            case 2:
                if (_selfCheckHardwareMode == ControllerMode.SingleJoyConL)
                {
                    _selfCheckResults.Add(new SelfCheckResult("右摇杆与 R3", "跳过", "单只 Joy-Con (L) 无右摇杆，已自动跳过", true));
                    AdvanceSelfCheckStep(triggerRumble: false);
                    return;
                }
                Stage3D.FocusButton("RightStick");
                BuildStageChecklist(RightStickCheckItems);
                SelfCheckTitleText.Text = "3. 右摇杆四向与 R3 按压（5 项）";
                SelfCheckPromptText.Text = "请将右摇杆依次向上、下、左、右推至 70% 以上，并垂直按下右摇杆（R3）。";
                SelfCheckLiveReadout.Text = "右摇杆实时位置：X 0.00  Y 0.00（已完成 0 / 5）";
                break;
            case 3:
                if (_selfCheckHardwareMode == ControllerMode.SingleJoyConL)
                {
                    _selfCheckResults.Add(new SelfCheckResult("面键 ABXY", "跳过", "单只 Joy-Con (L) 无 ABXY 面键，已自动跳过", true));
                    AdvanceSelfCheckStep(triggerRumble: false);
                    return;
                }
                Stage3D.FocusButton("A");
                BuildStageChecklist(FaceAbxyButtons);
                SelfCheckTitleText.Text = "4. 面键 ABXY 检测（4 项）";
                SelfCheckPromptText.Text = "请依次按下右侧的 A、B、X、Y 四枚面键，按任意顺序按下即可。";
                SelfCheckLiveReadout.Text = "已完成 0 / 4 枚面键";
                break;
            case 4:
                if (_selfCheckHardwareMode == ControllerMode.SingleJoyConR)
                {
                    _selfCheckResults.Add(new SelfCheckResult("十字方向键", "跳过", "单只 Joy-Con (R) 无十字方向键，已自动跳过", true));
                    AdvanceSelfCheckStep(triggerRumble: false);
                    return;
                }
                Stage3D.FocusButton("DpadUp");
                BuildStageChecklist(DpadCheckButtons);
                SelfCheckTitleText.Text = "5. 十字方向键检测（4 项）";
                SelfCheckPromptText.Text = "请依次按下左侧十字方向键的上、下、左、右，按任意顺序按下即可。";
                SelfCheckLiveReadout.Text = "已完成 0 / 4 枚方向键";
                break;
            case 5:
                Stage3D.FocusButton("ZL");
                var topBtns = ActiveTopCheckButtons;
                BuildStageChecklist(topBtns);
                SelfCheckTitleText.Text = $"6. 肩键与扳机检测（{topBtns.Length} 项）";
                SelfCheckPromptText.Text = "请依次按下顶部的肩键与扳机（L / ZL / R / ZR）。";
                SelfCheckLiveReadout.Text = $"已完成 0 / {topBtns.Length} 枚肩键与扳机";
                break;
            case 6:
                Stage3D.ResetCameraToHero();
                var sysBtns = ActiveSystemCheckButtons;
                BuildStageChecklist(sysBtns);
                SelfCheckTitleText.Text = $"7. 中控系统键检测（{sysBtns.Length} 项）";
                SelfCheckPromptText.Text = "请依次按下手柄中部的功能系统键（减号、加号、截图、Home）。";
                SelfCheckLiveReadout.Text = $"已完成 0 / {sysBtns.Length} 枚系统键";
                break;
            case 7:
                BuildStageChecklist([]);
                _rumbleWaitRelease = true;
                SelfCheckTitleText.Text = "8. HD 震动双向反馈确认";
                SelfCheckPromptText.Text = "已向手柄发送 HD 震动脉冲，感受到震动后请按手柄任意键或点击下方按钮完成自检。";
                SelfCheckLiveReadout.Text = "已发送 HD 震动脉冲，等待确认...";
                if (!_stepRumbleSent)
                {
                    _stepRumbleSent = true;
                    _engine.PulseRumbleQuiet();
                }
                break;
        }
    }

    private void AdvanceSelfCheckStep(bool triggerRumble)
    {
        if (triggerRumble)
            _engine.PulseRumbleQuiet();

        _selfCheckStep++;
        _selfCheckAdvanceLockMs = Environment.TickCount64 + 360;
        RenderCurrentSelfCheckStep();
    }

    private void ProcessSelfCheckSnapshot(EngineSnapshot snap)
    {
        _latestDiagSnap = snap;
        if (!_selfCheckActive || _selfCheckStep >= TotalSelfCheckStages)
        {
            if (_activeInspectorTab == 2) RefreshDiagnosticsUi();
            return;
        }

        if (Environment.TickCount64 < _selfCheckAdvanceLockMs)
            return;

        var pressed = snap.PressedButtonsText == "无"
            ? EmptyPressedSet
            : snap.PressedButtonsText.Split(" + ", StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);

        switch (_selfCheckStep)
        {
            case 0:
                if (snap.IsConnected)
                {
                    ConfigureSelfCheckTargets(snap.Mode);
                    string link = snap.IsBluetooth ? $"蓝牙 {snap.PacketIntervalMs:0}ms" : $"USB {snap.PacketIntervalMs:0}ms";
                    string batt = snap.BatteryPercent >= 0 ? $"，电量 {snap.BatteryPercent}%" : "";
                    _passedCheckpointsTotal++;
                    _selfCheckResults.Add(new SelfCheckResult("连接与供电通讯", "通过", $"{link}{batt}", true));
                    AdvanceSelfCheckStep(triggerRumble: true);
                }
                else
                {
                    SelfCheckLiveReadout.Text = "未检测到已连接手柄，请通过蓝牙或 USB-C 连接...";
                }
                break;

            case 1:
                CheckStickAndClick(snap.LeftX, snap.LeftY, pressed, "LStick", "L3 按压", "左摇杆", "左摇杆与 L3");
                break;

            case 2:
                CheckStickAndClick(snap.RightX, snap.RightY, pressed, "RStick", "R3 按压", "右摇杆", "右摇杆与 R3");
                break;

            case 3:
                CheckButtonGroup(FaceAbxyButtons, pressed, "面键", "面键 ABXY", "A / B / X / Y 全部触发正常");
                break;

            case 4:
                CheckButtonGroup(DpadCheckButtons, pressed, "方向键", "十字方向键", "十字方向键 ↑ ↓ ← → 全部触发正常");
                break;

            case 5:
                CheckButtonGroup(ActiveTopCheckButtons, pressed, "肩键与扳机", "肩键与扳机", "顶部肩键与扳机全部触发正常");
                break;

            case 6:
                CheckButtonGroup(ActiveSystemCheckButtons, pressed, "中控系统键", "中控系统键", "中部系统功能键全部触发正常");
                break;

            case 7:
                if (_rumbleWaitRelease)
                {
                    if (pressed.Count == 0)
                        _rumbleWaitRelease = false;
                    break;
                }
                if (pressed.Count > 0)
                {
                    _passedCheckpointsTotal++;
                    string confirmDetail = $"已通过按键（{string.Join("+", pressed)}）确认收到震动";
                    _diagnostics.MarkStatus("Rumble", DiagStatus.Passed, confirmDetail);
                    _selfCheckResults.Add(new SelfCheckResult("HD 震动双反馈", "通过", confirmDetail, true));
                    AdvanceSelfCheckStep(triggerRumble: false);
                }
                break;
        }
    }

    private void CheckStickAndClick(double x, double y, HashSet<string> pressed, string clickKey, string clickLabel, string stickName, string reportTitle)
    {
        const double threshold = 0.68;
        if (y >= threshold) MarkChecklistItemPassed("Up", "↑ 上");
        if (y <= -threshold) MarkChecklistItemPassed("Down", "↓ 下");
        if (x <= -threshold) MarkChecklistItemPassed("Left", "← 左");
        if (x >= threshold) MarkChecklistItemPassed("Right", "→ 右");
        if (pressed.Contains(clickKey)) MarkChecklistItemPassed(clickKey, clickLabel);

        SelfCheckLiveReadout.Text = $"{stickName}实时位置：X {x:+0.00;-0.00;0.00}  Y {y:+0.00;-0.00;0.00}（已完成 {_stageCompletedItems.Count} / 5 项）";
        if (_stageCompletedItems.Count >= 5)
        {
            _selfCheckResults.Add(new SelfCheckResult(reportTitle, "通过", $"{stickName}四向行程与按压均达标", true));
            AdvanceSelfCheckStep(triggerRumble: true);
        }
    }

    private void CheckButtonGroup((string Key, string Label)[] buttons, HashSet<string> pressed, string unitLabel, string reportTitle, string passDetail)
    {
        foreach (var (key, label) in buttons)
        {
            if (pressed.Contains(key))
                MarkChecklistItemPassed(key, label);
        }
        SelfCheckLiveReadout.Text = $"已完成 {_stageCompletedItems.Count} / {buttons.Length} 枚{unitLabel}" +
            (pressed.Count > 0 ? $" · 当前按下：{string.Join(" + ", pressed)}" : "");
        if (_stageCompletedItems.Count >= buttons.Length)
        {
            _selfCheckResults.Add(new SelfCheckResult(reportTitle, "通过", passDetail, true));
            AdvanceSelfCheckStep(triggerRumble: true);
        }
    }

    private void ShowSelfCheckReport()
    {
        _selfCheckActive = false;
        _engine.SetSelfCheckMode(false);
        SyncVisibilityToEngine();
        SelfCheckStepBadge.Text = "一键分组自检 · 完成（已恢复接管）";
        MotionHelper.SmoothScaleX(SelfCheckProgressScale, 1.0);
        SelfCheckStepPanel.Visibility = Visibility.Collapsed;
        SelfCheckReportPanel.Visibility = Visibility.Visible;

        bool allPassed = _passedCheckpointsTotal >= _totalSelfCheckPoints && _selfCheckResults.All(r => r.Passed);
        SelfCheckReportHeader.Text = allPassed
            ? $"硬件全键自检全部通过（{_passedCheckpointsTotal} / {_totalSelfCheckPoints} 项）"
            : $"硬件自检报告（{_passedCheckpointsTotal} / {_totalSelfCheckPoints} 项通过）";
        SelfCheckReportHeader.Foreground = allPassed ? UiPalette.ActiveGreen : UiPalette.TextPrimary;

        if (_latestDiagSnap is { IsConnected: true } s)
        {
            string link = s.IsBluetooth ? $"蓝牙 {s.PacketIntervalMs:0}ms" : $"USB {s.PacketIntervalMs:0}ms";
            string batt = s.BatteryPercent >= 0 ? $" · 电量 {s.BatteryPercent}%" : "";
            SelfCheckReportMeta.Text = $"{ActiveDeviceLabel.Text} · {link}{batt} · {DateTime.Now:HH:mm:ss}";
        }
        else
        {
            SelfCheckReportMeta.Text = $"离线模式 · {DateTime.Now:HH:mm:ss}";
        }

        SelfCheckReportItems.Children.Clear();
        foreach (var r in _selfCheckResults)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var badge = new TextBlock
            {
                Text = r.Passed ? "✓ 通过" : "— 跳过",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = r.Passed ? UiPalette.EmeraldDarkText : UiPalette.TextMuted,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(badge, Dock.Right);

            var left = new StackPanel();
            left.Children.Add(new TextBlock { Text = r.Title, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = UiPalette.TextPrimary });
            left.Children.Add(new TextBlock { Text = r.Detail, FontSize = 11, Foreground = UiPalette.TextSecondary });

            row.Children.Add(badge);
            row.Children.Add(left);
            SelfCheckReportItems.Children.Add(row);
        }

        _diagInlineDirty = true;
        RefreshDiagnosticsUi();
    }

    private void ExportDiagBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                $"JoyDesk_SelfCheck_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            var sb = new StringBuilder();
            sb.AppendLine($"JoyDesk 全键硬件自检报告 ({DateTime.Now:yyyy-MM-dd HH:mm:ss})");
            sb.AppendLine($"总计通过：{_passedCheckpointsTotal} / {_totalSelfCheckPoints} 项");
            sb.AppendLine(new string('-', 48));
            foreach (var r in _selfCheckResults)
                sb.AppendLine($"[{r.Status}] {r.Title} — {r.Detail}");
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch { }
    }
}
