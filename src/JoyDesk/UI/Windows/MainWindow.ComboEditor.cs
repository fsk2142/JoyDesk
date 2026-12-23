using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Effects;
using JoyDesk.Core;
using JoyDesk.Models;
using JoyDesk.UI.Helpers;
using WpfButton = System.Windows.Controls.Button;

namespace JoyDesk;

/// <summary>
/// Floating blurred-backdrop modal for creating and editing flexible 2..4-key &amp; stick-direction
/// controller combo shortcuts, supporting controller chord recording, grouped mouse dropdowns,
/// categorized action presets (mouse / keyboard / Windows / browser / media / macros),
/// and direct keyboard shortcut recording in any order.
/// </summary>
public partial class MainWindow
{
    private static readonly (string GroupName, (string Key, string Label)[] Items)[] ComboKeyGroups =
    [
        ("肩键与扳机", [
            ("L", "L 肩键"),
            ("ZL", "ZL 扳机"),
            ("R", "R 肩键"),
            ("ZR", "ZR 扳机")
        ]),
        ("左摇杆方向", [
            ("LStickUp", "左摇杆 ↑ (上推)"),
            ("LStickDown", "左摇杆 ↓ (下推)"),
            ("LStickLeft", "左摇杆 ← (左推)"),
            ("LStickRight", "左摇杆 → (右推)")
        ]),
        ("右摇杆方向", [
            ("RStickUp", "右摇杆 ↑ (上推)"),
            ("RStickDown", "右摇杆 ↓ (下推)"),
            ("RStickLeft", "右摇杆 ← (左推)"),
            ("RStickRight", "右摇杆 → (右推)")
        ]),
        ("右侧动作键", [
            ("A", "A 键"),
            ("B", "B 键"),
            ("X", "X 键"),
            ("Y", "Y 键")
        ]),
        ("十字方向键", [
            ("DpadUp", "↑ 方向上"),
            ("DpadDown", "↓ 方向下"),
            ("DpadLeft", "← 方向左"),
            ("DpadRight", "→ 方向右")
        ]),
        ("功能与按压键", [
            ("Minus", "− 减号键"),
            ("Plus", "+ 加号键"),
            ("Home", "Home 键"),
            ("Capture", "截图键"),
            ("LStick", "L3 左摇杆按压"),
            ("RStick", "R3 右摇杆按压")
        ])
    ];

    private static readonly (string Id, string Label)[] ComboActionCategories =
    [
        ("all", "全部功能"),
        ("combo_presets", "键鼠组合"),
        ("efficiency", "开发与效率"),
        ("mouse", "鼠标动作"),
        ("keyboard", "办公与键盘"),
        ("windows", "Windows 系统"),
        ("browser", "窗口与浏览器"),
        ("media", "媒体与阅读"),
        ("macros", "我的宏")
    ];

    private ComboShortcutRule? _editingComboRule;
    private readonly List<string> _draftComboKeys = new(ComboShortcutRule.MaxComboKeys);
    private string _draftComboAction = "";
    private string _activeComboActionCategory = "all";
    private string _comboActionSearchQuery = "";
    private bool _isCapturingComboChord;
    private bool _comboCaptureSawMulti;
    private bool _isRecordingComboKey;

    private void SetWorkspaceBlur(bool blurred)
    {
        if (MainWorkspaceLayer is null) return;
        MainWorkspaceLayer.Effect = blurred
            ? new BlurEffect { Radius = 9, RenderingBias = RenderingBias.Performance }
            : null;
    }

    private void InitComboEditorControls()
    {
        if (ComboKeyGroupCombo is null || ComboActionCategoryPanel is null) return;

        ComboKeyGroupCombo.Items.Clear();
        for (int i = 0; i < ComboKeyGroups.Length; i++)
            ComboKeyGroupCombo.Items.Add(new ComboBoxItem { Content = ComboKeyGroups[i].GroupName, Tag = i });
        ComboKeyGroupCombo.SelectedIndex = 0;
        PopulateComboKeyOptionsForGroup(0);

        BuildComboActionCategoryPills();
        RenderComboActionCategoryItems();
    }

    private void PopulateComboKeyOptionsForGroup(int groupIndex)
    {
        if (ComboKeyOptionCombo is null) return;
        ComboKeyOptionCombo.Items.Clear();
        if (groupIndex < 0 || groupIndex >= ComboKeyGroups.Length) return;
        foreach (var (key, label) in ComboKeyGroups[groupIndex].Items)
            ComboKeyOptionCombo.Items.Add(new ComboBoxItem { Content = label, Tag = key });
        if (ComboKeyOptionCombo.Items.Count > 0)
            ComboKeyOptionCombo.SelectedIndex = 0;
    }

    private void ComboKeyGroupCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ComboKeyGroupCombo?.SelectedItem is ComboBoxItem ci && ci.Tag is int idx)
            PopulateComboKeyOptionsForGroup(idx);
    }

    private void BuildComboActionCategoryPills()
    {
        if (ComboActionCategoryPanel is null) return;
        ComboActionCategoryPanel.Children.Clear();

        foreach (var (id, label) in ComboActionCategories)
        {
            string catId = id;
            bool selected = string.Equals(_activeComboActionCategory, catId, StringComparison.OrdinalIgnoreCase);
            var btn = new WpfButton
            {
                Content = label,
                Tag = catId,
                Height = 26,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 6, 4),
                FontSize = 11.5,
                FontWeight = selected ? FontWeights.SemiBold : FontWeights.Medium,
                Cursor = System.Windows.Input.Cursors.Hand,
                Style = (Style)FindResource("SecondaryButtonStyle"),
                Background = selected ? UiPalette.ActiveGreenBg : UiPalette.White,
                BorderBrush = selected ? UiPalette.ActiveGreen : UiPalette.BorderHairline,
                Foreground = selected ? UiPalette.EmeraldDarkText : UiPalette.TextSecondary
            };
            btn.Click += (_, _) =>
            {
                _activeComboActionCategory = catId;
                BuildComboActionCategoryPills();
                RenderComboActionCategoryItems();
            };
            ComboActionCategoryPanel.Children.Add(btn);
        }
    }

    private void ComboActionSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _comboActionSearchQuery = ComboActionSearchBox?.Text?.Trim() ?? "";
        RenderComboActionCategoryItems();
    }

    private IEnumerable<(string Label, string Action, string Hint)> GetAllComboBuiltInActions()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<(string Label, string Action, string Hint)>[] groups =
        [
            ActionCatalog.ComboPresetActions,
            ActionCatalog.EfficiencyActions,
            ActionCatalog.MouseActions.Where(a => !a.Action.Equals("None", StringComparison.OrdinalIgnoreCase)),
            ActionCatalog.KeyboardActions,
            ActionCatalog.WindowsActions,
            ActionCatalog.BrowserActions,
            ActionCatalog.MediaActions
        ];
        foreach (var g in groups)
        {
            foreach (var item in g)
            {
                if (seen.Add(item.Action))
                    yield return item;
            }
        }
    }

    private void RenderComboActionCategoryItems()
    {
        if (ComboActionItemsPanel is null) return;
        ComboActionItemsPanel.Children.Clear();

        bool hasQuery = !string.IsNullOrWhiteSpace(_comboActionSearchQuery);
        string q = _comboActionSearchQuery;

        if (!hasQuery && _activeComboActionCategory == "macros")
        {
            var macros = _engine?.Config?.CustomMacros;
            if (macros is { Count: > 0 })
            {
                foreach (var m in macros)
                {
                    string token = m.ActionToken;
                    AddComboActionOptionPill(m.Name, $"{m.Steps.Count} 步宏", token);
                }
            }
            else
            {
                ComboActionItemsPanel.Children.Add(new TextBlock
                {
                    Text = "暂无自定义宏，可在按键映射的「自定义宏」分组中新建后直接选用。",
                    FontSize = 11.5,
                    Foreground = UiPalette.TextMuted,
                    Margin = new Thickness(4, 6, 4, 6)
                });
            }
            return;
        }

        IEnumerable<(string Label, string Action, string Hint)> source;
        if (hasQuery || _activeComboActionCategory == "all")
        {
            var list = GetAllComboBuiltInActions().ToList();
            if (_engine?.Config?.CustomMacros is { Count: > 0 } macros)
            {
                foreach (var m in macros)
                    list.Add(($"宏 · {m.Name}", m.ActionToken, $"{m.Steps.Count} 步宏"));
            }
            source = hasQuery
                ? list.Where(a => a.Label.Contains(q, StringComparison.OrdinalIgnoreCase)
                               || a.Hint.Contains(q, StringComparison.OrdinalIgnoreCase)
                               || a.Action.Contains(q, StringComparison.OrdinalIgnoreCase))
                : list;
        }
        else
        {
            source = _activeComboActionCategory switch
            {
                "combo_presets" => ActionCatalog.ComboPresetActions,
                "efficiency" => ActionCatalog.EfficiencyActions,
                "mouse" => ActionCatalog.MouseActions.Where(a => !a.Action.Equals("None", StringComparison.OrdinalIgnoreCase)),
                "windows" => ActionCatalog.WindowsActions,
                "browser" => ActionCatalog.BrowserActions,
                "media" => ActionCatalog.MediaActions,
                _ => ActionCatalog.KeyboardActions
            };
        }

        int count = 0;
        foreach (var (label, action, hint) in source)
        {
            AddComboActionOptionPill(label, hint, action);
            count++;
        }

        if (count == 0)
        {
            ComboActionItemsPanel.Children.Add(new TextBlock
            {
                Text = $"未找到匹配「{q}」的功能，可直接下方自定义键盘快捷键。",
                FontSize = 11.5,
                Foreground = UiPalette.TextMuted,
                Margin = new Thickness(4, 6, 4, 6)
            });
        }
    }

    private void AddComboActionOptionPill(string label, string hint, string actionToken)
    {
        bool isSelected = string.Equals(_draftComboAction, actionToken, StringComparison.OrdinalIgnoreCase);

        var sp = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Medium,
            Foreground = isSelected ? UiPalette.EmeraldDarkText : UiPalette.TextPrimary,
            VerticalAlignment = VerticalAlignment.Center
        });
        if (!string.IsNullOrWhiteSpace(hint) && hint != "—")
        {
            sp.Children.Add(new TextBlock
            {
                Text = hint,
                FontSize = 10,
                Foreground = isSelected ? UiPalette.ActiveGreen : UiPalette.TextMuted,
                Margin = new Thickness(5, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
        }

        var btn = new WpfButton
        {
            Content = sp,
            Height = 28,
            Padding = new Thickness(9, 0, 9, 0),
            Margin = new Thickness(0, 0, 6, 6),
            Cursor = System.Windows.Input.Cursors.Hand,
            Style = (Style)FindResource("SecondaryButtonStyle"),
            Background = isSelected ? UiPalette.ActiveGreenBg : UiPalette.White,
            BorderBrush = isSelected ? UiPalette.ActiveGreen : UiPalette.BorderHairline
        };
        btn.Click += (_, _) =>
        {
            StopRecordingComboKey();
            _draftComboAction = actionToken;
            if (actionToken.StartsWith("Key:", StringComparison.OrdinalIgnoreCase))
                ComboCustomKeyBox.Text = actionToken[4..];
            RenderComboActionCategoryItems();
            RefreshComboEditorPreview();
        };
        ComboActionItemsPanel.Children.Add(btn);
    }

    private void OpenComboEditor_Click(object sender, RoutedEventArgs e)
    {
        OpenComboEditorModal(existingRule: null);
    }

    private void OpenComboEditorForRule(ComboShortcutRule rule)
    {
        OpenComboEditorModal(existingRule: rule);
    }

    private void OpenComboEditorWithPresetKeys(IEnumerable<string> presetKeys)
    {
        var ordered = presetKeys
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(ComboShortcutRule.MaxComboKeys)
            .ToList();
        if (ordered.Count < 2) return;

        // If an existing rule already matches this exact chord, open it for editing
        var targetSet = new HashSet<string>(ordered, StringComparer.OrdinalIgnoreCase);
        var existing = _engine.Config.ComboShortcuts.FirstOrDefault(r =>
        {
            var eff = r.GetEffectiveKeys();
            return eff.Count == targetSet.Count && eff.All(k => targetSet.Contains(k));
        });

        if (existing is not null)
        {
            OpenComboEditorModal(existingRule: existing);
            return;
        }

        OpenComboEditorModal(existingRule: null);
        _draftComboKeys.Clear();
        _draftComboKeys.AddRange(ordered);
        RefreshComboDraftKeysUi();
        RefreshComboEditorPreview();
    }

    private void OpenComboEditorModal(ComboShortcutRule? existingRule)
    {
        _editingComboRule = existingRule;
        _draftComboKeys.Clear();
        StopComboChordCapture();
        StopRecordingComboKey();

        if (existingRule is not null)
        {
            ComboEditorTitle.Text = "编辑组合快捷键";
            ComboEditorSaveBtn.Content = "保存修改";
            ComboEditorDeleteBtn.Visibility = Visibility.Visible;
            foreach (var k in existingRule.GetEffectiveKeys())
                _draftComboKeys.Add(k);
            _draftComboAction = existingRule.Action;
            ComboCustomKeyBox.Text = existingRule.Action.StartsWith("Key:", StringComparison.OrdinalIgnoreCase)
                ? existingRule.Action[4..]
                : "";
            _activeComboActionCategory = GuessComboActionCategory(existingRule.Action);
        }
        else
        {
            ComboEditorTitle.Text = "添加组合快捷键";
            ComboEditorSaveBtn.Content = "确认添加";
            ComboEditorDeleteBtn.Visibility = Visibility.Collapsed;
            _draftComboAction = "";
            ComboCustomKeyBox.Text = "";
        }

        _comboActionSearchQuery = "";
        if (ComboActionSearchBox is not null) ComboActionSearchBox.Text = "";
        ComboEditorErrorText.Visibility = Visibility.Collapsed;
        BuildComboActionCategoryPills();
        RenderComboActionCategoryItems();
        RefreshComboDraftKeysUi();
        RefreshComboEditorPreview();

        SetWorkspaceBlur(true);
        ComboEditorOverlay.Visibility = Visibility.Visible;
    }

    private static string GuessComboActionCategory(string action)
    {
        if (string.IsNullOrWhiteSpace(action)) return "all";
        if (action.StartsWith("Macro:", StringComparison.OrdinalIgnoreCase)) return "macros";
        if (ActionCatalog.ComboPresetActions.Any(a => a.Action.Equals(action, StringComparison.OrdinalIgnoreCase))) return "combo_presets";
        if (ActionCatalog.EfficiencyActions.Any(a => a.Action.Equals(action, StringComparison.OrdinalIgnoreCase))) return "efficiency";
        if (ActionCatalog.MouseActions.Any(a => a.Action.Equals(action, StringComparison.OrdinalIgnoreCase))) return "mouse";
        if (ActionCatalog.WindowsActions.Any(a => a.Action.Equals(action, StringComparison.OrdinalIgnoreCase))) return "windows";
        if (ActionCatalog.BrowserActions.Any(a => a.Action.Equals(action, StringComparison.OrdinalIgnoreCase))) return "browser";
        if (ActionCatalog.MediaActions.Any(a => a.Action.Equals(action, StringComparison.OrdinalIgnoreCase))) return "media";
        return "keyboard";
    }

    private void CloseComboEditor_Click(object sender, RoutedEventArgs e)
    {
        CloseComboEditorModal();
    }

    private void ComboEditorOverlay_BackdropClick(object sender, MouseButtonEventArgs e)
    {
        CloseComboEditorModal();
    }

    private void CloseComboEditorModal()
    {
        StopComboChordCapture();
        StopRecordingComboKey();
        ComboEditorOverlay.Visibility = Visibility.Collapsed;
        SetWorkspaceBlur(false);
    }

    private void ComboAddKeyBtn_Click(object sender, RoutedEventArgs e)
    {
        if (ComboKeyOptionCombo?.SelectedItem is not ComboBoxItem item || item.Tag is not string key)
            return;

        StopComboChordCapture();
        if (_draftComboKeys.Any(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)))
        {
            ShowComboEditorError($"「{ComboShortcutRule.FormatKeyShort(key)}」已在当前组合中");
            return;
        }
        if (_draftComboKeys.Count >= ComboShortcutRule.MaxComboKeys)
        {
            ShowComboEditorError($"最多支持 {ComboShortcutRule.MaxComboKeys} 个按键组合，请先移除一个再添加");
            return;
        }

        ComboEditorErrorText.Visibility = Visibility.Collapsed;
        _draftComboKeys.Add(key);
        RefreshComboDraftKeysUi();
        RefreshComboEditorPreview();
    }

    private void ComboClearKeysBtn_Click(object sender, RoutedEventArgs e)
    {
        StopComboChordCapture();
        _draftComboKeys.Clear();
        ComboEditorErrorText.Visibility = Visibility.Collapsed;
        RefreshComboDraftKeysUi();
        RefreshComboEditorPreview();
    }

    private void ComboCaptureBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isCapturingComboChord)
        {
            StopComboChordCapture();
            return;
        }

        StopRecordingComboKey();
        ComboEditorErrorText.Visibility = Visibility.Collapsed;
        _draftComboKeys.Clear();
        _comboCaptureSawMulti = false;
        _isCapturingComboChord = true;
        _engine.SetConfigCaptureMode(true);
        ComboCaptureBtn.Content = "停止录制";
        ComboCaptureBtn.Background = UiPalette.ActiveGreenBg;
        ComboCaptureBtn.BorderBrush = UiPalette.ActiveGreen;
        ComboCaptureBtn.Foreground = UiPalette.EmeraldDarkText;
        ComboCaptureHintText.Text = "正在监听手柄：请同时按下 2~4 个按键（可配合推左/右摇杆方向），松手后自动锁定…";
        ComboCaptureHintText.Visibility = Visibility.Visible;
        RefreshComboDraftKeysUi();
        RefreshComboEditorPreview();
    }

    private void StopComboChordCapture(bool syncVisibility = true)
    {
        if (!_isCapturingComboChord) return;
        _isCapturingComboChord = false;
        _comboCaptureSawMulti = false;
        if (syncVisibility)
            SyncVisibilityToEngine();
        if (ComboCaptureBtn is not null)
        {
            ComboCaptureBtn.Content = "手柄直录组合";
            ComboCaptureBtn.Background = UiPalette.White;
            ComboCaptureBtn.BorderBrush = UiPalette.BorderHairline;
            ComboCaptureBtn.Foreground = UiPalette.TextPrimary;
        }
        if (ComboCaptureHintText is not null)
            ComboCaptureHintText.Visibility = Visibility.Collapsed;
    }

    private void ProcessComboChordCaptureSnapshot(EngineSnapshot snap, HashSet<string> pressedButtons)
    {
        if (!_isCapturingComboChord || ComboEditorOverlay.Visibility != Visibility.Visible)
            return;

        var activeNow = new List<string>(6);
        foreach (var b in pressedButtons)
            activeNow.Add(b);

        const double stickCapThreshold = 0.68;
        if (Math.Abs(snap.LeftY) > stickCapThreshold && Math.Abs(snap.LeftY) >= Math.Abs(snap.LeftX) * 0.85)
            activeNow.Add(snap.LeftY > 0 ? "LStickUp" : "LStickDown");
        else if (Math.Abs(snap.LeftX) > stickCapThreshold && Math.Abs(snap.LeftX) >= Math.Abs(snap.LeftY) * 0.85)
            activeNow.Add(snap.LeftX > 0 ? "LStickRight" : "LStickLeft");

        if (Math.Abs(snap.RightY) > stickCapThreshold && Math.Abs(snap.RightY) >= Math.Abs(snap.RightX) * 0.85)
            activeNow.Add(snap.RightY > 0 ? "RStickUp" : "RStickDown");
        else if (Math.Abs(snap.RightX) > stickCapThreshold && Math.Abs(snap.RightX) >= Math.Abs(snap.RightY) * 0.85)
            activeNow.Add(snap.RightX > 0 ? "RStickRight" : "RStickLeft");

        if (activeNow.Count > 0)
        {
            bool changed = false;
            bool exceededLimit = false;
            foreach (var tok in activeNow)
            {
                if (_draftComboKeys.Any(k => string.Equals(k, tok, StringComparison.OrdinalIgnoreCase)))
                    continue;
                if (_draftComboKeys.Count >= ComboShortcutRule.MaxComboKeys)
                {
                    exceededLimit = true;
                    break;
                }
                _draftComboKeys.Add(tok);
                changed = true;
            }

            if (_draftComboKeys.Count >= 2)
                _comboCaptureSawMulti = true;

            if (changed)
            {
                RefreshComboDraftKeysUi();
                RefreshComboEditorPreview();
            }

            if (_draftComboKeys.Count >= ComboShortcutRule.MaxComboKeys)
            {
                StopComboChordCapture();
                if (exceededLimit)
                {
                    ShowComboEditorError($"组合键最多支持 {ComboShortcutRule.MaxComboKeys} 个按键，已自动保留前 {ComboShortcutRule.MaxComboKeys} 个按键");
                    ShowToast($"组合键最多支持 {ComboShortcutRule.MaxComboKeys} 个按键，已锁定前 4 个");
                }
                else
                {
                    ShowToast($"已录入 4 键组合：{string.Join(" + ", _draftComboKeys.Select(ComboShortcutRule.FormatKeyShort))}");
                }
            }
            else if (_draftComboKeys.Count == 1)
            {
                ComboCaptureHintText.Text = $"已识别 {ComboShortcutRule.FormatKeyShort(_draftComboKeys[0])}，请同时按下第 2~4 个按键或推摇杆方向…";
            }
            else
            {
                ComboCaptureHintText.Text = $"已识别 {_draftComboKeys.Count} 键（{string.Join(" + ", _draftComboKeys.Select(ComboShortcutRule.FormatKeyShort))}），可继续叠加至 4 键，松手即可锁定";
            }
        }
        else if (_comboCaptureSawMulti && _draftComboKeys.Count >= 2)
        {
            StopComboChordCapture();
            ShowToast($"已录入组合：{string.Join(" + ", _draftComboKeys.Select(ComboShortcutRule.FormatKeyShort))}");
        }
    }

    private void ComboRecordKeyBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isRecordingComboKey)
        {
            StopRecordingComboKey();
            return;
        }
        StopComboChordCapture();
        StopRecordingShortcut();
        StopRecordingMacroKey();
        _isRecordingComboKey = true;
        ComboRecordKeyBtn.Content = "按键盘中…";
        ComboRecordKeyBtn.Background = UiPalette.ActiveGreenBg;
        ComboRecordKeyBtn.BorderBrush = UiPalette.ActiveGreen;
        ComboRecordKeyBtn.Foreground = UiPalette.EmeraldDarkText;
        ComboEditorErrorText.Visibility = Visibility.Collapsed;
    }

    private void StopRecordingComboKey()
    {
        if (!_isRecordingComboKey) return;
        _isRecordingComboKey = false;
        if (ComboRecordKeyBtn is not null)
        {
            ComboRecordKeyBtn.Content = "录制键盘";
            ComboRecordKeyBtn.Background = UiPalette.White;
            ComboRecordKeyBtn.BorderBrush = UiPalette.BorderHairline;
            ComboRecordKeyBtn.Foreground = UiPalette.TextPrimary;
        }
    }

    private void ApplyRecordedComboKey(string comboSpec)
    {
        StopRecordingComboKey();
        ComboCustomKeyBox.Text = comboSpec;
        _draftComboAction = $"Key:{comboSpec}";
        ComboEditorErrorText.Visibility = Visibility.Collapsed;
        RenderComboActionCategoryItems();
        RefreshComboEditorPreview();
    }

    private void ComboApplyCustomKeyBtn_Click(object sender, RoutedEventArgs e)
    {
        StopRecordingComboKey();
        string raw = (ComboCustomKeyBox.Text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(raw) || !InputInjector.IsValidKeyCombo(raw))
        {
            ShowComboEditorError("请输入合法的键盘快捷键（例如 Ctrl+Shift+P、Win+Left、Alt+F4）或点击「录制键盘」");
            return;
        }
        _draftComboAction = $"Key:{raw}";
        ComboEditorErrorText.Visibility = Visibility.Collapsed;
        RenderComboActionCategoryItems();
        RefreshComboEditorPreview();
    }

    private void RefreshComboDraftKeysUi()
    {
        if (ComboSelectedKeysPanel is null || ComboKeyCountText is null) return;
        ComboSelectedKeysPanel.Children.Clear();
        ComboKeyCountText.Text = $"{_draftComboKeys.Count} / {ComboShortcutRule.MaxComboKeys}";

        if (_draftComboKeys.Count == 0)
        {
            ComboSelectedKeysPanel.Children.Add(new TextBlock
            {
                Text = _isCapturingComboChord
                    ? "等待手柄按键或摇杆方向输入…"
                    : "尚未选择按键，请点击「手柄直录组合」或通过下方分组下拉添加 2~4 个按键",
                FontSize = 11.5,
                Foreground = UiPalette.TextMuted,
                VerticalAlignment = VerticalAlignment.Center
            });
            return;
        }

        for (int i = 0; i < _draftComboKeys.Count; i++)
        {
            if (i > 0)
            {
                ComboSelectedKeysPanel.Children.Add(new TextBlock
                {
                    Text = "+",
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiPalette.TextMuted,
                    Margin = new Thickness(2, 0, 6, 3),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            string capturedKey = _draftComboKeys[i];
            var inner = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            inner.Children.Add(new TextBlock
            {
                Text = ComboShortcutRule.FormatKeyShort(capturedKey),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiPalette.EmeraldDarkText,
                VerticalAlignment = VerticalAlignment.Center
            });

            var removeX = new TextBlock
            {
                Text = "×",
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Foreground = UiPalette.EmeraldDarkText,
                Margin = new Thickness(6, -1, 0, 0),
                Cursor = System.Windows.Input.Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "移除此按键"
            };
            removeX.MouseLeftButtonDown += (_, ev) =>
            {
                ev.Handled = true;
                _draftComboKeys.Remove(capturedKey);
                RefreshComboDraftKeysUi();
                RefreshComboEditorPreview();
            };
            inner.Children.Add(removeX);

            ComboSelectedKeysPanel.Children.Add(new Border
            {
                Background = UiPalette.ActiveGreenBg,
                BorderBrush = UiPalette.ActiveGreenBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(9, 3, 7, 3),
                Margin = new Thickness(0, 0, 4, 3),
                Child = inner
            });
        }
    }

    private void RefreshComboEditorPreview()
    {
        if (ComboPreviewBanner is null || ComboPreviewText is null || ComboSelectedActionBadge is null) return;

        bool hasKeys = _draftComboKeys.Count >= 2;
        bool hasAction = !string.IsNullOrWhiteSpace(_draftComboAction);
        string chordText = _draftComboKeys.Count > 0
            ? string.Join(" + ", _draftComboKeys.Select(ComboShortcutRule.FormatKeyShort))
            : "";
        string actionLabel = hasAction ? _engine.Config.FormatActionLabelWithMacros(_draftComboAction) : "";

        ComboSelectedActionBadge.Text = hasAction ? $"已选：{actionLabel}" : "未选择功能";
        ComboSelectedActionBadge.Foreground = hasAction ? UiPalette.EmeraldDarkText : UiPalette.TextMuted;

        if (hasKeys && hasAction)
        {
            ComboPreviewBanner.Background = UiPalette.ActiveGreenBg;
            ComboPreviewBanner.BorderBrush = UiPalette.ActiveGreenBorder;
            ComboPreviewText.Foreground = UiPalette.EmeraldDarkText;
            ComboPreviewText.Text = $"已就绪：{chordText}  →  {actionLabel}";
        }
        else if (hasKeys)
        {
            ComboPreviewBanner.Background = UiPalette.SlateSoftBg;
            ComboPreviewBanner.BorderBrush = UiPalette.BorderHairline;
            ComboPreviewText.Foreground = UiPalette.TextPrimary;
            ComboPreviewText.Text = $"已定按键：{chordText} — 请在下方分组选择对应功能或录制键盘快捷键";
        }
        else if (hasAction)
        {
            ComboPreviewBanner.Background = UiPalette.SlateSoftBg;
            ComboPreviewBanner.BorderBrush = UiPalette.BorderHairline;
            ComboPreviewText.Foreground = UiPalette.TextPrimary;
            ComboPreviewText.Text = $"已定功能：{actionLabel} — 请在上方通过手柄直录或下拉选择 2~4 个组合按键";
        }
        else
        {
            ComboPreviewBanner.Background = UiPalette.SlateSoftBg;
            ComboPreviewBanner.BorderBrush = UiPalette.BorderHairline;
            ComboPreviewText.Foreground = UiPalette.TextSecondary;
            ComboPreviewText.Text = "顺序不限：可先选按键再选功能，或先选功能再配按键（支持 2~4 键与摇杆方向）";
        }
    }

    private void ShowComboEditorError(string message)
    {
        ComboEditorErrorText.Text = message;
        ComboEditorErrorText.Visibility = Visibility.Visible;
    }

    private void ComboEditorSaveBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_draftComboKeys.Count < 2)
        {
            ShowComboEditorError("组合快捷键至少需要 2 个不同的手柄按键或摇杆方向（最多 4 个）");
            return;
        }

        // Allow typed custom keyboard shortcut even if user didn't click "设为功能" first
        if (string.IsNullOrWhiteSpace(_draftComboAction) && !string.IsNullOrWhiteSpace(ComboCustomKeyBox.Text))
        {
            string raw = ComboCustomKeyBox.Text.Trim();
            if (InputInjector.IsValidKeyCombo(raw))
                _draftComboAction = $"Key:{raw}";
        }

        if (string.IsNullOrWhiteSpace(_draftComboAction))
        {
            ShowComboEditorError("请先在下方分组中选择一个对应功能，或录制自定义键盘快捷键");
            return;
        }

        var rule = new ComboShortcutRule
        {
            Keys = [.. _draftComboKeys],
            ModifierKey = _draftComboKeys[0],
            TriggerKey = _draftComboKeys[^1],
            Action = _draftComboAction,
            Enabled = true
        };
        rule.NormalizeKeys();

        string sig = rule.CanonicalSignature;
        lock (AppConfig.ConfigSyncRoot)
        {
            if (_editingComboRule is not null)
                _engine.Config.ComboShortcuts.Remove(_editingComboRule);

            _engine.Config.ComboShortcuts.RemoveAll(c =>
                string.Equals(c.CanonicalSignature, sig, StringComparison.OrdinalIgnoreCase));

            _engine.Config.ComboShortcuts.Add(rule);
        }
        _engine.Config.Save();
        _engine.SyncActiveMappings();
        RefreshComboShortcutsUi();
        CloseComboEditorModal();
        ShowToast($"已保存组合键 {rule.DisplayChord} → {_engine.Config.FormatActionLabelWithMacros(rule.Action)}");
    }

    private void ComboEditorDeleteBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_editingComboRule is null) return;
        string label = _editingComboRule.DisplayChord;
        lock (AppConfig.ConfigSyncRoot)
            _engine.Config.ComboShortcuts.Remove(_editingComboRule);
        _engine.Config.Save();
        _engine.SyncActiveMappings();
        RefreshComboShortcutsUi();
        CloseComboEditorModal();
        ShowToast($"已移除组合键 {label}");
    }
}
