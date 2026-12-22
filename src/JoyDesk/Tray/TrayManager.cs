using System.Diagnostics;
using System.Drawing;
using JoyDesk.Core;
using JoyDesk.Models;
using WinForms = System.Windows.Forms;

namespace JoyDesk.Tray;

/// <summary>
/// Manages the Windows System Tray icon, dynamic preset context menu, and three-line hover tooltip.
/// </summary>
internal sealed class TrayManager : IDisposable
{
    private readonly JoyDeskEngine _engine;
    private readonly Action _onShowMainWindow;
    private readonly Action<string> _onApplyPreset;
    private readonly Action _onExitApp;

    private readonly WinForms.NotifyIcon _trayIcon;
    private readonly WinForms.ToolStripMenuItem _toggleMenuItem;
    private readonly WinForms.ToolStripMenuItem _presetMenu;
    private readonly Icon _defaultIcon;
    private EngineSnapshot? _lastSnap;
    private string _lastTooltip = "";
    private string _lastToggleText = "";

    public TrayManager(
        JoyDeskEngine engine,
        Action onShowMainWindow,
        Action<string> onApplyPreset,
        Action onExitApp)
    {
        _engine = engine;
        _onShowMainWindow = onShowMainWindow;
        _onApplyPreset = onApplyPreset;
        _onExitApp = onExitApp;

        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("打开 JoyDesk 设置界面", null, (_, _) => _onShowMainWindow());

        _toggleMenuItem = new WinForms.ToolStripMenuItem("暂停桌面接管", null, (_, _) =>
        {
            _engine.ToggleTakeover();
            UpdateStatus();
        });
        menu.Items.Add(_toggleMenuItem);

        _presetMenu = new WinForms.ToolStripMenuItem("切换场景预设");
        _presetMenu.DropDownOpening += (_, _) => RebuildPresetMenuItems();
        RebuildPresetMenuItems();
        menu.Items.Add(_presetMenu);

        menu.Items.Add("打开 Windows 蓝牙设置", null, (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true }); } catch { }
        });
        menu.Items.Add("打开配置文件 (JSON)", null, (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(AppConfig.ConfigPath) { UseShellExecute = true }); } catch { }
        });

        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("退出 JoyDesk", null, (_, _) => _onExitApp());

        _defaultIcon = TrayIconRenderer.LoadAppIcon();
        _trayIcon = new WinForms.NotifyIcon
        {
            Icon = _defaultIcon,
            Text = "JoyDesk\n连接方式：未连接\n状态：等待连接",
            Visible = _engine.Config.ShowTrayIcon,
            ContextMenuStrip = menu
        };
        _trayIcon.DoubleClick += (_, _) => _onShowMainWindow();

        UpdateStatus();
    }

    public void SetVisible(bool visible)
    {
        if (_trayIcon.Visible != visible)
            _trayIcon.Visible = visible;
    }

    private void RebuildPresetMenuItems()
    {
        for (int i = _presetMenu.DropDownItems.Count - 1; i >= 0; i--)
        {
            var old = _presetMenu.DropDownItems[i];
            _presetMenu.DropDownItems.RemoveAt(i);
            old.Dispose();
        }
        string activePreset = _engine.Config.ActivePreset;
        foreach (string name in _engine.Config.GetAllPresetNames())
        {
            string presetName = name;
            var item = new WinForms.ToolStripMenuItem(presetName, null, (_, _) => _onApplyPreset(presetName))
            {
                Checked = string.Equals(presetName, activePreset, StringComparison.OrdinalIgnoreCase)
            };
            _presetMenu.DropDownItems.Add(item);
        }
    }

    public void UpdateStatus(EngineSnapshot? snap = null)
    {
        if (snap is not null)
            _lastSnap = snap;

        string toggleText = _engine.IsTakeoverEnabled ? "暂停桌面接管" : "开启桌面接管";
        if (!string.Equals(_lastToggleText, toggleText, StringComparison.Ordinal))
        {
            _lastToggleText = toggleText;
            _toggleMenuItem.Text = toggleText;
        }

        var current = _lastSnap;
        if (current is null) return;

        bool takeoverNow = _engine.IsTakeoverEnabled;
        string device = current.Mode switch
        {
            ControllerMode.SwitchPro => "Switch Pro",
            ControllerMode.DualJoyCon => "双持 Joy-Con",
            ControllerMode.SingleJoyConL => "单只 Joy-Con(L)",
            ControllerMode.SingleJoyConR => "单只 Joy-Con(R)",
            _ => "JoyDesk"
        };

        string tip;
        if (current.IsConnected)
        {
            string link = current.IsBluetooth ? "连接方式：蓝牙" : "连接方式：USB 有线";
            string status = current.IsPausedForGame
                ? "状态：游戏让出中"
                : takeoverNow ? "状态：接管中" : "状态：已暂停接管";
            tip = $"{device}\n{link}\n{status}";
        }
        else
        {
            tip = "JoyDesk\n连接方式：未连接\n状态：等待连接";
        }

        string bounded = tip.Length > 63 ? tip[..63] : tip;
        if (!string.Equals(_lastTooltip, bounded, StringComparison.Ordinal))
        {
            _lastTooltip = bounded;
            _trayIcon.Text = bounded;
        }

        if (_trayIcon.Icon != _defaultIcon)
            _trayIcon.Icon = _defaultIcon;
    }

    public void Dispose()
    {
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _defaultIcon.Dispose();
    }
}
