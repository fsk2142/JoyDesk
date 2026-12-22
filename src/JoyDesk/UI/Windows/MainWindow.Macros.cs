using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using JoyDesk.Core;
using JoyDesk.Models;
using JoyDesk.UI.Helpers;
using WpfButton = System.Windows.Controls.Button;

namespace JoyDesk;

/// <summary>
/// User-defined macro editor modal: create, edit, reorder, and delete multi-step keyboard/mouse/delay macros
/// that can be directly bound to any controller button or combo chord.
/// </summary>
public partial class MainWindow
{
    private bool _isRecordingMacroKey;
    private string? _editingMacroId;
    private bool _bindMacroAfterSave;
    private readonly List<MacroStep> _editingMacroSteps = new();

    private static readonly (string Token, string Label)[] MacroMouseStepOptions =
    [
        ("MouseLeft", "鼠标左键单击"),
        ("MouseDoubleClick", "双击左键"),
        ("MouseRight", "鼠标右键单击"),
        ("MouseRightDoubleClick", "双击右键"),
        ("MouseMiddle", "鼠标中键单击"),
        ("MouseBack", "侧键后退"),
        ("MouseForward", "侧键前进"),
        ("MouseWheelUp", "向上滚轮"),
        ("MouseWheelDown", "向下滚轮")
    ];

    private static readonly int[] MacroDelayOptions = [50, 80, 120, 200, 300, 500, 1000];

    private void InitMacroEditorPickers()
    {
        if (MacroMouseStepCombo is null || MacroDelayCombo is null) return;

        MacroMouseStepCombo.Items.Clear();
        foreach (var (token, label) in MacroMouseStepOptions)
            MacroMouseStepCombo.Items.Add(new ComboBoxItem { Content = label, Tag = token });
        MacroMouseStepCombo.SelectedIndex = 0;

        MacroDelayCombo.Items.Clear();
        foreach (int ms in MacroDelayOptions)
            MacroDelayCombo.Items.Add(new ComboBoxItem { Content = $"{ms} ms", Tag = ms });
        MacroDelayCombo.SelectedIndex = 2; // 120 ms
    }

    private void OpenNewMacroEditor_Click(object sender, RoutedEventArgs e)
    {
        OpenMacroEditor(existing: null, bindAfterSave: ActionPickerOverlay.Visibility == Visibility.Visible && !_engine.Config.IsActivePresetBuiltIn);
    }

    private void OpenMacroEditor(MacroDefinition? existing, bool bindAfterSave)
    {
        StopRecordingShortcut();
        StopRecordingMacroKey();
        if (_engine.IsConfigCaptureMode)
            SetConfigCaptureModeUi(false, showToast: false);

        _editingMacroId = existing?.Id;
        _bindMacroAfterSave = bindAfterSave;
        _editingMacroSteps.Clear();

        if (existing is not null)
        {
            MacroEditorTitle.Text = "编辑自定义宏";
            MacroNameBox.Text = existing.Name;
            MacroDeleteBtn.Visibility = Visibility.Visible;
            foreach (var s in existing.Steps)
                _editingMacroSteps.Add(new MacroStep { Type = s.Type, Value = s.Value, DelayMs = s.DelayMs });
        }
        else
        {
            MacroEditorTitle.Text = "新建自定义宏";
            MacroNameBox.Text = "";
            MacroDeleteBtn.Visibility = Visibility.Collapsed;
        }

        MacroSaveBtn.Content = bindAfterSave ? "保存并绑定" : "保存宏";
        MacroKeyInputBox.Text = "";
        MacroEditorErrorText.Visibility = Visibility.Collapsed;
        RebuildMacroStepsUi();

        MotionHelper.OverlayOpen(MacroEditorOverlay, MacroEditorCardScale, MacroEditorCardSlide);
        MacroNameBox.Focus();
    }

    private void CloseMacroEditor_Click(object sender, RoutedEventArgs e)
    {
        StopRecordingMacroKey();
        MotionHelper.OverlayClose(MacroEditorOverlay, MacroEditorCardScale, MacroEditorCardSlide);
    }

    private void MacroEditorOverlay_BackdropClick(object sender, MouseButtonEventArgs e)
    {
        StopRecordingMacroKey();
        MotionHelper.OverlayClose(MacroEditorOverlay, MacroEditorCardScale, MacroEditorCardSlide);
    }

    private void StopRecordingMacroKey()
    {
        if (!_isRecordingMacroKey) return;
        _isRecordingMacroKey = false;
        if (MacroRecordKeyBtn is not null)
            MacroRecordKeyBtn.Content = "录制";
    }

    private void MacroRecordKeyBtn_Click(object sender, RoutedEventArgs e)
    {
        StopRecordingShortcut();
        _isRecordingMacroKey = !_isRecordingMacroKey;
        MacroRecordKeyBtn.Content = _isRecordingMacroKey ? "按键中..." : "录制";
        if (_isRecordingMacroKey)
        {
            MacroEditorErrorText.Visibility = Visibility.Collapsed;
            Focus();
        }
    }

    private void MacroAddKeyStep_Click(object sender, RoutedEventArgs e)
    {
        StopRecordingMacroKey();
        string raw = (MacroKeyInputBox.Text ?? "").Trim();
        if (raw.StartsWith("Key:", StringComparison.OrdinalIgnoreCase))
            raw = raw[4..].Trim();

        if (string.IsNullOrWhiteSpace(raw) || !InputInjector.IsValidKeyCombo(raw))
        {
            ShowMacroError("请输入有效按键组合（如 Ctrl+C、Alt+Tab），或点「录制」直接按下键盘");
            return;
        }
        if (_editingMacroSteps.Count >= MacroDefinition.MaxSteps)
        {
            ShowMacroError($"单个宏最多支持 {MacroDefinition.MaxSteps} 个步骤");
            return;
        }

        _editingMacroSteps.Add(new MacroStep { Type = "Key", Value = raw, DelayMs = 0 });
        MacroKeyInputBox.Text = "";
        MacroEditorErrorText.Visibility = Visibility.Collapsed;
        RebuildMacroStepsUi();
    }

    private void MacroAddMouseStep_Click(object sender, RoutedEventArgs e)
    {
        StopRecordingMacroKey();
        if (MacroMouseStepCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string token)
            return;
        if (_editingMacroSteps.Count >= MacroDefinition.MaxSteps)
        {
            ShowMacroError($"单个宏最多支持 {MacroDefinition.MaxSteps} 个步骤");
            return;
        }

        _editingMacroSteps.Add(new MacroStep { Type = "Mouse", Value = token, DelayMs = 0 });
        MacroEditorErrorText.Visibility = Visibility.Collapsed;
        RebuildMacroStepsUi();
    }

    private void MacroAddDelayStep_Click(object sender, RoutedEventArgs e)
    {
        StopRecordingMacroKey();
        int ms = (MacroDelayCombo.SelectedItem as ComboBoxItem)?.Tag is int v ? v : 120;
        if (_editingMacroSteps.Count >= MacroDefinition.MaxSteps)
        {
            ShowMacroError($"单个宏最多支持 {MacroDefinition.MaxSteps} 个步骤");
            return;
        }

        _editingMacroSteps.Add(new MacroStep { Type = "Delay", Value = "", DelayMs = Math.Clamp(ms, 10, 5000) });
        MacroEditorErrorText.Visibility = Visibility.Collapsed;
        RebuildMacroStepsUi();
    }

    private void MacroApplyTemplate_Click(object sender, RoutedEventArgs e)
    {
        StopRecordingMacroKey();
        if (sender is not WpfButton btn || btn.Tag is not string tag) return;

        _editingMacroSteps.Clear();
        switch (tag)
        {
            case "CopySwitchPaste":
                if (string.IsNullOrWhiteSpace(MacroNameBox.Text)) MacroNameBox.Text = "复制并切窗粘贴";
                _editingMacroSteps.Add(new MacroStep { Type = "Key", Value = "Ctrl+C" });
                _editingMacroSteps.Add(new MacroStep { Type = "Delay", DelayMs = 90 });
                _editingMacroSteps.Add(new MacroStep { Type = "Key", Value = "Alt+Tab" });
                _editingMacroSteps.Add(new MacroStep { Type = "Delay", DelayMs = 160 });
                _editingMacroSteps.Add(new MacroStep { Type = "Key", Value = "Ctrl+V" });
                break;
            case "SelectCopy":
                if (string.IsNullOrWhiteSpace(MacroNameBox.Text)) MacroNameBox.Text = "全选并复制";
                _editingMacroSteps.Add(new MacroStep { Type = "Key", Value = "Ctrl+A" });
                _editingMacroSteps.Add(new MacroStep { Type = "Delay", DelayMs = 60 });
                _editingMacroSteps.Add(new MacroStep { Type = "Key", Value = "Ctrl+C" });
                break;
            case "SaveRefresh":
                if (string.IsNullOrWhiteSpace(MacroNameBox.Text)) MacroNameBox.Text = "保存并刷新页面";
                _editingMacroSteps.Add(new MacroStep { Type = "Key", Value = "Ctrl+S" });
                _editingMacroSteps.Add(new MacroStep { Type = "Delay", DelayMs = 120 });
                _editingMacroSteps.Add(new MacroStep { Type = "Key", Value = "F5" });
                break;
        }
        MacroEditorErrorText.Visibility = Visibility.Collapsed;
        RebuildMacroStepsUi();
    }

    private void ShowMacroError(string msg)
    {
        MacroEditorErrorText.Text = msg;
        MacroEditorErrorText.Visibility = Visibility.Visible;
    }

    private void RebuildMacroStepsUi()
    {
        if (MacroStepsList is null) return;
        MacroStepsList.Children.Clear();

        if (_editingMacroSteps.Count == 0)
        {
            MacroStepsList.Children.Add(new TextBlock
            {
                Text = "尚未添加步骤：可在下方添加按键、鼠标点击或延时，也可以点击上方模板快速填充。",
                FontSize = 11.5,
                Foreground = UiPalette.TextMuted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 16, 4, 16),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            });
            return;
        }

        for (int i = 0; i < _editingMacroSteps.Count; i++)
        {
            int idx = i;
            var step = _editingMacroSteps[i];
            bool isDelay = step.Type.Equals("Delay", StringComparison.OrdinalIgnoreCase);
            bool isMouse = step.Type.Equals("Mouse", StringComparison.OrdinalIgnoreCase);

            var rowGrid = new Grid { Margin = new Thickness(0, 0, 0, 5) };
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var numText = new TextBlock
            {
                Text = $"{i + 1}.",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiPalette.TextMuted,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(numText, 0);

            var badge = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 1.5, 6, 1.5),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Background = isDelay ? UiPalette.AmberSoftBg : (isMouse ? UiPalette.ActiveGreenBg : UiPalette.SelectedBg),
                Child = new TextBlock
                {
                    Text = step.TypeBadge,
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = isDelay ? UiPalette.AmberWarn : (isMouse ? UiPalette.EmeraldDarkText : UiPalette.SkyDarkText)
                }
            };
            Grid.SetColumn(badge, 1);

            var summary = new TextBlock
            {
                Text = step.DisplaySummary,
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                Foreground = UiPalette.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(summary, 2);

            var ops = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (idx > 0)
            {
                var upBtn = CreateStepOpButton("↑", "上移步骤", () =>
                {
                    (_editingMacroSteps[idx - 1], _editingMacroSteps[idx]) = (_editingMacroSteps[idx], _editingMacroSteps[idx - 1]);
                    RebuildMacroStepsUi();
                });
                ops.Children.Add(upBtn);
            }
            if (idx < _editingMacroSteps.Count - 1)
            {
                var downBtn = CreateStepOpButton("↓", "下移步骤", () =>
                {
                    (_editingMacroSteps[idx + 1], _editingMacroSteps[idx]) = (_editingMacroSteps[idx], _editingMacroSteps[idx + 1]);
                    RebuildMacroStepsUi();
                });
                ops.Children.Add(downBtn);
            }
            var delBtn = CreateStepOpButton("×", "删除步骤", () =>
            {
                _editingMacroSteps.RemoveAt(idx);
                RebuildMacroStepsUi();
            });
            ops.Children.Add(delBtn);
            Grid.SetColumn(ops, 3);

            rowGrid.Children.Add(numText);
            rowGrid.Children.Add(badge);
            rowGrid.Children.Add(summary);
            rowGrid.Children.Add(ops);

            var card = new Border
            {
                Background = System.Windows.Media.Brushes.White,
                BorderBrush = TileBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 5, 6, 5),
                Margin = new Thickness(0, 0, 0, 5),
                Child = rowGrid
            };
            MacroStepsList.Children.Add(card);
        }
    }

    private WpfButton CreateStepOpButton(string text, string tip, Action onClick)
    {
        var btn = new WpfButton
        {
            Content = text,
            Style = (Style)FindResource("GhostTextButtonStyle"),
            FontSize = 11.5,
            Padding = new Thickness(5, 1, 5, 1),
            Margin = new Thickness(2, 0, 0, 0),
            ToolTip = tip
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private void MacroSaveBtn_Click(object sender, RoutedEventArgs e)
    {
        StopRecordingMacroKey();
        string name = (MacroNameBox.Text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            ShowMacroError("请输入宏名称（例如：一键复制粘贴）");
            MacroNameBox.Focus();
            return;
        }
        if (name.Length > MacroDefinition.MaxNameLength)
            name = name[..MacroDefinition.MaxNameLength].TrimEnd();

        if (_editingMacroSteps.Count == 0)
        {
            ShowMacroError("请至少添加一个宏步骤后再保存");
            return;
        }

        var cfg = _engine.Config;
        MacroDefinition saved;
        lock (AppConfig.ConfigSyncRoot)
        {
            if (!string.IsNullOrWhiteSpace(_editingMacroId))
            {
                var existing = cfg.CustomMacros.FirstOrDefault(m => string.Equals(m.Id, _editingMacroId, StringComparison.OrdinalIgnoreCase));
                if (existing is not null)
                {
                    existing.Name = name;
                    existing.Steps = _editingMacroSteps.Select(s => new MacroStep { Type = s.Type, Value = s.Value, DelayMs = s.DelayMs }).ToList();
                    saved = existing;
                }
                else
                {
                    saved = new MacroDefinition
                    {
                        Id = _editingMacroId,
                        Name = name,
                        Steps = _editingMacroSteps.Select(s => new MacroStep { Type = s.Type, Value = s.Value, DelayMs = s.DelayMs }).ToList()
                    };
                    cfg.CustomMacros.Add(saved);
                }
            }
            else
            {
                string id = Guid.NewGuid().ToString("N")[..8];
                saved = new MacroDefinition
                {
                    Id = id,
                    Name = name,
                    Steps = _editingMacroSteps.Select(s => new MacroStep { Type = s.Type, Value = s.Value, DelayMs = s.DelayMs }).ToList()
                };
                cfg.CustomMacros.Add(saved);
            }
        }

        cfg.Save();
        _engine.SyncActiveMappings();
        RefreshComboActionPicker();
        RefreshComboShortcutsUi();
        RefreshAllCalloutLabels();
        UpdateSelectedHeader();

        MotionHelper.OverlayClose(MacroEditorOverlay, MacroEditorCardScale, MacroEditorCardSlide);

        if (_bindMacroAfterSave && !cfg.IsActivePresetBuiltIn && !IsStickAxisKey(_selectedButton))
        {
            ApplyMappingWithUndo(_selectedButton, saved.ActionToken);
            ActionPickerOverlay.Visibility = Visibility.Collapsed;
            ShowToast($"已保存并绑定宏「{saved.Name}」");
        }
        else
        {
            SelectActionCategory(MacroCategoryIndex);
            ShowToast($"已保存自定义宏「{saved.Name}」");
        }
    }

    private void MacroDeleteBtn_Click(object sender, RoutedEventArgs e)
    {
        StopRecordingMacroKey();
        if (string.IsNullOrWhiteSpace(_editingMacroId)) return;

        var cfg = _engine.Config;
        string targetToken = $"Macro:{_editingMacroId}";
        MacroDefinition? target;
        lock (AppConfig.ConfigSyncRoot)
        {
            target = cfg.CustomMacros.FirstOrDefault(m => string.Equals(m.Id, _editingMacroId, StringComparison.OrdinalIgnoreCase));
            if (target is null) return;

            cfg.CustomMacros.Remove(target);

            // Clean up any button or combo references to the deleted macro.
            foreach (var preset in cfg.CustomPresets.Values)
            {
                foreach (var key in preset.Keys.ToList())
                {
                    if (string.Equals(preset[key], targetToken, StringComparison.OrdinalIgnoreCase))
                        preset[key] = "None";
                }
            }
            foreach (var key in cfg.ButtonMappings.Keys.ToList())
            {
                if (string.Equals(cfg.ButtonMappings[key], targetToken, StringComparison.OrdinalIgnoreCase))
                    cfg.ButtonMappings[key] = "None";
            }
            cfg.ComboShortcuts.RemoveAll(c => string.Equals(c.Action, targetToken, StringComparison.OrdinalIgnoreCase));
        }

        cfg.Save();
        _engine.SyncActiveMappings();
        RefreshComboActionPicker();
        RefreshComboShortcutsUi();
        RefreshAllCalloutLabels();
        UpdateSelectedHeader();

        MotionHelper.OverlayClose(MacroEditorOverlay, MacroEditorCardScale, MacroEditorCardSlide);
        SelectActionCategory(MacroCategoryIndex);
        ShowToast($"已删除自定义宏「{target.Name}」");
    }
}
