using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using JoyDesk.Core;
using JoyDesk.Models;
using JoyDesk.UI.Helpers;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace JoyDesk;

/// <summary>
/// NuPhyIO-style button mapping deck: left category sidebar + right clean action tile grid,
/// live keyboard shortcut recorder, Ctrl+Z undo stack, and instant preset switching.
/// </summary>
public partial class MainWindow
{
    private bool _isRecordingShortcut;
    private string _selectedButton = "X";
    private readonly List<string> _selectedComboKeys = new(ComboShortcutRule.MaxComboKeys);
    private bool IsComboMappingMode => _selectedComboKeys.Count >= 2;
    private int _selectedActionCategory;
    private readonly Stack<(string ButtonKey, string PreviousAction)> _mappingUndoStack = new();
    private readonly List<(Border CatRow, TextBlock CatLabel, int Index)> _categoryRows = new();
    private readonly List<(Border Tile, TextBlock Label, TextBlock Hint, string Action)> _actionTiles = new();
    private readonly List<(Border Tile, TextBlock Label, TextBlock Hint, string Action)> _stickActionTiles = new();
    private readonly HashSet<string> _capturePrevButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _captureChordPeak = new();
    private long _captureFirstPressTick;
    private bool _captureLeftStickActive;
    private bool _captureRightStickActive;

    private static readonly WpfBrush TileIdleBg = FreezeBrush(0xFA, 0xFA, 0xFB);
    private static readonly WpfBrush TileHoverBg = FreezeBrush(0xF1, 0xF5, 0xF9);
    private static readonly WpfBrush TileBorderBrush = FreezeBrush(0xE5, 0xE7, 0xEB);
    private static readonly WpfBrush CatActiveBg = FreezeBrush(0x18, 0x18, 0x1B);

    private static SolidColorBrush FreezeBrush(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(WpfColor.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    private const int MacroCategoryIndex = 5;

    private static readonly (string Name, (string Label, string Action, string Hint)[] Items)[] ActionCategories =
    [
        ("鼠标与控制", ActionCatalog.MouseActions),
        ("编辑与键盘", ActionCatalog.KeyboardActions),
        ("Windows 快捷", ActionCatalog.WindowsActions),
        ("窗口与浏览", ActionCatalog.BrowserActions),
        ("媒体与缩放", ActionCatalog.MediaActions),
        ("自定义宏", Array.Empty<(string, string, string)>())
    ];

    private bool _customModeDialogIsRename;

    private void UpdateKeyGridColumns(double windowWidth)
    {
        if (ActionPickerSidebarCard is not null && windowWidth > 400)
        {
            ActionPickerSidebarCard.Width = Math.Clamp(windowWidth * 0.34, 356, 444);
            UpdateActionTileWidths();
        }
    }

    private void UpdateActionTileWidths()
    {
        if (ActionPickerSidebarCard is null || _actionTiles.Count == 0) return;
        double sidebarW = double.IsNaN(ActionPickerSidebarCard.Width) ? 404 : ActionPickerSidebarCard.Width;
        double innerW = Math.Max(270, sidebarW - 48); // Card padding + deck border + scrollbar
        int cols = innerW >= 416 ? 4 : (innerW >= 265 ? 3 : 2);
        double tileW = Math.Floor((innerW - cols * 4.0) / cols);
        double macroW = Math.Floor((innerW - 8.0) / 2.0);
        foreach (var (tile, _, _, action) in _actionTiles)
        {
            bool isMacro = action.StartsWith("Macro:", StringComparison.OrdinalIgnoreCase);
            tile.Width = isMacro ? Math.Max(156, macroW) : tileW;
            tile.MinWidth = 0;
            tile.Margin = new Thickness(0, 0, 4, 4);
        }
    }

    private void BuildQuickActionButtons()
    {
        ActionCategoryPanel.Children.Clear();
        _categoryRows.Clear();

        for (int i = 0; i < ActionCategories.Length; i++)
        {
            int idx = i;
            var label = new TextBlock
            {
                Text = ActionCategories[i].Name,
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                Foreground = UiPalette.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            };

            var row = new Border
            {
                Height = 22,
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 0, 7, 0),
                Margin = new Thickness(0, 0, 3, 3),
                Background = System.Windows.Media.Brushes.Transparent,
                Cursor = System.Windows.Input.Cursors.Hand,
                Child = label
            };

            row.MouseEnter += (_, _) =>
            {
                if (_selectedActionCategory != idx)
                    row.Background = TileHoverBg;
            };
            row.MouseLeave += (_, _) =>
            {
                if (_selectedActionCategory != idx)
                    row.Background = System.Windows.Media.Brushes.Transparent;
            };
            row.MouseLeftButtonDown += (_, _) => SelectActionCategory(idx);

            ActionCategoryPanel.Children.Add(row);
            _categoryRows.Add((row, label, idx));
        }

        InitCustomMouseComboPicker();
        BuildQuickComboChips();
        InitMacroEditorPickers();
        BuildStickActionButtons();
        SelectActionCategory(0);
    }

    private static bool IsStickAxisKey(string? key) =>
        string.Equals(key, "LeftStick", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, "RightStick", StringComparison.OrdinalIgnoreCase);

    private void BuildStickActionButtons()
    {
        if (StickActionTilesWrapPanel is null) return;
        StickActionTilesWrapPanel.Children.Clear();
        _stickActionTiles.Clear();

        foreach (var (label, action, hint) in ActionCatalog.StickActions)
        {
            var labelText = new TextBlock
            {
                Text = label,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiPalette.TextPrimary,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            };
            var hintText = new TextBlock
            {
                Text = hint,
                FontSize = 10.5,
                Foreground = UiPalette.TextMuted,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(0, 3, 0, 0)
            };
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
            stack.Children.Add(labelText);
            stack.Children.Add(hintText);

            var tile = new Border
            {
                Width = 166,
                Height = 56,
                Padding = new Thickness(12, 6, 12, 6),
                Margin = new Thickness(0, 0, 8, 8),
                CornerRadius = new CornerRadius(8),
                Background = TileIdleBg,
                BorderBrush = TileBorderBrush,
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand,
                Tag = action,
                Child = stack
            };

            string capturedAction = action;
            tile.MouseEnter += (_, _) => { if (!IsCurrentAction(capturedAction)) tile.Background = TileHoverBg; };
            tile.MouseLeave += (_, _) => { if (!IsCurrentAction(capturedAction)) tile.Background = TileIdleBg; };
            tile.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                if (ApplyMappingWithUndo(_selectedButton, capturedAction))
                    ShowToast($"已绑定：{_engine.Config.FormatActionLabelWithMacros(capturedAction)}");
                CloseActionPickerOverlay();
            };

            StickActionTilesWrapPanel.Children.Add(tile);
            _stickActionTiles.Add((tile, labelText, hintText, action));
        }
    }

    private void GoToFeelSettingsFromStick_Click(object sender, RoutedEventArgs e)
    {
        CloseActionPickerOverlay();
        OpenSettingsPage(1);
    }

    private void SetConfigCaptureModeUi(bool active, bool showToast)
    {
        if (_engine.IsConfigCaptureMode == active)
        {
            UpdateConfigCaptureButtonVisual(active);
            return;
        }

        _engine.SetConfigCaptureMode(active);
        _capturePrevButtons.Clear();
        _captureChordPeak.Clear();
        _captureFirstPressTick = 0;
        foreach (var b in _lastPressedSet) _capturePrevButtons.Add(b);
        if (_engine.LatestSnapshot is { } latestSnap)
        {
            _captureLeftStickActive = Math.Sqrt(latestSnap.LeftX * latestSnap.LeftX + latestSnap.LeftY * latestSnap.LeftY) > 0.65;
            _captureRightStickActive = Math.Sqrt(latestSnap.RightX * latestSnap.RightX + latestSnap.RightY * latestSnap.RightY) > 0.65;
        }
        else
        {
            _captureLeftStickActive = false;
            _captureRightStickActive = false;
        }
        UpdateConfigCaptureButtonVisual(active);

        if (showToast)
        {
            ShowToast(active
                ? "已暂停接管并进入选键模式：直接按手柄键或点击 3D 按键改键（Ctrl+点击选组合键）"
                : "已开启桌面接管：如需修改按键请前往「设置中心」或点击暂停接管");
        }
    }

    private void SyncCaptureModeWithTakeover(bool showToast)
    {
        bool isForeground = IsVisible && WindowState != WindowState.Minimized && IsActive;
        bool shouldCapture = isForeground && !_engine.IsSelfCheckMode && !_engine.IsTakeoverEnabled && (!IsOnSettingsPage || _activeInspectorTab == 0);
        SetConfigCaptureModeUi(shouldCapture, showToast: false);
        if (showToast)
        {
            ShowToast(!_engine.IsTakeoverEnabled
                ? "已暂停接管并进入选键模式：按手柄键或在 3D 模型点击/Ctrl多选配置"
                : "已开启桌面接管：如需改键请前往「设置中心」或暂停接管");
        }
    }

    private void UpdateConfigCaptureButtonVisual(bool active)
    {
        if (StageInteractionHintText is not null)
        {
            if (!_lastConnectedState)
            {
                StageInteractionHintText.Text = "未连接手柄：左键旋转 · 右键平移 · 滚轮缩放 · 点击或 Ctrl+点击预配置按键";
            }
            else
            {
                StageInteractionHintText.Text = active
                    ? "选键模式：左键旋转 · 右键平移 · 点击改键 · Ctrl+点击选组合键"
                    : "接管中：左键旋转 · 右键平移 · 滚轮缩放 · 暂停接管进入选键模式";
            }
        }
    }

    private void ProcessConfigCaptureSnapshot(EngineSnapshot snap, HashSet<string> pressedButtons)
    {
        if (!_engine.IsConfigCaptureMode || !snap.IsConnected)
            return;

        if (_isRecordingShortcut || _isRecordingMacroKey || _isRecordingComboKey || CustomModeDialogOverlay.Visibility == Visibility.Visible || SelfCheckOverlay.Visibility == Visibility.Visible || ComboEditorOverlay.Visibility == Visibility.Visible || MacroEditorOverlay.Visibility == Visibility.Visible)
        {
            _capturePrevButtons.Clear();
            _captureChordPeak.Clear();
            _captureFirstPressTick = 0;
            foreach (var b in pressedButtons) _capturePrevButtons.Add(b);
            return;
        }

        // 1. Track physical chord: accumulate peak simultaneous keys (1 = single-key focus, 2..4 = combo popup)
        long nowTick = Environment.TickCount64;
        if (pressedButtons.Count > 0)
        {
            if (_captureChordPeak.Count == 0)
                _captureFirstPressTick = nowTick;
            foreach (var btn in pressedButtons)
            {
                if (!_captureChordPeak.Any(k => string.Equals(k, btn, StringComparison.OrdinalIgnoreCase)) && _captureChordPeak.Count < ComboShortcutRule.MaxComboKeys)
                    _captureChordPeak.Add(btn);
            }
            // Live-focus the 3D camera onto the first pressed button immediately while user holds it
            if (_captureChordPeak.Count == 1 && !_capturePrevButtons.Contains(_captureChordPeak[0]))
                Stage3D.FocusButton(_captureChordPeak[0]);
        }
        else if (_captureChordPeak.Count > 0)
        {
            // Released cleanly: dispatch either Multi-Key Combo Editor (2..4 keys) or Single-Key Action Picker (1 key)
            var captured = _captureChordPeak.ToList();
            _captureChordPeak.Clear();
            _captureFirstPressTick = 0;
            _capturePrevButtons.Clear();

            if (captured.Count >= 2)
            {
                Stage3D.SetMultiSelectedButtons(captured, notify: false);
                SelectComboKeys(captured, openPopover: true);
            }
            else
            {
                SelectButton(captured[0], autoSwitchView: true, openPopoverTarget: Stage3D);
            }
            return;
        }

        _capturePrevButtons.Clear();
        foreach (var b in pressedButtons) _capturePrevButtons.Add(b);

        // 2. Detect left/right stick push (rising edge with hysteresis) when no digital buttons are held
        if (_captureChordPeak.Count > 0) return;

        double lMag = Math.Sqrt(snap.LeftX * snap.LeftX + snap.LeftY * snap.LeftY);
        double rMag = Math.Sqrt(snap.RightX * snap.RightX + snap.RightY * snap.RightY);
        string? triggeredStick = null;

        if (!_captureLeftStickActive && lMag > 0.65)
        {
            _captureLeftStickActive = true;
            triggeredStick = "LeftStick";
        }
        else if (_captureLeftStickActive && lMag < 0.30)
        {
            _captureLeftStickActive = false;
        }

        if (triggeredStick is null)
        {
            if (!_captureRightStickActive && rMag > 0.65)
            {
                _captureRightStickActive = true;
                triggeredStick = "RightStick";
            }
            else if (_captureRightStickActive && rMag < 0.30)
            {
                _captureRightStickActive = false;
            }
        }

        if (triggeredStick is not null)
        {
            SelectButton(triggeredStick, autoSwitchView: true, openPopoverTarget: Stage3D);
        }
    }

    private static readonly (string Token, string Label)[] CustomMouseActionOptions =
    [
        ("MouseLeft", "左键单击 (LMB)"),
        ("MouseDoubleClick", "双击左键 (2× LMB)"),
        ("MouseRight", "右键单击 (RMB)"),
        ("MouseRightDoubleClick", "双击右键 (2× RMB)"),
        ("MouseMiddle", "中键单击 (MMB)"),
        ("MouseMiddleDoubleClick", "双击中键 (2× MMB)"),
        ("MouseBack", "侧键后退 (X1)"),
        ("MouseForward", "侧键前进 (X2)"),
        ("MouseWheelUp", "向上滚轮 (Wheel ↑)"),
        ("MouseWheelDown", "向下滚轮 (Wheel ↓)"),
        ("Key:Enter", "Enter 回车"),
        ("Key:Space", "Space 空格"),
        ("Key:Tab", "Tab 切换"),
        ("Key:Escape", "Esc 取消/返回"),
        ("Key:Backspace", "Backspace 退格"),
        ("Key:Delete", "Delete 删除"),
        ("Key:Up", "↑ 方向上"),
        ("Key:Down", "↓ 方向下"),
        ("Key:Left", "← 方向左"),
        ("Key:Right", "→ 方向右"),
        ("Key:PageUp", "PageUp 上翻页"),
        ("Key:PageDown", "PageDown 下翻页"),
        ("Key:F2", "F2 重命名"),
        ("Key:F5", "F5 刷新"),
        ("Key:F11", "F11 全屏"),
        ("Key:F12", "F12 开发者工具")
    ];

    private static readonly (string Label, string Action)[] QuickComboChipPresets =
    [
        ("Ctrl+左键", "MouseCombo:Ctrl+MouseLeft"),
        ("Ctrl+滚轮↑", "MouseCombo:Ctrl+MouseWheelUp"),
        ("Ctrl+滚轮↓", "MouseCombo:Ctrl+MouseWheelDown"),
        ("Shift+滚轮↑", "MouseCombo:Shift+MouseWheelUp"),
        ("Shift+左键", "MouseCombo:Shift+MouseLeft")
    ];

    private void InitCustomMouseComboPicker()
    {
        if (CustomMouseActionCombo is null) return;
        CustomMouseActionCombo.Items.Clear();
        foreach (var (token, label) in CustomMouseActionOptions)
            CustomMouseActionCombo.Items.Add(new ComboBoxItem { Content = label, Tag = token });
        CustomMouseActionCombo.SelectedIndex = 0;
    }

    private void BuildQuickComboChips()
    {
        if (QuickComboChipsPanel is null) return;
        QuickComboChipsPanel.Children.Clear();
        foreach (var (label, action) in QuickComboChipPresets)
        {
            string capturedAction = action;
            var chip = new Border
            {
                Background = TileIdleBg,
                BorderBrush = TileBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(0, 0, 4, 3),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = $"一键绑定 {label}",
                Child = new TextBlock
                {
                    Text = label,
                    FontSize = 10,
                    FontWeight = FontWeights.Medium,
                    Foreground = UiPalette.TextSecondary
                }
            };
            chip.MouseEnter += (_, _) => chip.Background = TileHoverBg;
            chip.MouseLeave += (_, _) => chip.Background = TileIdleBg;
            chip.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                StopRecordingShortcut();
                ApplySelectedAction(capturedAction, closeAfterApply: true);
            };
            QuickComboChipsPanel.Children.Add(chip);
        }
    }

    private void ActionSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        string query = (ActionSearchBox?.Text ?? "").Trim();
        if (ActionSearchPlaceholder is not null)
            ActionSearchPlaceholder.Visibility = string.IsNullOrEmpty(query) ? Visibility.Visible : Visibility.Collapsed;
        if (ClearActionSearchBtn is not null)
            ClearActionSearchBtn.Visibility = string.IsNullOrEmpty(query) ? Visibility.Collapsed : Visibility.Visible;
        RenderActionPickerTiles();
    }

    private void ClearActionSearch_Click(object sender, RoutedEventArgs e)
    {
        ActionSearchBox.Text = "";
        ActionSearchBox.Focus();
    }

    private void SelectActionCategory(int index)
    {
        _selectedActionCategory = Math.Clamp(index, 0, ActionCategories.Length - 1);
        if (ActionSearchBox is not null && !string.IsNullOrEmpty(ActionSearchBox.Text))
            ActionSearchBox.Text = "";

        foreach (var (row, label, idx) in _categoryRows)
        {
            bool active = idx == _selectedActionCategory;
            row.Background = active ? CatActiveBg : System.Windows.Media.Brushes.Transparent;
            label.Foreground = active ? System.Windows.Media.Brushes.White : UiPalette.TextSecondary;
            label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium;
        }

        RenderActionPickerTiles();
    }

    private void RenderActionPickerTiles()
    {
        if (ActionTilesWrapPanel is null) return;
        string query = (ActionSearchBox?.Text ?? "").Trim();
        bool isSearching = !string.IsNullOrEmpty(query);

        if (MacroCategoryToolbar is not null)
            MacroCategoryToolbar.Visibility = (!isSearching && _selectedActionCategory == MacroCategoryIndex) ? Visibility.Visible : Visibility.Collapsed;

        ActionTilesWrapPanel.Children.Clear();
        _actionTiles.Clear();

        if (isSearching)
        {
            int hits = 0;
            for (int c = 0; c < MacroCategoryIndex; c++)
            {
                foreach (var (label, action, hint) in ActionCategories[c].Items)
                {
                    if (label.Contains(query, StringComparison.OrdinalIgnoreCase)
                        || hint.Contains(query, StringComparison.OrdinalIgnoreCase)
                        || action.Contains(query, StringComparison.OrdinalIgnoreCase))
                    {
                        AddStandardActionTile(label, action, hint);
                        hits++;
                    }
                }
            }
            foreach (var macro in _engine.Config.CustomMacros)
            {
                if (macro.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || macro.CompactHint.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || "宏".Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    AddMacroActionTile(macro);
                    hits++;
                }
            }
            if (hits == 0)
            {
                ActionTilesWrapPanel.Children.Add(new TextBlock
                {
                    Text = $"未找到匹配「{query}」的动作，可在下方直接录制自定义快捷键或新建宏",
                    FontSize = 12,
                    Foreground = UiPalette.TextMuted,
                    Margin = new Thickness(4, 16, 4, 16)
                });
            }
        }
        else if (_selectedActionCategory == MacroCategoryIndex)
        {
            if (_engine.Config.CustomMacros.Count == 0)
            {
                ActionTilesWrapPanel.Children.Add(new TextBlock
                {
                    Text = "暂无自定义宏，点击右上角「+ 新建宏」即可制作多步快捷键连招",
                    FontSize = 12,
                    Foreground = UiPalette.TextMuted,
                    Margin = new Thickness(4, 18, 4, 18)
                });
            }
            else
            {
                foreach (var macro in _engine.Config.CustomMacros)
                    AddMacroActionTile(macro);
            }
        }
        else
        {
            foreach (var (label, action, hint) in ActionCategories[_selectedActionCategory].Items)
                AddStandardActionTile(label, action, hint);
        }

        UpdateActionTileWidths();
        HighlightActiveQuickAction(GetCurrentActiveAction());
    }

    private void AddStandardActionTile(string label, string action, string hint)
    {
        var labelText = new TextBlock
        {
            Text = label,
            FontSize = 11,
            FontWeight = FontWeights.Medium,
            Foreground = UiPalette.TextPrimary,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var hintText = new TextBlock
        {
            Text = string.IsNullOrEmpty(hint) ? "动作" : hint,
            FontSize = 9.5,
            Foreground = UiPalette.TextMuted,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Margin = new Thickness(0, 1, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var stack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center
        };
        stack.Children.Add(labelText);
        stack.Children.Add(hintText);

        var tile = new Border
        {
            MinWidth = 86,
            Height = 36,
            Padding = new Thickness(5, 2, 5, 2),
            Margin = new Thickness(0, 0, 4, 4),
            CornerRadius = new CornerRadius(6),
            Background = TileIdleBg,
            BorderBrush = TileBorderBrush,
            BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = string.IsNullOrEmpty(hint) ? label : $"{label} ({hint})",
            Tag = action,
            Child = stack
        };

        string capturedAction = action;
        tile.MouseEnter += (_, _) =>
        {
            if (!IsCurrentAction(capturedAction))
                tile.Background = TileHoverBg;
        };
        tile.MouseLeave += (_, _) =>
        {
            if (!IsCurrentAction(capturedAction))
                tile.Background = TileIdleBg;
        };
        tile.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            StopRecordingShortcut();
            ApplySelectedAction(capturedAction, closeAfterApply: true);
        };

        ActionTilesWrapPanel.Children.Add(tile);
        _actionTiles.Add((tile, labelText, hintText, action));
    }

    private void AddMacroActionTile(MacroDefinition macro)
    {
        string action = macro.ActionToken;
        var labelText = new TextBlock
        {
            Text = macro.Name,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiPalette.TextPrimary,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var hintText = new TextBlock
        {
            Text = macro.CompactHint,
            FontSize = 10,
            Foreground = UiPalette.TextMuted,
            Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        textStack.Children.Add(labelText);
        textStack.Children.Add(hintText);

        var editBtn = new System.Windows.Controls.Button
        {
            Content = "✎",
            Style = (Style)FindResource("GhostTextButtonStyle"),
            FontSize = 12,
            Padding = new Thickness(6, 2, 6, 2),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = $"编辑宏「{macro.Name}」"
        };
        var capturedMacro = macro;
        editBtn.Click += (_, ev) =>
        {
            ev.Handled = true;
            OpenMacroEditor(capturedMacro, bindAfterSave: false);
        };

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(textStack, 0);
        Grid.SetColumn(editBtn, 1);
        row.Children.Add(textStack);
        row.Children.Add(editBtn);

        var tile = new Border
        {
            Width = 176,
            Height = 38,
            Padding = new Thickness(8, 3, 4, 3),
            Margin = new Thickness(0, 0, 4, 4),
            CornerRadius = new CornerRadius(6),
            Background = TileIdleBg,
            BorderBrush = TileBorderBrush,
            BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand,
            Tag = action,
            Child = row
        };

        tile.MouseEnter += (_, _) => { if (!IsCurrentAction(action)) tile.Background = TileHoverBg; };
        tile.MouseLeave += (_, _) => { if (!IsCurrentAction(action)) tile.Background = TileIdleBg; };
        tile.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            StopRecordingShortcut();
            ApplySelectedAction(action, closeAfterApply: true);
        };

        ActionTilesWrapPanel.Children.Add(tile);
        _actionTiles.Add((tile, labelText, hintText, action));
    }

    private ComboShortcutRule? FindExistingComboRule(IReadOnlyList<string> keys)
    {
        if (keys.Count < 2) return null;
        var probe = new ComboShortcutRule { Keys = [.. keys] };
        probe.NormalizeKeys();
        string sig = probe.CanonicalSignature;
        return _engine.Config.ComboShortcuts.FirstOrDefault(c =>
            string.Equals(c.CanonicalSignature, sig, StringComparison.OrdinalIgnoreCase));
    }

    private string? GetCurrentActiveAction()
    {
        if (IsComboMappingMode)
            return FindExistingComboRule(_selectedComboKeys)?.Action;
        _engine.Config.ButtonMappings.TryGetValue(_selectedButton, out var raw);
        return raw;
    }

    private bool IsCurrentAction(string action)
    {
        var raw = GetCurrentActiveAction();
        return string.Equals(action, raw, StringComparison.OrdinalIgnoreCase);
    }

    private string GetActionLabel(string buttonKey)
    {
        _engine.Config.ButtonMappings.TryGetValue(buttonKey, out var act);
        return _engine.Config.FormatActionLabelWithMacros(act);
    }

    private void SelectButton(string buttonKey, bool autoSwitchView = true, UIElement? openPopoverTarget = null)
    {
        StopRecordingShortcut();
        bool changed = _selectedButton != buttonKey || _selectedComboKeys.Count > 0;
        _selectedComboKeys.Clear();
        _selectedButton = buttonKey;
        if (IsOnSettingsPage && _activeInspectorTab != 2 && _activeInspectorTab != 3) SetActiveInspectorTab(0);
        if (_activeMappingGroup != "All")
        {
            var spec = HardwareKeys.FirstOrDefault(k => k.Key == buttonKey);
            if (spec is not null && !string.Equals(_activeMappingGroup, spec.GroupId, StringComparison.OrdinalIgnoreCase))
                SelectMappingGroup(spec.GroupId);
        }
        UpdateSelectedHeader();
        RefreshKeyStripStyles(new HashSet<string>());

        if (autoSwitchView)
            Stage3D.FocusButton(buttonKey);

        UpdatePresetEditabilityUi();
        UpdateActionTileWidths();

        if (openPopoverTarget != null && ActionPickerOverlay.Visibility != Visibility.Visible)
        {
            MotionHelper.OverlayOpen(ActionPickerOverlay, ActionPickerCardScale, ActionPickerCardSlide);
        }

        if (changed)
            MotionHelper.SlideFadeX(SelectedBtnHeader, SelectedHeaderSlide, 4, 110, 0.65);
    }

    private void SelectComboKeys(IReadOnlyList<string> keys, bool openPopover = true)
    {
        StopRecordingShortcut();
        _selectedComboKeys.Clear();
        foreach (var k in keys)
        {
            if (!string.IsNullOrWhiteSpace(k)
                && !_selectedComboKeys.Contains(k, StringComparer.OrdinalIgnoreCase)
                && _selectedComboKeys.Count < ComboShortcutRule.MaxComboKeys)
            {
                _selectedComboKeys.Add(k);
            }
        }

        if (_selectedComboKeys.Count == 1)
        {
            SelectButton(_selectedComboKeys[0], autoSwitchView: false, openPopoverTarget: openPopover ? Stage3D : null);
            return;
        }
        if (_selectedComboKeys.Count == 0)
        {
            CloseActionPickerOverlay();
            return;
        }

        UpdateSelectedHeader();
        UpdatePresetEditabilityUi();
        UpdateActionTileWidths();

        if (openPopover && ActionPickerOverlay.Visibility != Visibility.Visible)
        {
            MotionHelper.OverlayOpen(ActionPickerOverlay, ActionPickerCardScale, ActionPickerCardSlide);
        }
        MotionHelper.SlideFadeX(SelectedBtnHeader, SelectedHeaderSlide, 4, 110, 0.65);
    }

    private void CloseActionPickerOverlay()
    {
        StopRecordingShortcut();
        _selectedComboKeys.Clear();
        if (ActionPickerOverlay.Visibility == Visibility.Visible)
            MotionHelper.OverlayClose(ActionPickerOverlay, ActionPickerCardScale, ActionPickerCardSlide);
        if (!IsOnSettingsPage)
            Stage3D.ClearSelection(resetCamera: true);
    }

    private void CloseActionPicker_Click(object sender, RoutedEventArgs e) => CloseActionPickerOverlay();

    private void ActionPickerOverlay_BackdropClick(object sender, MouseButtonEventArgs e) => CloseActionPickerOverlay();

    private void FloatingCard_SwallowClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private void SwitchToDefaultCustom_Click(object sender, RoutedEventArgs e)
    {
        StopRecordingShortcut();
        _mappingUndoStack.Clear();
        string targetCustom = _engine.Config.CustomPresets.ContainsKey(AppConfig.DefaultCustomPresetName)
            ? AppConfig.DefaultCustomPresetName
            : _engine.Config.CustomPresets.Keys.FirstOrDefault() ?? AppConfig.DefaultCustomPresetName;
        lock (AppConfig.ConfigSyncRoot)
        {
            _engine.Config.ActivePreset = targetCustom;
            _engine.Config.ButtonMappings = _engine.Config.ResolvePresetMappings(targetCustom);
        }
        _engine.Config.Save();
        _engine.SyncActiveMappings();
        RebuildPresetSelectors();
        UpdatePresetEditabilityUi();
        RefreshAllCalloutLabels();
        RefreshConflictDetectionUi();
    }

    private void UpdateSelectedHeader()
    {
        string? raw;
        if (IsComboMappingMode)
        {
            var existingRule = FindExistingComboRule(_selectedComboKeys);
            raw = existingRule?.Action;
            string chord = string.Join(" + ", _selectedComboKeys.Select(ComboShortcutRule.FormatKeyShort));
            SelectedBtnTitle.Text = chord;
            SelectedBtnCurrentAction.Text = string.IsNullOrWhiteSpace(raw) ? "未绑定" : _engine.Config.FormatActionLabelWithMacros(raw);
            if (SelectedModeBadge is not null && SelectedModeBadgeText is not null)
            {
                SelectedModeBadge.Background = UiPalette.ActiveGreenBg;
                SelectedModeBadge.BorderBrush = UiPalette.ActiveGreenBorder;
                SelectedModeBadgeText.Foreground = UiPalette.EmeraldDarkText;
                SelectedModeBadgeText.Text = $"组合 {_selectedComboKeys.Count}/{ComboShortcutRule.MaxComboKeys}";
            }
            if (SelectedModeHintText is not null)
            {
                SelectedModeHintText.Text = _selectedComboKeys.Count < ComboShortcutRule.MaxComboKeys
                    ? "当前自动映射为组合键 · 可继续 Ctrl+点选至 4 键，点 × 减至 1 键切回单键"
                    : "已达 4 键上限 · 直接点下方动作立即绑定，点 × 可移除按键";
            }
            RebuildSelectedComboChips();
        }
        else
        {
            var spec = HardwareKeys.FirstOrDefault(c => c.Key == _selectedButton);
            string title = string.IsNullOrEmpty(_selectedButton) ? "未选择按键" : (spec?.DisplayName ?? _selectedButton);
            SelectedBtnTitle.Text = title;
            raw = null;
            if (!string.IsNullOrEmpty(_selectedButton))
                _engine.Config.ButtonMappings.TryGetValue(_selectedButton, out raw);
            string label = string.IsNullOrEmpty(_selectedButton) ? "点击手柄按键以配置" : _engine.Config.FormatActionLabelWithMacros(raw);
            SelectedBtnCurrentAction.Text = label;
            if (SelectedModeBadge is not null && SelectedModeBadgeText is not null)
            {
                SelectedModeBadge.Background = UiPalette.SlateSoftBg;
                SelectedModeBadge.BorderBrush = UiPalette.BorderHairline;
                SelectedModeBadgeText.Foreground = UiPalette.TextSecondary;
                SelectedModeBadgeText.Text = IsStickAxisKey(_selectedButton) ? "摇杆" : "单键";
            }
            if (SelectedComboChipsPanel is not null)
            {
                SelectedComboChipsPanel.Children.Clear();
                SelectedComboChipsPanel.Visibility = Visibility.Collapsed;
            }
            if (SelectedModeHintText is not null)
            {
                SelectedModeHintText.Text = IsStickAxisKey(_selectedButton)
                    ? "选择该摇杆推动时执行的功能"
                    : "按住 Ctrl 点选 3D 模型其他键，自动切换为 2~4 键组合映射";
            }
        }

        CustomKeyBox.Text = raw != null && raw.StartsWith("Key:", StringComparison.OrdinalIgnoreCase) ? raw[4..] : "";
        SyncMouseComboPickerFromAction(raw);
        HighlightActiveQuickAction(raw);
    }

    private void RebuildSelectedComboChips()
    {
        if (SelectedComboChipsPanel is null) return;
        SelectedComboChipsPanel.Children.Clear();
        if (!IsComboMappingMode)
        {
            SelectedComboChipsPanel.Visibility = Visibility.Collapsed;
            return;
        }

        SelectedComboChipsPanel.Visibility = Visibility.Visible;
        for (int i = 0; i < _selectedComboKeys.Count; i++)
        {
            if (i > 0)
            {
                SelectedComboChipsPanel.Children.Add(new TextBlock
                {
                    Text = "+",
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiPalette.TextMuted,
                    Margin = new Thickness(1, 0, 4, 2),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            string capturedKey = _selectedComboKeys[i];
            var inner = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            inner.Children.Add(new TextBlock
            {
                Text = ComboShortcutRule.FormatKeyShort(capturedKey),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiPalette.EmeraldDarkText,
                VerticalAlignment = VerticalAlignment.Center
            });
            var removeBtn = new TextBlock
            {
                Text = "×",
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = UiPalette.EmeraldDarkText,
                Margin = new Thickness(5, -1, 0, 0),
                Cursor = System.Windows.Input.Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = $"移除 {ComboShortcutRule.FormatKeyShort(capturedKey)}"
            };
            removeBtn.MouseLeftButtonDown += (_, ev) =>
            {
                ev.Handled = true;
                _selectedComboKeys.RemoveAll(k => string.Equals(k, capturedKey, StringComparison.OrdinalIgnoreCase));
                if (_selectedComboKeys.Count >= 2)
                {
                    Stage3D.SetMultiSelectedButtons(_selectedComboKeys, notify: false);
                    UpdateSelectedHeader();
                    UpdatePresetEditabilityUi();
                }
                else if (_selectedComboKeys.Count == 1)
                {
                    string remaining = _selectedComboKeys[0];
                    Stage3D.SetMultiSelectedButtons(Array.Empty<string>(), notify: false);
                    SelectButton(remaining, autoSwitchView: false, openPopoverTarget: Stage3D);
                }
                else
                {
                    CloseActionPickerOverlay();
                }
            };
            inner.Children.Add(removeBtn);
            SelectedComboChipsPanel.Children.Add(new Border
            {
                Background = UiPalette.ActiveGreenBg,
                BorderBrush = UiPalette.ActiveGreenBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(7, 2, 6, 2),
                Margin = new Thickness(0, 0, 3, 2),
                Child = inner
            });
        }
    }

    private void SyncMouseComboPickerFromAction(string? raw)
    {
        if (MouseModCtrlBtn is null || CustomMouseActionCombo is null) return;
        MouseModCtrlBtn.IsChecked = false;
        MouseModAltBtn.IsChecked = false;
        MouseModShiftBtn.IsChecked = false;
        MouseModWinBtn.IsChecked = false;

        if (string.IsNullOrWhiteSpace(raw)) return;
        string targetToken = raw;
        if (raw.StartsWith("MouseCombo:", StringComparison.OrdinalIgnoreCase))
        {
            var parts = raw[11..].Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length > 0)
            {
                targetToken = parts[^1];
                for (int i = 0; i < parts.Length - 1; i++)
                {
                    switch (parts[i].ToUpperInvariant())
                    {
                        case "CTRL" or "CONTROL": MouseModCtrlBtn.IsChecked = true; break;
                        case "ALT": MouseModAltBtn.IsChecked = true; break;
                        case "SHIFT": MouseModShiftBtn.IsChecked = true; break;
                        case "WIN" or "LWIN": MouseModWinBtn.IsChecked = true; break;
                    }
                }
            }
        }
        else if (raw.StartsWith("Key:", StringComparison.OrdinalIgnoreCase))
        {
            var parts = raw[4..].Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length > 0)
            {
                targetToken = $"Key:{parts[^1]}";
                for (int i = 0; i < parts.Length - 1; i++)
                {
                    switch (parts[i].ToUpperInvariant())
                    {
                        case "CTRL" or "CONTROL": MouseModCtrlBtn.IsChecked = true; break;
                        case "ALT": MouseModAltBtn.IsChecked = true; break;
                        case "SHIFT": MouseModShiftBtn.IsChecked = true; break;
                        case "WIN" or "LWIN": MouseModWinBtn.IsChecked = true; break;
                    }
                }
            }
        }
        for (int i = 0; i < CustomMouseActionCombo.Items.Count; i++)
        {
            if (CustomMouseActionCombo.Items[i] is ComboBoxItem item &&
                string.Equals(item.Tag as string, targetToken, StringComparison.OrdinalIgnoreCase))
            {
                CustomMouseActionCombo.SelectedIndex = i;
                break;
            }
        }
    }

    private void ApplyMouseCombo_Click(object sender, RoutedEventArgs e)
    {
        StopRecordingShortcut();
        if (CustomMouseActionCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string selectedToken)
            return;

        var mods = new List<string>(4);
        if (MouseModCtrlBtn.IsChecked == true) mods.Add("Ctrl");
        if (MouseModAltBtn.IsChecked == true) mods.Add("Alt");
        if (MouseModShiftBtn.IsChecked == true) mods.Add("Shift");
        if (MouseModWinBtn.IsChecked == true) mods.Add("Win");

        string action;
        if (selectedToken.StartsWith("Key:", StringComparison.OrdinalIgnoreCase))
        {
            string keyName = selectedToken[4..];
            action = mods.Count == 0
                ? $"Key:{keyName}"
                : $"Key:{string.Join("+", mods)}+{keyName}";
        }
        else
        {
            action = mods.Count == 0
                ? selectedToken
                : $"MouseCombo:{string.Join("+", mods)}+{selectedToken}";
        }

        ApplySelectedAction(action, closeAfterApply: true);
    }

    private void HighlightActiveQuickAction(string? activeAction)
    {
        foreach (var (tile, label, hint, action) in _actionTiles)
        {
            bool isCurrent = string.Equals(action, activeAction, StringComparison.OrdinalIgnoreCase);
            tile.Background = isCurrent ? UiPalette.ActiveGreenBg : TileIdleBg;
            tile.BorderBrush = isCurrent ? UiPalette.ActiveGreen : TileBorderBrush;
            label.Foreground = isCurrent ? UiPalette.EmeraldDarkText : UiPalette.TextPrimary;
            label.FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Medium;
            hint.Foreground = isCurrent ? UiPalette.EmeraldDarkText : UiPalette.TextMuted;
        }
        foreach (var (tile, label, hint, action) in _stickActionTiles)
        {
            bool isCurrent = string.Equals(action, activeAction, StringComparison.OrdinalIgnoreCase);
            tile.Background = isCurrent ? UiPalette.ActiveGreenBg : TileIdleBg;
            tile.BorderBrush = isCurrent ? UiPalette.ActiveGreen : TileBorderBrush;
            label.Foreground = isCurrent ? UiPalette.EmeraldDarkText : UiPalette.TextPrimary;
            hint.Foreground = isCurrent ? UiPalette.EmeraldDarkText : UiPalette.TextMuted;
        }
    }

    private void ClearSelectedMapping_Click(object sender, RoutedEventArgs e)
    {
        StopRecordingShortcut();
        ApplySelectedAction("None", closeAfterApply: true);
    }

    private void ApplySelectedAction(string newAction, bool closeAfterApply)
    {
        if (IsComboMappingMode)
        {
            var keysSnapshot = _selectedComboKeys.ToList();
            var probe = new ComboShortcutRule { Keys = [.. keysSnapshot] };
            probe.NormalizeKeys();
            string sig = probe.CanonicalSignature;
            string chordDisplay = probe.DisplayChord;

            if (string.IsNullOrWhiteSpace(newAction) || string.Equals(newAction, "None", StringComparison.OrdinalIgnoreCase))
            {
                int removed;
                lock (AppConfig.ConfigSyncRoot)
                {
                    removed = _engine.Config.ComboShortcuts.RemoveAll(c =>
                        string.Equals(c.CanonicalSignature, sig, StringComparison.OrdinalIgnoreCase));
                }
                if (removed > 0)
                {
                    _engine.Config.Save();
                    _engine.SyncActiveMappings();
                    RefreshComboShortcutsUi();
                    RefreshConflictDetectionUi();
                    ShowToast($"已清空组合键 {chordDisplay}");
                }
            }
            else
            {
                var rule = new ComboShortcutRule
                {
                    Keys = [.. keysSnapshot],
                    ModifierKey = keysSnapshot[0],
                    TriggerKey = keysSnapshot[^1],
                    Action = newAction,
                    Enabled = true
                };
                rule.NormalizeKeys();
                lock (AppConfig.ConfigSyncRoot)
                {
                    _engine.Config.ComboShortcuts.RemoveAll(c =>
                        string.Equals(c.CanonicalSignature, sig, StringComparison.OrdinalIgnoreCase));
                    _engine.Config.ComboShortcuts.Add(rule);
                }
                _engine.Config.Save();
                _engine.SyncActiveMappings();
                RefreshComboShortcutsUi();
                RefreshConflictDetectionUi();
                ShowToast($"已绑定组合键 {rule.DisplayChord} → {_engine.Config.FormatActionLabelWithMacros(rule.Action)}");
            }

            if (closeAfterApply)
                CloseActionPickerOverlay();
            else
                UpdateSelectedHeader();
            return;
        }

        bool applied = ApplyMappingWithUndo(_selectedButton, newAction);
        if (applied && !string.Equals(newAction, "None", StringComparison.OrdinalIgnoreCase))
            ShowToast($"已绑定：{_engine.Config.FormatActionLabelWithMacros(newAction)}");
        if (closeAfterApply)
            CloseActionPickerOverlay();
        else
            UpdateSelectedHeader();
    }

    private const string PresetActionCreateTag = "__ACTION_CREATE__";
    private const string PresetActionRenameTag = "__ACTION_RENAME__";

    private void RebuildPresetSelectors()
    {
        bool prevLoading = _isLoadingUi;
        _isLoadingUi = true;

        var allNames = _engine.Config.GetAllPresetNames();
        PresetCombo.Items.Clear();

        var builtInTpl = (DataTemplate)FindResource("BuiltInPresetItemTemplate");
        var customTpl = (DataTemplate)FindResource("CustomPresetItemTemplate");
        foreach (string name in allNames)
        {
            bool isBuiltIn = PresetCatalog.IsBuiltInPreset(name);
            PresetCombo.Items.Add(new ComboBoxItem
            {
                Content = name,
                Tag = name,
                ContentTemplate = isBuiltIn ? builtInTpl : customTpl,
                ToolTip = isBuiltIn ? "内置预设（只读）" : "自定义模式（可自由编辑）"
            });
        }

        // Subtle hairline separator between mode list and create/rename actions.
        PresetCombo.Items.Add(new ComboBoxItem
        {
            IsEnabled = false,
            Height = 7,
            Padding = new Thickness(6, 3, 6, 3),
            Content = new Border { Height = 1, Background = UiPalette.BorderHairline, HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch }
        });

        // Action items live cleanly inside the mode dropdown instead of cluttering the toolbar.
        PresetCombo.Items.Add(new ComboBoxItem
        {
            Content = "+ 新建自定义模式",
            Tag = PresetActionCreateTag,
            Foreground = UiPalette.ActiveGreen,
            FontWeight = FontWeights.SemiBold
        });
        if (!_engine.Config.IsActivePresetBuiltIn)
        {
            PresetCombo.Items.Add(new ComboBoxItem
            {
                Content = "重命名当前模式",
                Tag = PresetActionRenameTag,
                Foreground = UiPalette.TextSecondary
            });
        }

        RestorePresetComboSelection();
        _isLoadingUi = prevLoading;
    }

    private void RestorePresetComboSelection()
    {
        foreach (ComboBoxItem item in PresetCombo.Items)
        {
            if (string.Equals(item.Tag as string, _engine.Config.ActivePreset, StringComparison.OrdinalIgnoreCase))
            {
                PresetCombo.SelectedItem = item;
                return;
            }
        }
        if (PresetCombo.Items.Count > 0)
            PresetCombo.SelectedIndex = 0;
    }

    private void UpdatePresetEditabilityUi()
    {
        bool isBuiltIn = _engine.Config.IsActivePresetBuiltIn;
        bool isCombo = IsComboMappingMode;
        bool isStick = !isCombo && IsStickAxisKey(_selectedButton);
        string active = _engine.Config.ActivePreset;

        SettingsRenameCustomBtn.IsEnabled = !isBuiltIn;
        // Global combo shortcuts remain editable even while a built-in single-key preset is active
        PresetReadOnlyPanel.Visibility = (!isCombo && isBuiltIn) ? Visibility.Visible : Visibility.Collapsed;
        StickEditPanel.Visibility = (!isCombo && !isBuiltIn && isStick) ? Visibility.Visible : Visibility.Collapsed;
        PopoverEditPanel.Visibility = (isCombo || (!isBuiltIn && !isStick)) ? Visibility.Visible : Visibility.Collapsed;
        ClearMappingBtn.Visibility = (isCombo || !isBuiltIn) ? Visibility.Visible : Visibility.Collapsed;
        DeleteCustomPresetBtn.IsEnabled = !isBuiltIn && _engine.Config.CustomPresets.Count > 1;

        if (isBuiltIn)
        {
            PresetReadOnlyHint.Text = $"「{active}」为内置预设（只读），不可直接修改";
            CloneAndEditBtn.Content = $"基于「{active}」新建自定义模式";
        }
    }

    private void CloneAndEditPreset_Click(object sender, RoutedEventArgs e)
    {
        OpenCreateCustomModeDialog(_engine.Config.ActivePreset);
    }

    private void OpenCreateCustomMode_Click(object sender, RoutedEventArgs e)
    {
        OpenCreateCustomModeDialog(_engine.Config.ActivePreset);
    }

    private void OpenCreateCustomModeDialog(string basePresetName)
    {
        StopRecordingShortcut();
        ActionPickerOverlay.Visibility = Visibility.Collapsed;
        _customModeDialogIsRename = false;
        CustomModeDialogTitle.Text = "新建自定义模式";
        CustomModeDialogHint.Text = "输入自定义模式名称（如：剪映剪辑、PS修图、浏览器摸鱼），并选择基础按键模板。";
        CustomModeBaseRow.Visibility = Visibility.Visible;
        CustomModeErrorText.Visibility = Visibility.Collapsed;
        CustomModeConfirmBtn.Content = "创建并切换";

        CustomModeBaseCombo.Items.Clear();
        foreach (string name in _engine.Config.GetAllPresetNames())
            CustomModeBaseCombo.Items.Add(new ComboBoxItem { Content = name });
        foreach (ComboBoxItem item in CustomModeBaseCombo.Items)
        {
            if (string.Equals(item.Content?.ToString(), basePresetName, StringComparison.OrdinalIgnoreCase))
            {
                CustomModeBaseCombo.SelectedItem = item;
                break;
            }
        }
        if (CustomModeBaseCombo.SelectedIndex < 0 && CustomModeBaseCombo.Items.Count > 0)
            CustomModeBaseCombo.SelectedIndex = 0;

        CustomModeNameBox.Text = $"自定义 · {basePresetName}";
        MotionHelper.OverlayOpen(CustomModeDialogOverlay, CustomModeCardScale, CustomModeCardSlide);
        CustomModeNameBox.Focus();
        CustomModeNameBox.SelectAll();
    }

    private void OpenRenameCustomMode_Click(object sender, RoutedEventArgs e)
    {
        if (_engine.Config.IsActivePresetBuiltIn) return;
        StopRecordingShortcut();
        ActionPickerOverlay.Visibility = Visibility.Collapsed;
        _customModeDialogIsRename = true;
        CustomModeDialogTitle.Text = "重命名自定义模式";
        CustomModeDialogHint.Text = $"将「{_engine.Config.ActivePreset}」修改为新的自定义名称。";
        CustomModeBaseRow.Visibility = Visibility.Collapsed;
        CustomModeErrorText.Visibility = Visibility.Collapsed;
        CustomModeConfirmBtn.Content = "保存名称";
        CustomModeNameBox.Text = _engine.Config.ActivePreset;
        MotionHelper.OverlayOpen(CustomModeDialogOverlay, CustomModeCardScale, CustomModeCardSlide);
        CustomModeNameBox.Focus();
        CustomModeNameBox.SelectAll();
    }

    private void ConfirmCustomModeDialog_Click(object sender, RoutedEventArgs e)
    {
        string rawName = CustomModeNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(rawName))
        {
            ShowCustomModeDialogError("请输入自定义模式名称");
            return;
        }
        if (PresetCatalog.IsBuiltInPreset(rawName))
        {
            ShowCustomModeDialogError($"「{rawName}」为系统内置预设名，请换一个自定义名称");
            return;
        }

        if (_customModeDialogIsRename)
        {
            string prevName = _engine.Config.ActivePreset;
            bool renamed;
            string resolvedName;
            lock (AppConfig.ConfigSyncRoot)
                renamed = _engine.Config.RenameCustomPreset(prevName, rawName, out resolvedName);
            if (!renamed)
            {
                ShowCustomModeDialogError($"名称「{rawName}」已存在，请使用其他名称");
                return;
            }
            if (string.Equals(prevName, resolvedName, StringComparison.Ordinal))
            {
                CustomModeDialogOverlay.Visibility = Visibility.Collapsed;
                return;
            }
            _engine.Config.Save();
            _engine.SyncActiveMappings();
            RebuildPresetSelectors();
            UpdatePresetEditabilityUi();
            RefreshAllCalloutLabels();
            RefreshConflictDetectionUi();
            CustomModeDialogOverlay.Visibility = Visibility.Collapsed;
            ShowToast($"已重命名为「{resolvedName}」");
        }
        else
        {
            string baseName = (CustomModeBaseCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? _engine.Config.ActivePreset;
            _mappingUndoStack.Clear();
            string created;
            lock (AppConfig.ConfigSyncRoot)
                created = _engine.Config.CreateCustomPresetFrom(baseName, rawName);
            _engine.Config.Save();
            _engine.SyncActiveMappings();
            RebuildPresetSelectors();
            UpdatePresetEditabilityUi();
            RefreshAllCalloutLabels();
            RefreshConflictDetectionUi();
            CustomModeDialogOverlay.Visibility = Visibility.Collapsed;
            ShowToast($"已创建自定义模式「{created}」");
        }
    }

    private void ShowCustomModeDialogError(string message)
    {
        CustomModeErrorText.Text = message;
        CustomModeErrorText.Visibility = Visibility.Visible;
        CustomModeNameBox.Focus();
    }

    private void CloseCustomModeDialog_Click(object sender, RoutedEventArgs e)
    {
        MotionHelper.OverlayClose(CustomModeDialogOverlay, CustomModeCardScale, CustomModeCardSlide);
    }

    private void CustomModeDialogOverlay_BackdropClick(object sender, MouseButtonEventArgs e)
    {
        MotionHelper.OverlayClose(CustomModeDialogOverlay, CustomModeCardScale, CustomModeCardSlide);
    }

    private void CustomModeNameBox_KeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            ConfirmCustomModeDialog_Click(sender, e);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CustomModeDialogOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private void DeleteCustomPreset_Click(object sender, RoutedEventArgs e)
    {
        StopRecordingShortcut();
        bool deleted;
        lock (AppConfig.ConfigSyncRoot)
            deleted = _engine.Config.DeleteCustomPreset(_engine.Config.ActivePreset);
        if (deleted)
        {
            _mappingUndoStack.Clear();
            _engine.Config.Save();
            _engine.SyncActiveMappings();
            RebuildPresetSelectors();
            UpdatePresetEditabilityUi();
            RefreshAllCalloutLabels();
            RefreshConflictDetectionUi();
            ActionPickerOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private bool ApplyMappingWithUndo(string buttonKey, string newAction)
    {
        if (string.IsNullOrWhiteSpace(buttonKey) || _engine.Config.IsActivePresetBuiltIn)
            return false;

        bool changed = false;
        lock (AppConfig.ConfigSyncRoot)
        {
            _engine.Config.ButtonMappings.TryGetValue(buttonKey, out var prev);
            if (!string.Equals(prev, newAction, StringComparison.OrdinalIgnoreCase))
            {
                _mappingUndoStack.Push((buttonKey, prev ?? "None"));
                _engine.Config.ButtonMappings[buttonKey] = newAction;
                if (_engine.Config.CustomPresets.TryGetValue(_engine.Config.ActivePreset, out var customMap))
                    customMap[buttonKey] = newAction;
                changed = true;
            }
        }
        if (changed)
        {
            _engine.Config.Save();
            _engine.SyncActiveMappings();
            RefreshAllCalloutLabels();
            RefreshConflictDetectionUi();
        }
        return changed;
    }

    private void RecordShortcutBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isRecordingShortcut)
        {
            StopRecordingShortcut();
            return;
        }

        _isRecordingShortcut = true;
        RecordShortcutBtn.Content = "请按键...";
        RecordHintText.Text = "等待键盘输入 (Esc 取消)";
        RecordHintText.Foreground = UiPalette.ActiveGreen;
    }

    private void StopRecordingShortcut()
    {
        if (!_isRecordingShortcut) return;
        _isRecordingShortcut = false;
        RecordShortcutBtn.Content = "录制";
        RecordHintText.Text = "自定义快捷键";
        RecordHintText.Foreground = UiPalette.TextMuted;
    }

    private void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (!_isRecordingShortcut && !_isRecordingMacroKey && !_isRecordingComboKey)
        {
            if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
            {
                if (ComboEditorOverlay.Visibility == Visibility.Visible)
                {
                    CloseComboEditor_Click(sender, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                }
                if (MacroEditorOverlay.Visibility == Visibility.Visible)
                {
                    CloseMacroEditor_Click(sender, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                }
                if (SelfCheckOverlay.Visibility == Visibility.Visible)
                {
                    CloseSelfCheck_Click(sender, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                }
                if (ActionPickerOverlay.Visibility == Visibility.Visible)
                {
                    CloseActionPicker_Click(sender, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                }
                if (CustomModeDialogOverlay.Visibility == Visibility.Visible)
                {
                    CloseCustomModeDialog_Click(sender, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                }
                if (IsOnSettingsPage &&
                    Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase &&
                    !IsFocusInsideOpenComboBox(Keyboard.FocusedElement as DependencyObject))
                {
                    ReturnToMainStage();
                    e.Handled = true;
                    return;
                }
            }

            bool anyOverlayOpen = ActionPickerOverlay.Visibility == Visibility.Visible
                || CustomModeDialogOverlay.Visibility == Visibility.Visible
                || SelfCheckOverlay.Visibility == Visibility.Visible
                || MacroEditorOverlay.Visibility == Visibility.Visible
                || ComboEditorOverlay.Visibility == Visibility.Visible;

            if (!anyOverlayOpen &&
                !_engine.Config.IsActivePresetBuiltIn &&
                e.Key == Key.Z &&
                Keyboard.Modifiers == ModifierKeys.Control &&
                Keyboard.FocusedElement is not System.Windows.Controls.TextBox &&
                _mappingUndoStack.Count > 0)
            {
                var (btnKey, prevAction) = _mappingUndoStack.Pop();
                lock (AppConfig.ConfigSyncRoot)
                {
                    _engine.Config.ButtonMappings[btnKey] = prevAction;
                    if (_engine.Config.CustomPresets.TryGetValue(_engine.Config.ActivePreset, out var customMap))
                        customMap[btnKey] = prevAction;
                }
                _engine.Config.Save();
                _engine.SyncActiveMappings();
                SelectButton(btnKey, autoSwitchView: true);
                RefreshAllCalloutLabels();
                RefreshConflictDetectionUi();
                ShowToast($"已撤销 {btnKey} 按键映射");
                e.Handled = true;
            }
            return;
        }

        e.Handled = true;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;

        if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            StopRecordingShortcut();
            StopRecordingMacroKey();
            StopRecordingComboKey();
            return;
        }

        var parts = new List<string>();
        var mods = Keyboard.Modifiers;
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");

        string? keyName = FormatWpfKeyName(key);
        if (string.IsNullOrEmpty(keyName)) return;

        parts.Add(keyName);
        string combo = string.Join("+", parts);

        if (_isRecordingComboKey)
        {
            ApplyRecordedComboKey(combo);
            return;
        }

        if (_isRecordingMacroKey)
        {
            MacroKeyInputBox.Text = combo;
            StopRecordingMacroKey();
            return;
        }

        CustomKeyBox.Text = combo;
        StopRecordingShortcut();
        ApplySelectedAction($"Key:{combo}", closeAfterApply: false);
    }

    private static bool IsFocusInsideOpenComboBox(DependencyObject? element)
    {
        DependencyObject? cur = element;
        while (cur is not null)
        {
            if (cur is System.Windows.Controls.ComboBox cb && cb.IsDropDownOpen)
                return true;
            cur = VisualTreeHelper.GetParent(cur) ?? LogicalTreeHelper.GetParent(cur);
        }
        return false;
    }

    private static string? FormatWpfKeyName(Key key)
    {
        if (key >= Key.A && key <= Key.Z) return key.ToString();
        if (key >= Key.D0 && key <= Key.D9) return ((char)('0' + (key - Key.D0))).ToString();
        if (key >= Key.F1 && key <= Key.F24) return key.ToString();
        if (key >= Key.NumPad0 && key <= Key.NumPad9) return $"NumPad{key - Key.NumPad0}";

        return key switch
        {
            Key.Enter or Key.Return => "Enter",
            Key.Escape => "Escape",
            Key.Tab => "Tab",
            Key.Space => "Space",
            Key.Back => "Backspace",
            Key.Delete => "Delete",
            Key.Insert => "Insert",
            Key.Snapshot => "PrintScreen",
            Key.CapsLock => "CapsLock",
            Key.NumLock => "NumLock",
            Key.Scroll => "ScrollLock",
            Key.Pause => "Pause",
            Key.Apps => "Apps",
            Key.Up => "Up",
            Key.Down => "Down",
            Key.Left => "Left",
            Key.Right => "Right",
            Key.PageUp => "PageUp",
            Key.PageDown => "PageDown",
            Key.Home => "Home",
            Key.End => "End",
            Key.Add => "Add",
            Key.Subtract => "Subtract",
            Key.Multiply => "Multiply",
            Key.Divide => "Divide",
            Key.Decimal => "Decimal",
            Key.OemPlus => "OemPlus",
            Key.OemMinus => "OemMinus",
            Key.OemPeriod => "OemPeriod",
            Key.OemComma => "OemComma",
            Key.OemQuestion => "Oem2",
            Key.OemSemicolon => "Oem1",
            Key.OemOpenBrackets => "Oem4",
            Key.OemPipe or Key.Oem5 => "Oem5",
            Key.OemCloseBrackets => "Oem6",
            Key.OemQuotes => "Oem7",
            Key.OemTilde => "Oem3",
            Key.BrowserBack => "BrowserBack",
            Key.BrowserForward => "BrowserForward",
            Key.VolumeUp => "VolumeUp",
            Key.VolumeDown => "VolumeDown",
            Key.VolumeMute => "VolumeMute",
            Key.MediaPlayPause => "MediaPlayPause",
            Key.MediaNextTrack => "MediaNextTrack",
            Key.MediaPreviousTrack => "MediaPrevTrack",
            _ => null
        };
    }

    private void ApplyCustomKey_Click(object sender, RoutedEventArgs e)
    {
        StopRecordingShortcut();
        string raw = CustomKeyBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(raw) && !JoyDesk.Core.InputInjector.IsValidKeyCombo(raw))
        {
            ShowToast("无法识别的快捷键格式，请点击「录制」或输入如 Ctrl+Shift+T");
            CustomKeyBox.Focus();
            return;
        }
        ApplySelectedAction(string.IsNullOrWhiteSpace(raw) ? "None" : $"Key:{raw}", closeAfterApply: true);
    }

    private void PresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingUi) return;
        if (PresetCombo.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            if (tag == PresetActionCreateTag)
            {
                _isLoadingUi = true;
                RestorePresetComboSelection();
                _isLoadingUi = false;
                OpenCreateCustomModeDialog(_engine.Config.ActivePreset);
                return;
            }
            if (tag == PresetActionRenameTag)
            {
                _isLoadingUi = true;
                RestorePresetComboSelection();
                _isLoadingUi = false;
                OpenRenameCustomMode_Click(sender, new RoutedEventArgs());
                return;
            }

            _mappingUndoStack.Clear();
            lock (AppConfig.ConfigSyncRoot)
            {
                _engine.Config.ActivePreset = tag;
                _engine.Config.ButtonMappings = _engine.Config.ResolvePresetMappings(tag);
            }
            _engine.Config.Save();
            _engine.SyncActiveMappings();
            RebuildPresetSelectors();
            UpdatePresetEditabilityUi();
            RefreshAllCalloutLabels();
            RefreshConflictDetectionUi();
        }
    }
}
