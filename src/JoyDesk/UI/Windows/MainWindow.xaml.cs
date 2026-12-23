using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using JoyDesk.Core;
using JoyDesk.Models;
using JoyDesk.UI.Helpers;

namespace JoyDesk;

/// <summary>
/// Main studio window shell — streamlined 2-page architecture:
/// Page 1: Full-window bright pearl-white 3D hero stage with completely decoupled WaterRippleBase
///         and native WPF Controller3DStage, persistent skin switcher, and press-to-focus/combo capture.
/// Page 2: Dedicated full-page Settings Center housing key mappings, combos, feel tuning, direct JSON
///         config file editor, hardware self-check, runtime logs, and system settings.
/// </summary>
public partial class MainWindow : Window
{
    private static readonly HashSet<string> EmptyKeySet = new();

    private readonly JoyDeskEngine _engine;
    private readonly HardwareDiagnostics _diagnostics = new();
    private bool _isLoadingUi = true;
    private bool _isUpdatingSkinCombo;
    private int _activeInspectorTab;
    private ControllerMode _lastHardwareMode = ControllerMode.None;
    private bool _lastConnectedState;
    private string _lastDetectedSkinId = ControllerSkinCatalog.StandardSkinId;
    private string _lastStageMode = "Pro";
    private bool _haloPulsing;
    private volatile bool _isWindowActive;
    private int _uiUpdatePending;
    private EngineSnapshot? _pendingUiSnap;
    private string _lastStripPressedText = "";
    private HashSet<string> _lastPressedSet = EmptyKeySet;
    private string _lastStripSelectedKey = "";
    private string _lastTransportKey = "";
    private System.Windows.Threading.DispatcherTimer? _toastTimer;

    public bool IsOnSettingsPage => SettingsCenterPage.Visibility == Visibility.Visible;

    public MainWindow(JoyDeskEngine engine)
    {
        InitializeComponent();
        _engine = engine;

        Stage3D.ButtonClicked += key => Dispatcher.BeginInvoke(() => OnStage3DButtonClicked(key));
        Stage3D.MultiSelectionChanged += keys => Dispatcher.BeginInvoke(() => OnStage3DMultiSelectionChanged(keys));
        Stage3D.MultiSelectionLimitReached += max => Dispatcher.BeginInvoke(() => ShowToast($"组合键最多支持 {max} 个按键，请先取消一个已选按键"));
        Stage3D.EmptySpaceClicked += () => Dispatcher.BeginInvoke(OnStage3DEmptySpaceClicked);

        BuildSkinSelector();
        BuildHardwareKeyStrip();
        BuildQuickActionButtons();
        InitComboShortcutPickers();
        BuildDiagnosticsRows();
        LoadConfigIntoUi();
        SyncSkinComboFromConfig();
        SetActiveInspectorTab(0);
        SelectButton("X", autoSwitchView: false);
        ApplyStageAppearance("Pro", _engine.Config.ControllerSkin, _lastDetectedSkinId, playEntrance: false);
        ApplyConnectionLayout(false);
        RefreshConflictDetectionUi();

        _engine.SnapshotUpdated += snap =>
        {
            if (!_isWindowActive) return;
            Volatile.Write(ref _pendingUiSnap, snap);
            if (Interlocked.Exchange(ref _uiUpdatePending, 1) != 0) return;
            Dispatcher.BeginInvoke(() =>
            {
                Interlocked.Exchange(ref _uiUpdatePending, 0);
                var latest = Volatile.Read(ref _pendingUiSnap);
                if (latest is not null && IsVisible && WindowState != WindowState.Minimized &&
                    (IsActive || _selfCheckActive || _isCapturingComboChord))
                    UpdateLiveUi(latest);
            });
        };
        _engine.PresetCycled += preset => Dispatcher.BeginInvoke(() =>
        {
            _mappingUndoStack.Clear();
            RebuildPresetSelectors();
            UpdatePresetEditabilityUi();
            RefreshAllCalloutLabels();
            RefreshConflictDetectionUi();
            if (IsVisible) ShowToast($"组合键已切换模式：{preset}");
        });
        foreach (var (_, lvl, msg) in _engine.GetDiagnosticHistory())
            _diagnostics.AddLog(lvl, msg);
        _engine.DiagnosticEvent += (lvl, msg) => Dispatcher.BeginInvoke(() =>
        {
            _diagnostics.AddLog(lvl, msg);
            if (IsOnSettingsPage && _activeInspectorTab == 3) RefreshRuntimeLogsUi(force: false);
        });
        Loaded += (_, _) =>
        {
            UpdateKeyGridColumns(ActualWidth);
            MotionHelper.FadeIn(this, 180);
            SyncVisibilityToEngine();
            // Synchronized dot-to-full entrance bloom for both independent WaterRippleBase and Controller3DStage
            PlayStageEntrance();
        };
        IsVisibleChanged += (_, _) => SyncVisibilityToEngine();
        StateChanged += (_, _) => SyncVisibilityToEngine();
        Activated += (_, _) => SyncVisibilityToEngine();
        Deactivated += (_, _) => SyncVisibilityToEngine();
        SizeChanged += (_, e) => UpdateKeyGridColumns(e.NewSize.Width);
    }

    private void BuildSkinSelector()
    {
        if (SkinCombo is null) return;
        _isUpdatingSkinCombo = true;
        try
        {
            SkinCombo.Items.Clear();
            SkinCombo.Items.Add(new ComboBoxItem
            {
                Content = "自动识别（硬件配色）",
                Tag = ControllerSkinCatalog.AutoSkinId
            });
            foreach (var skin in ControllerSkinCatalog.Skins)
            {
                SkinCombo.Items.Add(new ComboBoxItem
                {
                    Content = skin.DisplayName,
                    Tag = skin.Id
                });
            }
        }
        finally
        {
            _isUpdatingSkinCombo = false;
        }
    }

    private void SyncSkinComboFromConfig()
    {
        if (SkinCombo is null) return;
        string saved = ControllerSkinCatalog.NormalizeSkinId(_engine.Config.ControllerSkin);
        _isUpdatingSkinCombo = true;
        try
        {
            for (int i = 0; i < SkinCombo.Items.Count; i++)
            {
                if (SkinCombo.Items[i] is ComboBoxItem item &&
                    string.Equals(item.Tag as string, saved, StringComparison.OrdinalIgnoreCase))
                {
                    SkinCombo.SelectedIndex = i;
                    return;
                }
            }
            if (SkinCombo.Items.Count > 0) SkinCombo.SelectedIndex = 0;
        }
        finally
        {
            _isUpdatingSkinCombo = false;
        }
    }

    private void SkinCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingSkinCombo || _isLoadingUi) return;
        if (SkinCombo?.SelectedItem is not ComboBoxItem item || item.Tag is not string skinId) return;
        ApplySkinSelection(skinId, saveToDisk: true);
    }

    public void ApplySkinSelection(string skinId, bool saveToDisk = true)
    {
        string normalized = ControllerSkinCatalog.NormalizeSkinId(skinId);
        _engine.Config.ControllerSkin = normalized;
        if (saveToDisk)
            _engine.Config.Save();
        SyncSkinComboFromConfig();
        ApplyStageAppearance(_lastStageMode, normalized, _lastDetectedSkinId, playEntrance: false);
        var resolved = ControllerSkinCatalog.Resolve(normalized, _lastDetectedSkinId);
        ShowToast(normalized == ControllerSkinCatalog.AutoSkinId
            ? $"已切换为自动识别配色（当前：{resolved.BadgeText}）"
            : $"已切换手柄配色：{resolved.DisplayName}");
    }

    private void ApplyStageAppearance(string stage3DMode, string? configuredSkinId, string? detectedSkinId, bool playEntrance)
    {
        _lastStageMode = stage3DMode;
        var skin = ControllerSkinCatalog.Resolve(configuredSkinId, detectedSkinId);

        Stage3D.SetModeAndSkin(stage3DMode, skin, playEntrance: playEntrance);

        if (SkinSwatchA is not null)
            SkinSwatchA.Fill = new SolidColorBrush(ControllerSkinCatalog.ParseColor(skin.SwatchHexA));
        if (SkinSwatchB is not null)
            SkinSwatchB.Fill = new SolidColorBrush(ControllerSkinCatalog.ParseColor(skin.SwatchHexB));
    }

    private void PlayStageEntrance()
    {
        if (IsOnSettingsPage) return;
        Stage3D.PlayEntranceAnimation();
    }

    public void OpenSettingsPage(int tabIndex = 0)
    {
        Stage3D.ClearSelection(resetCamera: false);
        MainStagePage.Visibility = Visibility.Collapsed;
        SettingsCenterPage.Visibility = Visibility.Visible;
        BackToStageTopBtn.Visibility = Visibility.Visible;
        if (ResetCameraBtn is not null) ResetCameraBtn.Visibility = Visibility.Collapsed;
        Stage3D.SetAnimationsActive(false);
        SetActiveInspectorTab(tabIndex);
        RefreshConflictDetectionUi();
        SyncCaptureModeWithTakeover(showToast: false);
        MotionHelper.SlideFadeY(SettingsCenterPage, SettingsCenterSlide, 10, 175, 0.0);
    }

    public void ReturnToMainStage()
    {
        StopRecordingShortcut();
        SettingsCenterPage.Visibility = Visibility.Collapsed;
        MainStagePage.Visibility = Visibility.Visible;
        BackToStageTopBtn.Visibility = Visibility.Collapsed;
        if (ResetCameraBtn is not null) ResetCameraBtn.Visibility = Visibility.Visible;
        bool stageActive = IsVisible && WindowState != WindowState.Minimized && IsActive;
        Stage3D.SetAnimationsActive(stageActive);
        SyncCaptureModeWithTakeover(showToast: false);
        RefreshConflictDetectionUi();
        MotionHelper.FadeIn(MainStagePage, 150);
    }

    private void OnStage3DButtonClicked(string key)
    {
        if (_engine.IsTakeoverEnabled && _lastConnectedState)
        {
            Stage3D.ClearSelection(resetCamera: false);
            ShowToast("当前处于接管中：点击右上角「暂停接管」进入选键模式，或前往「设置中心」修改");
            return;
        }
        SelectButton(key, autoSwitchView: true, openPopoverTarget: Stage3D);
    }

    private void OnStage3DMultiSelectionChanged(IReadOnlyList<string> keys)
    {
        if (keys.Count == 0)
        {
            if (IsComboMappingMode && ActionPickerOverlay.Visibility == Visibility.Visible)
                CloseActionPickerOverlay();
            return;
        }
        if (_engine.IsTakeoverEnabled && _lastConnectedState)
        {
            Stage3D.ClearSelection(resetCamera: false);
            ShowToast("当前处于接管中：点击右上角「暂停接管」后可按住 Ctrl 多选组合键");
            return;
        }

        if (keys.Count == 1)
        {
            SelectButton(keys[0], autoSwitchView: false, openPopoverTarget: Stage3D);
            return;
        }

        SelectComboKeys(keys, openPopover: true);
    }

    private void OnStage3DEmptySpaceClicked()
    {
        _selectedComboKeys.Clear();
        _selectedButton = "";
        RefreshKeyStripStyles(_lastPressedSet);
        UpdateSelectedHeader();
        if (ActionPickerOverlay.Visibility == Visibility.Visible)
            CloseActionPickerOverlay();
    }

    private void StageConflictBanner_Click(object sender, MouseButtonEventArgs e) => OpenSettingsPage(0);

    private void OpenSettingsPageBtn_Click(object sender, RoutedEventArgs e) => OpenSettingsPage(0);
    private void BackToStageBtn_Click(object sender, RoutedEventArgs e) => ReturnToMainStage();
    private void ResetCameraBtn_Click(object sender, RoutedEventArgs e) => Stage3D.ResetCameraToHero();
    private void OpenBluetoothFromBanner_Click(object sender, RoutedEventArgs e) => OpenBluetoothSettings();

    private void SyncVisibilityToEngine()
    {
        bool visible = IsVisible && WindowState != WindowState.Minimized;
        bool foreground = visible && IsActive;
        bool keepTelemetry = foreground || (visible && (_selfCheckActive || _isCapturingComboChord));

        _isWindowActive = keepTelemetry;
        _engine.SetUiVisible(keepTelemetry);
        Stage3D.SetAnimationsActive(foreground && !IsOnSettingsPage);

        if (!visible)
        {
            StopComboChordCapture(syncVisibility: false);
            SetConfigCaptureModeUi(false, showToast: false);
            UpdateStatusHaloPulse(false);
            _toastTimer?.Stop();
            if (ToastBanner is not null)
                ToastBanner.Visibility = Visibility.Collapsed;
            FlushPendingSliderSave();
            App.TrimWorkingSet();
        }
        else if (!foreground)
        {
            if (!_isCapturingComboChord && !_selfCheckActive)
                SetConfigCaptureModeUi(false, showToast: false);
            UpdateStatusHaloPulse(false);
        }
        else
        {
            if (_isCapturingComboChord)
                _engine.SetConfigCaptureMode(true);
            else
                SyncCaptureModeWithTakeover(showToast: false);
            if (_engine.LatestSnapshot is { } latest)
                UpdateLiveUi(latest);
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            int light = 0;
            int whiteCaption = 0x00FFFFFF;
            int softBorder = 0x00E5E7EB;
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref light, sizeof(int));
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_CAPTION_COLOR, ref whiteCaption, sizeof(int));
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_BORDER_COLOR, ref softBorder, sizeof(int));
        }
        catch { }
    }

    public void ApplyPreviewSnapshot(EngineSnapshot snap) => UpdateLiveUi(snap);
    public void RefreshFromConfig()
    {
        _mappingUndoStack.Clear();
        LoadConfigIntoUi();
        SyncSkinComboFromConfig();
        ApplyStageAppearance(_lastStageMode, _engine.Config.ControllerSkin, _lastDetectedSkinId, playEntrance: false);
        RefreshConflictDetectionUi();
        if (IsOnSettingsPage && _activeInspectorTab == 3)
            SyncSystemSettingsUi();
    }

    public void RefreshConflictDetectionUi()
    {
        var conflicts = MappingConflictDetector.Detect(_engine.Config);
        if (StageConflictBanner is not null)
        {
            StageConflictBanner.Visibility = conflicts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (conflicts.Count > 0)
                StageConflictBannerText.Text = $"检测到 {conflicts.Count} 处按键配置冲突";
        }

        if (MappingConflictBanner is null || MappingConflictListPanel is null) return;
        MappingConflictListPanel.Children.Clear();
        if (conflicts.Count == 0)
        {
            MappingConflictBanner.Visibility = Visibility.Collapsed;
            return;
        }

        bool hasError = conflicts.Any(c => string.Equals(c.Severity, "Error", StringComparison.OrdinalIgnoreCase));
        MappingConflictBanner.Background = hasError ? UiPalette.FailRedBg : UiPalette.AmberSoftBg;
        MappingConflictBanner.BorderBrush = hasError ? UiPalette.FailRedBorder : UiPalette.AmberSoftBorder;
        MappingConflictSummaryText.Text = $"自动检测到 {conflicts.Count} 处按键配置冲突（当前模式：{_engine.Config.ActivePreset}）";
        MappingConflictSummaryText.Foreground = hasError ? UiPalette.FailRedFg : UiPalette.AmberWarn;

        foreach (var c in conflicts)
        {
            bool isErr = string.Equals(c.Severity, "Error", StringComparison.OrdinalIgnoreCase);
            var row = new TextBlock
            {
                Text = $"• [{(isErr ? "冲突" : "提醒")}] {c.Title} — {c.Detail}",
                FontSize = 11.5,
                Foreground = isErr ? UiPalette.FailRedFg : UiPalette.TextPrimary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            };
            MappingConflictListPanel.Children.Add(row);
        }
        MappingConflictBanner.Visibility = Visibility.Visible;
    }

    private void SetActiveInspectorTab(int tabIndex)
    {
        StopRecordingShortcut();
        int prevTab = _activeInspectorTab;
        _activeInspectorTab = Math.Clamp(tabIndex, 0, 3);

        MappingPanel.Visibility = _activeInspectorTab == 0 ? Visibility.Visible : Visibility.Collapsed;
        MappingToolbarStrip.Visibility = _activeInspectorTab == 0 ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = _activeInspectorTab == 1 ? Visibility.Visible : Visibility.Collapsed;
        DiagnosticsPanel.Visibility = _activeInspectorTab == 2 ? Visibility.Visible : Visibility.Collapsed;
        SystemSettingsPanel.Visibility = _activeInspectorTab == 3 ? Visibility.Visible : Visibility.Collapsed;

        TabMappingBtn.Style = (Style)FindResource(_activeInspectorTab == 0 ? "TabButtonActiveStyle" : "TabButtonStyle");
        TabSettingsBtn.Style = (Style)FindResource(_activeInspectorTab == 1 ? "TabButtonActiveStyle" : "TabButtonStyle");
        TabDiagBtn.Style = (Style)FindResource(_activeInspectorTab == 2 ? "TabButtonActiveStyle" : "TabButtonStyle");
        TabSysSettingsBtn.Style = (Style)FindResource(_activeInspectorTab == 3 ? "TabButtonActiveStyle" : "TabButtonStyle");

        var activeTabBtn = _activeInspectorTab switch
        {
            1 => TabSettingsBtn,
            2 => TabDiagBtn,
            3 => TabSysSettingsBtn,
            _ => TabMappingBtn
        };
        double targetIndicatorX = 15.0 + _activeInspectorTab * 88.0;
        if (TabStripHost is not null && activeTabBtn.ActualWidth > 0 && TabGlidingIndicator.Width > 0)
        {
            try
            {
                double btnX = activeTabBtn.TranslatePoint(new System.Windows.Point(0, 0), TabStripHost).X;
                targetIndicatorX = btnX + (activeTabBtn.ActualWidth - TabGlidingIndicator.Width) / 2.0;
            }
            catch { }
        }
        if (prevTab != _activeInspectorTab)
            MotionHelper.GlideX(TabIndicatorSlide, targetIndicatorX, 185);
        else
            TabIndicatorSlide.X = targetIndicatorX;

        if (_activeInspectorTab == 0) RefreshConflictDetectionUi();
        if (_activeInspectorTab == 1 && _engine.LatestSnapshot is { } feelSnap) UpdateStickVisuals(feelSnap);
        if (_activeInspectorTab == 2) RefreshDiagnosticsUi();
        if (_activeInspectorTab == 3)
        {
            SyncSystemSettingsUi();
            RefreshRuntimeLogsUi(force: true);
        }
        SyncCaptureModeWithTakeover(showToast: false);

        if (prevTab != _activeInspectorTab)
        {
            (UIElement target, TranslateTransform slide) = _activeInspectorTab switch
            {
                1 => ((UIElement)SettingsPanel, SettingsPanelSlide),
                2 => ((UIElement)DiagnosticsPanel, DiagPanelSlide),
                3 => ((UIElement)SystemSettingsPanel, SysSettingsPanelSlide),
                _ => ((UIElement)MappingPanel, MappingPanelSlide)
            };
            MotionHelper.SlideFadeX(target, slide, _activeInspectorTab > prevTab ? 12 : -12, 155, 0.25);
        }
    }

    private void TabMappingBtn_Click(object sender, RoutedEventArgs e) => SetActiveInspectorTab(0);
    private void TabSettingsBtn_Click(object sender, RoutedEventArgs e) => SetActiveInspectorTab(1);
    private void TabDiagBtn_Click(object sender, RoutedEventArgs e) => SetActiveInspectorTab(2);
    private void TabSysSettingsBtn_Click(object sender, RoutedEventArgs e) => SetActiveInspectorTab(3);

    private void ShowToast(string message)
    {
        if (ToastBanner is null || ToastText is null) return;
        ToastText.Text = message;
        ToastBanner.Visibility = Visibility.Visible;
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        ToastBanner.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 0.94, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
        ToastSlide.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });

        _toastTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1650) };
        _toastTimer.Stop();
        _toastTimer.Tick -= OnToastTimerTick;
        _toastTimer.Tick += OnToastTimerTick;
        _toastTimer.Start();
    }

    private void OnToastTimerTick(object? sender, EventArgs e)
    {
        _toastTimer?.Stop();
        var fadeOut = new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(220));
        fadeOut.Completed += (_, _) =>
        {
            if (ToastBanner.Opacity <= 0.02)
                ToastBanner.Visibility = Visibility.Collapsed;
        };
        ToastBanner.BeginAnimation(OpacityProperty, fadeOut);
    }

    private void UpdateStatusHaloPulse(bool shouldPulse)
    {
        if (shouldPulse == _haloPulsing) return;
        _haloPulsing = shouldPulse;
        MotionHelper.SetBreathingPulse(StatusHalo, StatusHaloScale, shouldPulse);
    }

    private void UpdateLiveUi(EngineSnapshot snap)
    {
        string stage3DMode = snap.Mode switch
        {
            ControllerMode.DualJoyCon => "Dual",
            ControllerMode.SingleJoyConL => "SingleL",
            ControllerMode.SingleJoyConR => "SingleR",
            _ => "Pro"
        };

        if (snap.IsConnected)
        {
            string deviceName = snap.Mode switch
            {
                ControllerMode.DualJoyCon => "双持 Joy-Con",
                ControllerMode.SingleJoyConL => "单只 Joy-Con (L)",
                ControllerMode.SingleJoyConR => "单只 Joy-Con (R)",
                _ => "Switch Pro"
            };
            ActiveDeviceLabel.Text = deviceName;
            ActiveDeviceLabel.Foreground = UiPalette.TextPrimary;
        }
        else
        {
            ActiveDeviceLabel.Text = "等待连接手柄";
            ActiveDeviceLabel.Foreground = UiPalette.TextSecondary;
        }

        if (_engine.IsSelfCheckMode)
        {
            StatusDot.Fill = UiPalette.SelectedBorder;
            ModeText.Text = "自检中";
            ModeText.Foreground = UiPalette.SkyDarkText;
            StatusPill.Background = UiPalette.SelectedBg;
            StatusPill.BorderBrush = UiPalette.SkySoftBorder;
            if (StatusPillDivider is not null) StatusPillDivider.Fill = UiPalette.SkySoftBorder;
        }
        else if (_engine.IsConfigCaptureMode)
        {
            StatusDot.Fill = UiPalette.SelectedBorder;
            ModeText.Text = "选键中";
            ModeText.Foreground = UiPalette.SkyDarkText;
            StatusPill.Background = UiPalette.SelectedBg;
            StatusPill.BorderBrush = UiPalette.SkySoftBorder;
            if (StatusPillDivider is not null) StatusPillDivider.Fill = UiPalette.SkySoftBorder;
        }
        else if (snap.IsPausedForGame)
        {
            StatusDot.Fill = UiPalette.AmberWarn;
            ModeText.Text = "游戏让出";
            ModeText.Foreground = UiPalette.AmberWarn;
            StatusPill.Background = UiPalette.AmberSoftBg;
            StatusPill.BorderBrush = UiPalette.AmberSoftBorder;
            if (StatusPillDivider is not null) StatusPillDivider.Fill = UiPalette.AmberSoftBorder;
        }
        else if (snap.IsConnected)
        {
            StatusDot.Fill = snap.IsTakeoverEnabled ? UiPalette.ActiveGreen : UiPalette.TextMuted;
            ModeText.Text = snap.IsTakeoverEnabled ? "接管中" : "已暂停";
            ModeText.Foreground = snap.IsTakeoverEnabled ? UiPalette.EmeraldDarkText : UiPalette.TextSecondary;
            StatusPill.Background = snap.IsTakeoverEnabled ? UiPalette.ActiveGreenBg : UiPalette.SlateSoftBg;
            StatusPill.BorderBrush = snap.IsTakeoverEnabled ? UiPalette.ActiveGreenBorder : UiPalette.BorderHairline;
            if (StatusPillDivider is not null) StatusPillDivider.Fill = snap.IsTakeoverEnabled ? UiPalette.ActiveGreenBorder : UiPalette.BorderHairline;
        }
        else
        {
            StatusDot.Fill = UiPalette.TextMuted;
            ModeText.Text = snap.IsTakeoverEnabled ? "待机" : "已暂停";
            ModeText.Foreground = UiPalette.TextSecondary;
            StatusPill.Background = UiPalette.SlateSoftBg;
            StatusPill.BorderBrush = UiPalette.BorderHairline;
            if (StatusPillDivider is not null) StatusPillDivider.Fill = UiPalette.BorderHairline;
        }

        string detectedSkin = string.IsNullOrWhiteSpace(snap.DetectedSkinId)
            ? ControllerSkinCatalog.StandardSkinId
            : snap.DetectedSkinId;

        if (snap.IsConnected != _lastConnectedState ||
            snap.Mode != _lastHardwareMode ||
            !string.Equals(detectedSkin, _lastDetectedSkinId, StringComparison.OrdinalIgnoreCase))
        {
            bool connectionChanged = snap.IsConnected != _lastConnectedState;
            bool becameConnected = connectionChanged && snap.IsConnected;
            _lastConnectedState = snap.IsConnected;
            _lastHardwareMode = snap.Mode;
            _lastDetectedSkinId = detectedSkin;

            ApplyStageAppearance(stage3DMode, _engine.Config.ControllerSkin, detectedSkin, playEntrance: becameConnected && !IsOnSettingsPage);
            if (connectionChanged)
                ApplyConnectionLayout(snap.IsConnected);
        }

        ToggleTakeoverBtn.Content = snap.IsTakeoverEnabled ? "暂停接管" : "开启接管";
        UpdateConfigCaptureButtonVisual(_engine.IsConfigCaptureMode);
        UpdateStatusHaloPulse(snap.IsConnected && snap.IsTakeoverEnabled && !snap.IsPausedForGame && !_engine.IsSelfCheckMode && !_engine.IsConfigCaptureMode);
        UpdateBatteryAndTransportInline(snap);
        Stage3D.UpdateConnectionIndicators(snap.IsConnected, snap.IsCharging, snap.IsBluetooth);
        if (IsOnSettingsPage && _activeInspectorTab == 1)
            UpdateStickVisuals(snap);

        bool pressedChanged = !string.Equals(_lastStripPressedText, snap.PressedButtonsText, StringComparison.Ordinal);
        if (pressedChanged)
        {
            _lastStripPressedText = snap.PressedButtonsText;
            _lastPressedSet = snap.PressedButtonsText == "无"
                ? EmptyKeySet
                : snap.PressedButtonsText.Split(" + ", StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        }

        ProcessConfigCaptureSnapshot(snap, _lastPressedSet);
        ProcessComboChordCaptureSnapshot(snap, _lastPressedSet);

        if (pressedChanged || !string.Equals(_lastStripSelectedKey, _selectedButton, StringComparison.Ordinal))
        {
            _lastStripSelectedKey = _selectedButton;
            RefreshKeyStripStyles(_lastPressedSet);
        }
        if (snap.IsConnected && !IsOnSettingsPage)
            Stage3D.UpdateLiveHardware(snap.LeftX, snap.LeftY, snap.RightX, snap.RightY, _lastPressedSet);

        _diagnostics.ProcessSnapshot(snap);
        ProcessSelfCheckSnapshot(snap);
        if (IsOnSettingsPage && _activeInspectorTab == 3) RefreshRuntimeLogsUi(force: false);
    }

    private void ApplyConnectionLayout(bool connected)
    {
        if (DisconnectedStageBanner is not null)
            DisconnectedStageBanner.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;

        if (!connected)
        {
            SetConfigCaptureModeUi(false, showToast: false);
            ActionPickerOverlay.Visibility = Visibility.Collapsed;
            CustomModeDialogOverlay.Visibility = Visibility.Collapsed;
            StopRecordingMacroKey();
            MacroEditorOverlay.Visibility = Visibility.Collapsed;
            CloseComboEditorModal();
            AbortSelfCheckOnDisconnect();

            ToggleTakeoverBtn.IsEnabled = false;
            ToggleTakeoverBtn.Opacity = 0.45;
            ToggleTakeoverBtn.ToolTip = "请先连接 Switch 手柄后再控制接管";
        }
        else
        {
            ToggleTakeoverBtn.IsEnabled = true;
            ToggleTakeoverBtn.Opacity = 1.0;
            ToggleTakeoverBtn.ToolTip = null;
        }
    }

    private void UpdateBatteryAndTransportInline(EngineSnapshot snap)
    {
        if (snap.IsConnected && snap.BatteryPercent >= 0)
        {
            int pct = Math.Clamp(snap.BatteryPercent, 0, 100);
            BatterySegment.Visibility = Visibility.Visible;
            BatteryBoltIcon.Visibility = snap.IsCharging ? Visibility.Visible : Visibility.Collapsed;
            BatteryFillBar.Width = Math.Max(2.0, 12.8 * pct / 100.0);

            if (pct <= 20 && !snap.IsCharging)
            {
                BatteryFillBar.Background = UiPalette.FailRedFg;
                BatteryText.Foreground = UiPalette.FailRedFg;
                BatteryFrame.BorderBrush = UiPalette.FailRedFg;
                BatteryCap.Background = UiPalette.FailRedFg;
            }
            else if (pct <= 35 && !snap.IsCharging)
            {
                BatteryFillBar.Background = UiPalette.AmberWarn;
                BatteryText.Foreground = UiPalette.AmberWarn;
                BatteryFrame.BorderBrush = UiPalette.AmberWarn;
                BatteryCap.Background = UiPalette.AmberWarn;
            }
            else
            {
                BatteryFillBar.Background = UiPalette.ActiveGreen;
                BatteryText.Foreground = snap.IsCharging ? UiPalette.EmeraldDarkText : UiPalette.TextPrimary;
                BatteryFrame.BorderBrush = snap.IsCharging ? UiPalette.ActiveGreen : UiPalette.TextSecondary;
                BatteryCap.Background = snap.IsCharging ? UiPalette.ActiveGreen : UiPalette.TextSecondary;
            }
            BatteryText.Text = $"{pct}%";
        }
        else
        {
            BatterySegment.Visibility = Visibility.Collapsed;
        }

        string transportKey = $"{snap.IsConnected}|{snap.IsBluetooth}|{snap.BluetoothMac}";
        if (string.Equals(_lastTransportKey, transportKey, StringComparison.Ordinal))
            return;
        _lastTransportKey = transportKey;

        if (snap.IsConnected && snap.IsBluetooth)
        {
            TransportText.Foreground = UiPalette.TextPrimary;
            TransportText.Text = "蓝牙";
            string macTip = !string.IsNullOrEmpty(snap.BluetoothMac) ? $"\n蓝牙 MAC：{snap.BluetoothMac}" : "";
            TransportBadge.ToolTip = $"蓝牙无线已连接{macTip}\n点击打开 Windows 11 蓝牙设置";
        }
        else if (snap.IsConnected)
        {
            TransportText.Foreground = UiPalette.TextPrimary;
            TransportText.Text = "USB";
            TransportBadge.ToolTip = "当前为 USB 有线直连模式 · 点击打开 Windows 11 蓝牙设置";
        }
        else
        {
            TransportText.Foreground = UiPalette.SkyDarkText;
            TransportText.Text = "配对蓝牙";
            TransportBadge.ToolTip = "点击打开 Windows 11 蓝牙设置配对手柄（长按手柄顶部配对键 3 秒）";
        }
    }

    private void TransportBadge_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        TransportBadge.Opacity = 0.72;
    }

    private void TransportBadge_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        TransportBadge.Opacity = 1.0;
    }

    private void UpdateStickVisuals(EngineSnapshot snap)
    {
        double lx = Math.Clamp(snap.LeftX, -1, 1);
        double ly = Math.Clamp(-snap.LeftY, -1, 1);
        double rx = Math.Clamp(snap.RightX, -1, 1);
        double ry = Math.Clamp(-snap.RightY, -1, 1);

        double sx = snap.Mode == ControllerMode.SingleJoyConR ? rx : lx;
        double sy = snap.Mode == ControllerMode.SingleJoyConR ? ry : ly;

        Canvas.SetLeft(RadarStickDot, 32.0 + sx * 27.0);
        Canvas.SetTop(RadarStickDot, 32.0 + sy * 27.0);
        StickCoordText.Text = $"X: {sx:+0.00;-0.00;0.00}   Y: {-sy:+0.00;-0.00;0.00}";
    }

    private void TransportBadge_Click(object sender, MouseButtonEventArgs e) => OpenBluetoothSettings();

    private static void OpenBluetoothSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true }); } catch { }
    }

    private void ToggleTakeoverBtn_Click(object sender, RoutedEventArgs e)
    {
        _engine.ToggleTakeover();
        SyncCaptureModeWithTakeover(showToast: true);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _isWindowActive = false;
        _selfCheckActive = false;
        _engine.SetSelfCheckMode(false);
        SetConfigCaptureModeUi(false, showToast: false);
        CloseComboEditorModal();
        SelfCheckOverlay.Visibility = Visibility.Collapsed;
        UpdateStatusHaloPulse(false);
        Stage3D.SetAnimationsActive(false);
        _toastTimer?.Stop();
        FlushPendingSliderSave();
        _engine.SetUiVisible(false);

        if (_engine.Config.ShowTrayIcon && _engine.Config.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            App.TrimWorkingSet();
            return;
        }

        if (System.Windows.Application.Current is App app)
        {
            e.Cancel = true;
            app.ExitApp();
        }
    }
}
