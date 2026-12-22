using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using JoyDesk.Core;
using JoyDesk.Models;
using JoyDesk.UI.Helpers;
using WpfButton = System.Windows.Controls.Button;

namespace JoyDesk;

/// <summary>
/// Feel tuning sliders, deadzone radar, stick recalibration, HD rumble test,
/// controller combo shortcuts & preset packs, game blacklist, and JSON config management.
/// </summary>
public partial class MainWindow
{

    private static readonly (int Seconds, string Label)[] PowerSaveDelayOptions =
    [
        (30, "30 秒"),
        (60, "60 秒"),
        (120, "2 分钟"),
        (300, "5 分钟")
    ];

    private static readonly (int Minutes, string Label)[] AutoSleepMinuteOptions =
    [
        (5, "5 分钟"),
        (10, "10 分钟"),
        (15, "15 分钟"),
        (30, "30 分钟"),
        (60, "60 分钟")
    ];

    private void InitComboShortcutPickers()
    {
        InitComboEditorControls();

        BtPowerSaveDelayCombo.Items.Clear();
        foreach (var (sec, label) in PowerSaveDelayOptions)
            BtPowerSaveDelayCombo.Items.Add(new ComboBoxItem { Content = label, Tag = sec });

        BtAutoSleepMinCombo.Items.Clear();
        foreach (var (min, label) in AutoSleepMinuteOptions)
            BtAutoSleepMinCombo.Items.Add(new ComboBoxItem { Content = label, Tag = min });
    }

    private void LoadConfigIntoUi()
    {
        _isLoadingUi = true;
        var cfg = _engine.Config;

        RebuildPresetSelectors();
        UpdatePresetEditabilityUi();

        SpeedSlider.Value = Math.Clamp(cfg.CursorSpeed, SpeedSlider.Minimum, SpeedSlider.Maximum);
        CurveSlider.Value = Math.Clamp(cfg.AccelerationCurve, CurveSlider.Minimum, CurveSlider.Maximum);
        PrecisionSlider.Value = Math.Clamp(cfg.PrecisionMultiplier, PrecisionSlider.Minimum, PrecisionSlider.Maximum);
        BoostSlider.Value = Math.Clamp(cfg.BoostMultiplier, BoostSlider.Minimum, BoostSlider.Maximum);
        DeadzoneSlider.Value = Math.Clamp(cfg.LeftStickDeadzone, DeadzoneSlider.Minimum, DeadzoneSlider.Maximum);
        ScrollSlider.Value = Math.Clamp(cfg.ScrollSpeed, ScrollSlider.Minimum, ScrollSlider.Maximum);
        UpdateSliderReadouts();
        HighlightActiveFeelPreset(null);
        RefreshCustomFeelPresetsUi();

        InvertScrollCheck.IsChecked = cfg.InvertScrollDirection;
        StandardScrollStepsCheck.IsChecked = cfg.UseStandardScrollSteps;
        EnableComboCheck.IsChecked = cfg.EnableComboShortcuts;
        RumbleCheck.IsChecked = cfg.EnableRumbleFeedback;
        BtPowerSaveCheck.IsChecked = cfg.EnableBluetoothPowerSaving;
        SelectIntComboValue(BtPowerSaveDelayCombo, cfg.BluetoothPowerSaveDelaySec);
        BtPowerSaveDelayCombo.IsEnabled = cfg.EnableBluetoothPowerSaving;
        BtAutoSleepCheck.IsChecked = cfg.EnableAutoSleepBluetooth;
        SelectIntComboValue(BtAutoSleepMinCombo, cfg.BluetoothAutoSleepMinutes);
        BtAutoSleepMinCombo.IsEnabled = cfg.EnableAutoSleepBluetooth;
        SyncSystemSettingsUi();
        BlacklistBox.Text = string.Join(", ", cfg.GameProcessBlacklist);
        RefreshComboActionPicker();
        RefreshComboShortcutsUi();

        RefreshAllCalloutLabels();
        _isLoadingUi = false;
    }

    private static void SelectIntComboValue(System.Windows.Controls.ComboBox combo, int value)
    {
        int bestIdx = 0;
        int bestDiff = int.MaxValue;
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem item && item.Tag is int tagVal)
            {
                int diff = Math.Abs(tagVal - value);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    bestIdx = i;
                }
            }
        }
        if (combo.Items.Count > 0)
            combo.SelectedIndex = bestIdx;
    }

    private void UpdateSliderReadouts()
    {
        SpeedValText.Text = $"{SpeedSlider.Value:0}";
        CurveValText.Text = $"{CurveSlider.Value:0.00}";
        PrecisionValText.Text = $"{PrecisionSlider.Value * 100:0}%";
        BoostValText.Text = $"{BoostSlider.Value:0.0}x";
        DeadzoneValText.Text = $"{DeadzoneSlider.Value * 100:0}%";
        ScrollValText.Text = $"{ScrollSlider.Value:0.0}x";

        if (FeelSummaryBadgeText is not null)
            FeelSummaryBadgeText.Text = $"速度 {SpeedSlider.Value:0} · 曲线 {CurveSlider.Value:0.00} · 死区 {DeadzoneSlider.Value * 100:0}% · 滚轮 {ScrollSlider.Value:0.0}x";

        // Radar canvas is 72x72 -> exact center is (36, 36).
        double diameter = Math.Clamp(DeadzoneSlider.Value * 72.0, 8.0, 64.0);
        DeadzoneRing.Width = diameter;
        DeadzoneRing.Height = diameter;
        Canvas.SetLeft(DeadzoneRing, 36.0 - diameter / 2.0);
        Canvas.SetTop(DeadzoneRing, 36.0 - diameter / 2.0);
    }

    private string? _activeCustomFeelPresetName;

    private void HighlightActiveFeelPreset(string? activeTag)
    {
        if (activeTag is not null)
            _activeCustomFeelPresetName = null;

        if (FeelPresetsGrid is not null)
        {
            foreach (var child in FeelPresetsGrid.Children)
            {
                if (child is not WpfButton btn) continue;
                bool active = !string.IsNullOrEmpty(activeTag) &&
                    string.Equals(btn.Tag as string, activeTag, StringComparison.OrdinalIgnoreCase);
                btn.Background = active ? UiPalette.ActiveGreenBg : System.Windows.Media.Brushes.White;
                btn.BorderBrush = active ? UiPalette.ActiveGreen : UiPalette.BorderHairline;
                btn.Foreground = active ? UiPalette.EmeraldDarkText : UiPalette.TextPrimary;
                btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium;
            }
        }

        if (activeTag is not null || _activeCustomFeelPresetName is not null)
            RefreshCustomFeelPresetsUi();
    }

    private void RefreshCustomFeelPresetsUi()
    {
        if (CustomFeelPresetsPanel is null) return;
        CustomFeelPresetsPanel.Children.Clear();

        var list = _engine?.Config?.CustomFeelPresets;
        if (list is null || list.Count == 0)
        {
            CustomFeelPresetsPanel.Children.Add(new Border
            {
                Height = 26,
                Margin = new Thickness(0, 2, 0, 2),
                Child = new TextBlock
                {
                    Text = "暂无个人手感方案 — 调好下方参数后，在右上角输入名称并点击「+ 存为个人手感」即可一键保存",
                    FontSize = 11.5,
                    Foreground = UiPalette.TextMuted,
                    VerticalAlignment = VerticalAlignment.Center
                }
            });
            return;
        }

        foreach (var profile in list)
        {
            var captured = profile;
            bool isActive = string.Equals(_activeCustomFeelPresetName, captured.Name, StringComparison.OrdinalIgnoreCase);

            var chip = new Border
            {
                Background = isActive ? UiPalette.ActiveGreenBg : UiPalette.SlateSoftBg,
                BorderBrush = isActive ? UiPalette.ActiveGreen : UiPalette.BorderHairline,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(13),
                Padding = new Thickness(10, 0, 5, 0),
                Height = 26,
                Margin = new Thickness(0, 2, 6, 2),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = $"速度 {captured.CursorSpeed:0} · 曲线 {captured.AccelerationCurve:0.00} · 死区 {captured.LeftStickDeadzone * 100:0}% · 滚轮 {captured.ScrollSpeed:0.0}x · 减速 {captured.PrecisionMultiplier * 100:0}% · 加速 {captured.BoostMultiplier:0.0}x"
            };

            var row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var applyBtn = new WpfButton
            {
                Content = captured.Name,
                Style = (Style)FindResource("GhostTextButtonStyle"),
                Height = 22,
                Padding = new Thickness(2, 0, 4, 0),
                FontSize = 11.5,
                FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Medium,
                Foreground = isActive ? UiPalette.EmeraldDarkText : UiPalette.TextPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            applyBtn.Click += (_, _) => ApplyCustomFeelPreset(captured);

            var delBtn = new WpfButton
            {
                Content = "×",
                Style = (Style)FindResource("GhostTextButtonStyle"),
                Width = 18,
                Height = 18,
                Padding = new Thickness(0),
                FontSize = 12,
                Foreground = UiPalette.TextMuted,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = $"删除「{captured.Name}」",
                Cursor = System.Windows.Input.Cursors.Hand
            };
            delBtn.Click += (_, _) => DeleteCustomFeelPreset(captured.Name);

            row.Children.Add(applyBtn);
            row.Children.Add(delBtn);
            chip.Child = row;
            CustomFeelPresetsPanel.Children.Add(chip);
        }
    }

    private void SaveCustomFeelPresetBtn_Click(object sender, RoutedEventArgs e)
    {
        string name = (NewFeelPresetNameBox?.Text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            ShowToast("请先输入个人手感方案名称");
            NewFeelPresetNameBox?.Focus();
            return;
        }
        if (name.Length > 20)
            name = name[..20];

        var profile = new FeelPresetProfile
        {
            Name = name,
            CursorSpeed = Math.Round(SpeedSlider.Value, 1),
            AccelerationCurve = Math.Round(CurveSlider.Value, 2),
            PrecisionMultiplier = Math.Round(PrecisionSlider.Value, 2),
            BoostMultiplier = Math.Round(BoostSlider.Value, 2),
            LeftStickDeadzone = Math.Round(DeadzoneSlider.Value, 2),
            ScrollSpeed = Math.Round(ScrollSlider.Value, 2)
        };

        lock (AppConfig.ConfigSyncRoot)
        {
            var list = _engine.Config.CustomFeelPresets;
            int idx = list.FindIndex(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
                list[idx] = profile;
            else
                list.Add(profile);
        }

        _activeCustomFeelPresetName = name;
        HighlightActiveFeelPreset(null);
        _engine.Config.Save();
        if (NewFeelPresetNameBox is not null) NewFeelPresetNameBox.Text = "";
        RefreshCustomFeelPresetsUi();
        ShowToast($"已保存个人手感方案「{name}」");
    }

    private void ApplyCustomFeelPreset(FeelPresetProfile profile)
    {
        _isLoadingUi = true;
        SpeedSlider.Value = Math.Clamp(profile.CursorSpeed, SpeedSlider.Minimum, SpeedSlider.Maximum);
        CurveSlider.Value = Math.Clamp(profile.AccelerationCurve, CurveSlider.Minimum, CurveSlider.Maximum);
        PrecisionSlider.Value = Math.Clamp(profile.PrecisionMultiplier, PrecisionSlider.Minimum, PrecisionSlider.Maximum);
        BoostSlider.Value = Math.Clamp(profile.BoostMultiplier, BoostSlider.Minimum, BoostSlider.Maximum);
        DeadzoneSlider.Value = Math.Clamp(profile.LeftStickDeadzone, DeadzoneSlider.Minimum, DeadzoneSlider.Maximum);
        ScrollSlider.Value = Math.Clamp(profile.ScrollSpeed, ScrollSlider.Minimum, ScrollSlider.Maximum);
        _isLoadingUi = false;

        _sliderSaveTimer?.Stop();
        _engine.Config.CursorSpeed = profile.CursorSpeed;
        _engine.Config.AccelerationCurve = profile.AccelerationCurve;
        _engine.Config.PrecisionMultiplier = profile.PrecisionMultiplier;
        _engine.Config.BoostMultiplier = profile.BoostMultiplier;
        _engine.Config.LeftStickDeadzone = profile.LeftStickDeadzone;
        _engine.Config.RightStickDeadzone = Math.Clamp(Math.Round(profile.LeftStickDeadzone + 0.03, 2), 0.04, 0.35);
        _engine.Config.ScrollSpeed = profile.ScrollSpeed;
        UpdateSliderReadouts();
        _activeCustomFeelPresetName = profile.Name;
        HighlightActiveFeelPreset(null);
        RefreshCustomFeelPresetsUi();
        _engine.Config.Save();
        ShowToast($"已应用个人手感「{profile.Name}」");
    }

    private void DeleteCustomFeelPreset(string name)
    {
        int removed;
        lock (AppConfig.ConfigSyncRoot)
        {
            removed = _engine.Config.CustomFeelPresets.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        }
        if (removed > 0)
        {
            if (string.Equals(_activeCustomFeelPresetName, name, StringComparison.OrdinalIgnoreCase))
                _activeCustomFeelPresetName = null;
            _engine.Config.Save();
            RefreshCustomFeelPresetsUi();
            ShowToast($"已删除个人手感方案「{name}」");
        }
    }

    private void FeelPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not WpfButton btn || btn.Tag is not string preset) return;

        (double speed, double curve, double precision, double boost, double deadzone, double scroll, string name) = preset switch
        {
            "Precise"   => (26.0, 1.55, 0.25, 1.8, 0.10, 1.4, "精准绘图"),
            "Fast"      => (58.0, 1.15, 0.34, 2.5, 0.11, 3.2, "极速双屏"),
            "Couch"     => (44.0, 1.25, 0.36, 2.2, 0.14, 2.8, "沙发追剧"),
            "AntiDrift" => (36.0, 1.35, 0.34, 2.0, 0.20, 1.8, "防漂移"),
            "OneHand"   => (32.0, 1.42, 0.30, 2.1, 0.13, 1.6, "单手轻移"),
            _           => (38.0, 1.28, 0.34, 2.0, 0.12, 2.0, "标准办公")
        };

        _isLoadingUi = true;
        SpeedSlider.Value = speed;
        CurveSlider.Value = curve;
        PrecisionSlider.Value = precision;
        BoostSlider.Value = boost;
        DeadzoneSlider.Value = deadzone;
        ScrollSlider.Value = scroll;
        _isLoadingUi = false;

        _sliderSaveTimer?.Stop();
        _engine.Config.CursorSpeed = speed;
        _engine.Config.AccelerationCurve = curve;
        _engine.Config.PrecisionMultiplier = precision;
        _engine.Config.BoostMultiplier = boost;
        _engine.Config.LeftStickDeadzone = deadzone;
        _engine.Config.RightStickDeadzone = Math.Clamp(Math.Round(deadzone + 0.03, 2), 0.04, 0.35);
        _engine.Config.ScrollSpeed = scroll;
        UpdateSliderReadouts();
        HighlightActiveFeelPreset(preset);
        _engine.Config.Save();
        ShowToast($"已应用「{name}」游标配置");
    }

    private void RecalibrateBtn_Click(object sender, RoutedEventArgs e)
    {
        _engine.RecalibrateSticks();
        ShowToast("正在重新校准摇杆中点，请松手保持回中");
    }

    private void TestRumbleBtn_Click(object sender, RoutedEventArgs e)
    {
        _engine.TestRumble();
        ShowToast("已发送 HD 震动测试脉冲");
    }

    private void ResetFeelBtn_Click(object sender, RoutedEventArgs e)
    {
        var def = new AppConfig();
        _isLoadingUi = true;
        SpeedSlider.Value = def.CursorSpeed;
        CurveSlider.Value = def.AccelerationCurve;
        PrecisionSlider.Value = def.PrecisionMultiplier;
        BoostSlider.Value = def.BoostMultiplier;
        DeadzoneSlider.Value = def.LeftStickDeadzone;
        ScrollSlider.Value = def.ScrollSpeed;
        InvertScrollCheck.IsChecked = def.InvertScrollDirection;
        StandardScrollStepsCheck.IsChecked = def.UseStandardScrollSteps;
        _isLoadingUi = false;

        _sliderSaveTimer?.Stop();
        _engine.Config.CursorSpeed = def.CursorSpeed;
        _engine.Config.AccelerationCurve = def.AccelerationCurve;
        _engine.Config.PrecisionMultiplier = def.PrecisionMultiplier;
        _engine.Config.BoostMultiplier = def.BoostMultiplier;
        _engine.Config.LeftStickDeadzone = def.LeftStickDeadzone;
        _engine.Config.RightStickDeadzone = def.RightStickDeadzone;
        _engine.Config.ScrollSpeed = def.ScrollSpeed;
        _engine.Config.InvertScrollDirection = def.InvertScrollDirection;
        _engine.Config.UseStandardScrollSteps = def.UseStandardScrollSteps;
        UpdateSliderReadouts();
        HighlightActiveFeelPreset("Standard");
        _engine.Config.Save();
        ShowToast("已恢复默认手感设置");
    }

    private System.Windows.Threading.DispatcherTimer? _sliderSaveTimer;

    private void FlushPendingSliderSave()
    {
        if (_sliderSaveTimer is { IsEnabled: true })
        {
            _sliderSaveTimer.Stop();
            _engine.Config.Save();
        }
    }

    private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isLoadingUi || SpeedValText is null || CurveValText is null || PrecisionValText is null || BoostValText is null || DeadzoneValText is null || ScrollValText is null)
            return;

        double dz = Math.Round(DeadzoneSlider.Value, 2);
        _engine.Config.CursorSpeed = Math.Round(SpeedSlider.Value, 1);
        _engine.Config.AccelerationCurve = Math.Round(CurveSlider.Value, 2);
        _engine.Config.PrecisionMultiplier = Math.Round(PrecisionSlider.Value, 2);
        _engine.Config.BoostMultiplier = Math.Round(BoostSlider.Value, 2);
        _engine.Config.LeftStickDeadzone = dz;
        _engine.Config.RightStickDeadzone = Math.Clamp(Math.Round(dz + 0.03, 2), 0.04, 0.35);
        _engine.Config.ScrollSpeed = Math.Round(ScrollSlider.Value, 1);
        UpdateSliderReadouts();
        HighlightActiveFeelPreset(null);

        if (_sliderSaveTimer is null)
        {
            _sliderSaveTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };
            _sliderSaveTimer.Tick += (_, _) =>
            {
                _sliderSaveTimer.Stop();
                _engine.Config.Save();
            };
        }
        _sliderSaveTimer.Stop();
        _sliderSaveTimer.Start();
    }

    private void OptionCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi) return;
        _engine.Config.InvertScrollDirection = InvertScrollCheck.IsChecked == true;
        _engine.Config.UseStandardScrollSteps = StandardScrollStepsCheck.IsChecked == true;
        _engine.Config.EnableComboShortcuts = EnableComboCheck.IsChecked == true;
        _engine.Config.EnableRumbleFeedback = RumbleCheck.IsChecked == true;
        _engine.Config.Save();
        _engine.SyncActiveMappings();
        RefreshConflictDetectionUi();
    }

    private void PowerSaveOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi) return;
        bool powerSave = BtPowerSaveCheck.IsChecked == true;
        bool autoSleep = BtAutoSleepCheck.IsChecked == true;
        BtPowerSaveDelayCombo.IsEnabled = powerSave;
        BtAutoSleepMinCombo.IsEnabled = autoSleep;
        _engine.Config.EnableBluetoothPowerSaving = powerSave;
        _engine.Config.EnableAutoSleepBluetooth = autoSleep;
        _engine.Config.Save();
        _engine.SyncActiveMappings();
    }

    private void PowerSaveCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoadingUi) return;
        if (BtPowerSaveDelayCombo.SelectedItem is ComboBoxItem secItem && secItem.Tag is int sec)
            _engine.Config.BluetoothPowerSaveDelaySec = sec;
        if (BtAutoSleepMinCombo.SelectedItem is ComboBoxItem minItem && minItem.Tag is int min)
            _engine.Config.BluetoothAutoSleepMinutes = min;
        _engine.Config.Save();
        _engine.SyncActiveMappings();
    }

    private void SyncSystemSettingsUi()
    {
        bool prevLoading = _isLoadingUi;
        _isLoadingUi = true;
        try
        {
            var cfg = _engine.Config;
            bool registryAutoStart = AutoStartHelper.IsEnabled();
            bool startMinEffective = cfg.ShowTrayIcon && (cfg.StartMinimizedToTray || (registryAutoStart && AutoStartHelper.IsMinimizedEnabled()));
            SysAutoStartCheck.IsChecked = registryAutoStart;
            SysShowTrayIconCheck.IsChecked = cfg.ShowTrayIcon;
            SysStartMinimizedCheck.IsChecked = startMinEffective;
            SysMinimizeOnCloseCheck.IsChecked = cfg.ShowTrayIcon && cfg.MinimizeToTrayOnClose;
            SysTakeoverOnStartCheck.IsChecked = cfg.TakeoverEnabledOnStart;
            SysAutoPauseGameCheck.IsChecked = cfg.AutoPauseInGames;
            if (ConfigFilePathText is not null)
                ConfigFilePathText.Text = AppConfig.ConfigPath;
            UpdateTrayDependentToggleStates();
            UpdateElevationStatusUi();
        }
        finally
        {
            _isLoadingUi = prevLoading;
        }
    }

    private static bool IsRunningAsAdministrator()
    {
        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            var principal = new System.Security.Principal.WindowsPrincipal(identity);
            return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    private void UpdateElevationStatusUi()
    {
        bool isAdmin = IsRunningAsAdministrator();
        SysElevationStatusText.Text = isAdmin
            ? "当前已以管理员权限运行，可直接操控任务管理器与提权窗口"
            : "当前为标准权限，遇任务管理器等提权窗口时可重启提权";
        SysRestartAdminBtn.Content = isAdmin ? "已提权" : "以管理员重启";
        SysRestartAdminBtn.IsEnabled = !isAdmin;
    }

    private void RestartAsAdmin_Click(object sender, RoutedEventArgs e)
    {
        if (IsRunningAsAdministrator()) return;
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath)) return;
        try
        {
            var psi = new ProcessStartInfo(exePath)
            {
                Arguments = "--elevated-restart",
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
            if (System.Windows.Application.Current is App app)
                app.ExitApp();
            else
                Close();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            ShowToast("已取消管理员权限提升");
        }
        catch (Exception ex)
        {
            ShowToast($"提权重启失败：{ex.Message}");
        }
    }

    private void UpdateTrayDependentToggleStates()
    {
        bool trayOn = _engine.Config.ShowTrayIcon;
        SysStartMinimizedCheck.IsEnabled = trayOn;
        SysMinimizeOnCloseCheck.IsEnabled = trayOn;
        SysStartMinimizedRow.Opacity = trayOn ? 1.0 : 0.48;
        SysMinimizeOnCloseRow.Opacity = trayOn ? 1.0 : 0.48;
        string? disabledTip = trayOn ? null : "请先开启「显示系统托盘图标」";
        SysStartMinimizedRow.ToolTip = disabledTip;
        SysMinimizeOnCloseRow.ToolTip = disabledTip;
    }


    private void SysAutoStartCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi) return;
        bool enable = SysAutoStartCheck.IsChecked == true;
        var cfg = _engine.Config;
        cfg.AutoStartWithWindows = enable;
        cfg.Save();
        AutoStartHelper.SetEnabled(enable, cfg.ShowTrayIcon && cfg.StartMinimizedToTray);
        ShowToast(enable ? "已开启开机自动启动" : "已关闭开机自动启动");
    }

    private void SysStartMinimizedCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi) return;
        bool enable = SysStartMinimizedCheck.IsChecked == true;
        var cfg = _engine.Config;
        cfg.StartMinimizedToTray = cfg.ShowTrayIcon && enable;
        cfg.Save();
        if (AutoStartHelper.IsEnabled())
            AutoStartHelper.SetEnabled(true, cfg.StartMinimizedToTray);
        ShowToast(cfg.StartMinimizedToTray ? "已开启静默启动到托盘" : "已关闭静默启动");
    }

    private void SysShowTrayIconCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi) return;
        bool show = SysShowTrayIconCheck.IsChecked == true;
        var cfg = _engine.Config;
        cfg.ShowTrayIcon = show;
        if (!show)
        {
            cfg.StartMinimizedToTray = false;
            cfg.MinimizeToTrayOnClose = false;
            _isLoadingUi = true;
            SysStartMinimizedCheck.IsChecked = false;
            SysMinimizeOnCloseCheck.IsChecked = false;
            _isLoadingUi = false;
            if (AutoStartHelper.IsEnabled())
                AutoStartHelper.SetEnabled(true, startMinimized: false);
        }
        UpdateTrayDependentToggleStates();
        cfg.Save();
        (System.Windows.Application.Current as App)?.SetTrayVisible(show);
        ShowToast(show ? "已显示系统托盘图标" : "已隐藏托盘图标（关闭窗口将直接退出）");
    }

    private void SysMinimizeOnCloseCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi) return;
        bool enable = SysMinimizeOnCloseCheck.IsChecked == true;
        var cfg = _engine.Config;
        cfg.MinimizeToTrayOnClose = cfg.ShowTrayIcon && enable;
        cfg.Save();
        ShowToast(cfg.MinimizeToTrayOnClose ? "关闭窗口时将最小化到托盘" : "关闭窗口时将直接退出程序");
    }

    private void SysTakeoverOnStartCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi) return;
        bool enable = SysTakeoverOnStartCheck.IsChecked == true;
        _engine.Config.TakeoverEnabledOnStart = enable;
        _engine.Config.Save();
        ShowToast(enable ? "启动后将默认开启桌面接管" : "启动后将默认暂停桌面接管");
    }

    private void SysAutoPauseGameCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_isLoadingUi) return;
        bool enable = SysAutoPauseGameCheck.IsChecked == true;
        _engine.Config.AutoPauseInGames = enable;
        _engine.Config.Save();
        _engine.SyncActiveMappings();
        ShowToast(enable ? "已开启游戏时自动让出手柄" : "已关闭游戏时自动让出");
    }

    private void OpenConfigFolder_Click(object sender, RoutedEventArgs e)
    {
        _engine.Config.Save();
        try
        {
            string? dir = System.IO.Path.GetDirectoryName(AppConfig.ConfigPath);
            if (!string.IsNullOrWhiteSpace(dir))
                Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
        }
        catch { }
    }

    private void ExitAppFromSettings_Click(object sender, RoutedEventArgs e)
    {
        if (System.Windows.Application.Current is App app)
            app.ExitApp();
        else
            Close();
    }

    private void RefreshComboActionPicker()
    {
        RenderComboActionCategoryItems();
    }

    private void RefreshComboShortcutsUi()
    {
        if (ComboShortcutsPanel is null) return;
        ComboShortcutsPanel.Children.Clear();
        foreach (var rule in _engine.Config.ComboShortcuts)
        {
            var captured = rule;
            string actionLabel = _engine.Config.FormatActionLabelWithMacros(rule.Action);
            var chipStack = new StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            chipStack.Children.Add(new TextBlock
            {
                Text = $"{rule.DisplayChord} → {actionLabel}",
                FontSize = 11,
                Foreground = UiPalette.EmeraldDarkText,
                VerticalAlignment = VerticalAlignment.Center
            });

            var removeBtn = new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = new CornerRadius(8),
                Margin = new Thickness(5, 0, -2, 0),
                Background = System.Windows.Media.Brushes.Transparent,
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = $"移除组合键 {rule.DisplayChord}",
                Child = new TextBlock
                {
                    Text = "×",
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = UiPalette.EmeraldDarkText,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, -1, 0, 0)
                }
            };
            removeBtn.MouseEnter += (_, _) => removeBtn.Background = UiPalette.ActiveGreenBorder;
            removeBtn.MouseLeave += (_, _) => removeBtn.Background = System.Windows.Media.Brushes.Transparent;
            removeBtn.MouseLeftButtonDown += (_, ev) =>
            {
                ev.Handled = true;
                lock (AppConfig.ConfigSyncRoot)
                    _engine.Config.ComboShortcuts.Remove(captured);
                _engine.Config.Save();
                _engine.SyncActiveMappings();
                RefreshComboShortcutsUi();
                ShowToast($"已移除组合键 {captured.DisplayChord}");
            };
            chipStack.Children.Add(removeBtn);

            var chip = new Border
            {
                Background = UiPalette.ActiveGreenBg,
                BorderBrush = UiPalette.ActiveGreenBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(9, 3, 7, 3),
                Margin = new Thickness(0, 0, 5, 5),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = $"{rule.DisplayChord} → {actionLabel}（点击编辑）",
                Child = chipStack
            };
            chip.MouseLeftButtonDown += (_, _) => OpenComboEditorForRule(captured);
            ComboShortcutsPanel.Children.Add(chip);
        }
        RefreshConflictDetectionUi();
    }

    private void ApplyComboPack_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not WpfButton btn || btn.Tag is not string packName) return;
        int count;
        lock (AppConfig.ConfigSyncRoot)
        {
            _engine.Config.ComboShortcuts = PresetCatalog.CreateComboPack(packName);
            _engine.Config.EnableComboShortcuts = true;
            count = _engine.Config.ComboShortcuts.Count;
        }
        bool prevLoading = _isLoadingUi;
        _isLoadingUi = true;
        EnableComboCheck.IsChecked = true;
        _isLoadingUi = prevLoading;
        _engine.Config.Save();
        _engine.SyncActiveMappings();
        RefreshComboShortcutsUi();
        ShowToast($"已切换至「{packName}」（{count} 组）");
    }

    private void SaveBlacklist_Click(object sender, RoutedEventArgs e)
    {
        var items = BlacklistBox.Text
            .Split([',', '，', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.ToLowerInvariant().Replace(".exe", ""))
            .Distinct()
            .ToList();
        lock (AppConfig.ConfigSyncRoot)
        {
            _engine.Config.GameProcessBlacklist = items;
        }
        _engine.Config.Save();
        BlacklistBox.Text = string.Join(", ", items);
        ShowToast($"已保存游戏免打扰名单（{items.Count} 项）");
    }

    private void OpenConfig_Click(object sender, RoutedEventArgs e)
    {
        _engine.Config.Save();
        try { Process.Start(new ProcessStartInfo(AppConfig.ConfigPath) { UseShellExecute = true }); } catch { }
    }

    private void ReloadConfig_Click(object sender, RoutedEventArgs e)
    {
        _sliderSaveTimer?.Stop();
        _engine.ReloadConfig(AppConfig.Load());
        RefreshFromConfig();
        (System.Windows.Application.Current as App)?.SetTrayVisible(_engine.Config.ShowTrayIcon);
        ShowToast("已重新加载配置文件");
    }
}
