namespace JoyDesk.Models;

/// <summary>
/// Central catalog of all built-in mouse, keyboard editing, Windows system, window/browser, and media actions,
/// organized into clear functional groups with Chinese labels and shortcut hints.
/// </summary>
public static class ActionCatalog
{
    public static readonly (string Label, string Action, string Hint)[] MouseActions =
    [
        ("鼠标左键", "MouseLeft", "LMB"),
        ("双击左键", "MouseDoubleClick", "2× LMB"),
        ("鼠标右键", "MouseRight", "RMB"),
        ("双击右键", "MouseRightDoubleClick", "2× RMB"),
        ("鼠标中键", "MouseMiddle", "MMB"),
        ("双击中键", "MouseMiddleDoubleClick", "2× MMB"),
        ("侧键 · 后退", "MouseBack", "X1 后退"),
        ("侧键 · 前进", "MouseForward", "X2 前进"),
        ("左键拖拽锁", "MouseLeftHoldToggle", "按一次锁定"),
        ("向上滚轮", "MouseWheelUp", "Wheel ↑"),
        ("向下滚轮", "MouseWheelDown", "Wheel ↓"),
        ("新标签打开", "MouseCombo:Ctrl+MouseLeft", "Ctrl + 左键"),
        ("区间连选", "MouseCombo:Shift+MouseLeft", "Shift + 左键"),
        ("精准减速", "PrecisionMode", "按住减速"),
        ("极速加速", "BoostMode", "按住加速"),
        ("一键切模式", "CyclePreset", "轮换预设"),
        ("接管开关", "ToggleTakeover", "暂停/恢复"),
        ("无操作", "None", "—")
    ];

    public static readonly (string Label, string Action, string Hint)[] KeyboardActions =
    [
        ("全选", "Key:Ctrl+A", "Ctrl + A"),
        ("复制", "Key:Ctrl+C", "Ctrl + C"),
        ("剪切", "Key:Ctrl+X", "Ctrl + X"),
        ("粘贴", "Key:Ctrl+V", "Ctrl + V"),
        ("纯文本粘贴", "Key:Ctrl+Shift+V", "Ctrl + Shift + V"),
        ("撤销", "Key:Ctrl+Z", "Ctrl + Z"),
        ("重做", "Key:Ctrl+Y", "Ctrl + Y"),
        ("保存", "Key:Ctrl+S", "Ctrl + S"),
        ("新建文档", "Key:Ctrl+N", "Ctrl + N"),
        ("打开文件", "Key:Ctrl+O", "Ctrl + O"),
        ("打印", "Key:Ctrl+P", "Ctrl + P"),
        ("加粗", "Key:Ctrl+B", "Ctrl + B"),
        ("查找", "Key:Ctrl+F", "Ctrl + F"),
        ("查找替换", "Key:Ctrl+H", "Ctrl + H"),
        ("强制删除", "Key:Shift+Delete", "Shift + Del"),
        ("右键菜单键", "Key:Apps", "Apps"),
        ("回车确认", "Key:Enter", "Enter"),
        ("取消", "Key:Escape", "Esc"),
        ("Tab 切换", "Key:Tab", "Tab"),
        ("退格删除", "Key:Backspace", "Backspace"),
        ("Delete 删除", "Key:Delete", "Delete"),
        ("重命名", "Key:F2", "F2"),
        ("刷新", "Key:F5", "F5"),
        ("开发者工具", "Key:F12", "F12"),
        ("方向上", "Key:Up", "↑"),
        ("方向下", "Key:Down", "↓"),
        ("方向左", "Key:Left", "←"),
        ("方向右", "Key:Right", "→"),
        ("上一页", "Key:PageUp", "PgUp"),
        ("下一页", "Key:PageDown", "PgDn"),
        ("行首 / 顶部", "Key:Home", "Home"),
        ("行尾 / 底部", "Key:End", "End")
    ];

    public static readonly (string Label, string Action, string Hint)[] WindowsActions =
    [
        ("语音输入", "Key:Win+H", "Win + H"),
        ("快捷截屏", "Key:Win+Shift+S", "Win + Shift + S"),
        ("剪贴板历史", "Key:Win+V", "Win + V"),
        ("切换输入法", "Key:Win+Space", "Win + Space"),
        ("表情符号", "Key:Win+OemPeriod", "Win + ."),
        ("资源管理器", "Key:Win+E", "Win + E"),
        ("Windows 设置", "Key:Win+I", "Win + I"),
        ("快捷设置", "Key:Win+A", "Win + A"),
        ("通知中心", "Key:Win+N", "Win + N"),
        ("系统搜索", "Key:Win+S", "Win + S"),
        ("运行窗口", "Key:Win+R", "Win + R"),
        ("显示桌面", "Key:Win+D", "Win + D"),
        ("全部最小化", "Key:Win+M", "Win + M"),
        ("多屏投影", "Key:Win+P", "Win + P"),
        ("任务视图", "Key:Win+Tab", "Win + Tab"),
        ("关闭虚拟桌面", "Key:Win+Ctrl+F4", "Win + Ctrl + F4"),
        ("放大镜", "Key:Win+OemPlus", "Win + +"),
        ("退出放大镜", "Key:Win+Escape", "Win + Esc"),
        ("任务管理器", "Key:Ctrl+Shift+Esc", "Ctrl + Shift + Esc"),
        ("锁定电脑", "SystemLockScreen", "锁屏")
    ];

    // Backward-compatible alias for any callers referencing AiActions.
    public static (string Label, string Action, string Hint)[] AiActions => WindowsActions;

    public static readonly (string Label, string Action, string Hint)[] BrowserActions =
    [
        ("切换窗口", "Key:Alt+Tab", "Alt + Tab"),
        ("关闭窗口", "Key:Alt+F4", "Alt + F4"),
        ("左分屏", "Key:Win+Left", "Win + ←"),
        ("右分屏", "Key:Win+Right", "Win + →"),
        ("最大化窗口", "Key:Win+Up", "Win + ↑"),
        ("最小化窗口", "Key:Win+Down", "Win + ↓"),
        ("新建桌面", "Key:Win+Ctrl+D", "Win + Ctrl + D"),
        ("上一桌面", "Key:Win+Ctrl+Left", "Win + Ctrl + ←"),
        ("下一桌面", "Key:Win+Ctrl+Right", "Win + Ctrl + →"),
        ("浏览器后退", "Key:BrowserBack", "Back"),
        ("浏览器前进", "Key:BrowserForward", "Forward"),
        ("新建标签", "Key:Ctrl+T", "Ctrl + T"),
        ("关闭标签", "Key:Ctrl+W", "Ctrl + W"),
        ("恢复关闭标签", "Key:Ctrl+Shift+T", "Ctrl + Shift + T"),
        ("上一标签页", "Key:Ctrl+Shift+Tab", "Ctrl + Shift + Tab"),
        ("下一标签页", "Key:Ctrl+Tab", "Ctrl + Tab"),
        ("聚焦地址栏", "Key:Ctrl+L", "Ctrl + L"),
        ("添加书签", "Key:Ctrl+D", "Ctrl + D"),
        ("浏览历史", "Key:Ctrl+H", "Ctrl + H"),
        ("下载管理", "Key:Ctrl+J", "Ctrl + J"),
        ("无痕窗口", "Key:Ctrl+Shift+N", "Ctrl + Shift + N"),
        ("强制刷新", "Key:Ctrl+F5", "Ctrl + F5"),
        ("全屏切换", "Key:F11", "F11")
    ];

    public static readonly (string Label, string Action, string Hint)[] MediaActions =
    [
        ("播放 / 暂停", "Key:Space", "Space"),
        ("媒体播停", "Key:MediaPlayPause", "⏯"),
        ("上一曲", "Key:MediaPrevTrack", "⏮"),
        ("下一曲", "Key:MediaNextTrack", "⏭"),
        ("停止播放", "Key:MediaStop", "⏹"),
        ("音量 +", "Key:VolumeUp", "Vol +"),
        ("音量 -", "Key:VolumeDown", "Vol −"),
        ("静音", "Key:VolumeMute", "Mute"),
        ("视频静音", "Key:M", "M"),
        ("视频全屏", "Key:F", "F"),
        ("快退 5 秒", "Key:Left", "←"),
        ("快进 5 秒", "Key:Right", "→"),
        ("页面放大", "Key:Ctrl+OemPlus", "Ctrl + +"),
        ("页面缩小", "Key:Ctrl+OemMinus", "Ctrl + −"),
        ("重置缩放", "Key:Ctrl+0", "Ctrl + 0")
    ];

    public static readonly (string Label, string Action, string Hint)[] EfficiencyActions =
    [
        ("命令面板", "Key:Ctrl+Shift+P", "Ctrl + Shift + P"),
        ("快速打开文件", "Key:Ctrl+P", "Ctrl + P"),
        ("全局搜索", "Key:Ctrl+Shift+F", "Ctrl + Shift + F"),
        ("代码行注释", "Key:Ctrl+Oem2", "Ctrl + /"),
        ("格式化文档", "Key:Alt+Shift+F", "Alt + Shift + F"),
        ("切换集成终端", "Key:Ctrl+Oem3", "Ctrl + `"),
        ("选中下个匹配", "Key:Ctrl+D", "Ctrl + D"),
        ("向上移动行", "Key:Alt+Up", "Alt + ↑"),
        ("向下移动行", "Key:Alt+Down", "Alt + ↓"),
        ("切换侧边栏", "Key:Ctrl+B", "Ctrl + B"),
        ("新建编辑窗口", "Key:Ctrl+Shift+N", "Ctrl + Shift + N"),
        ("保存全部", "Key:Ctrl+Shift+S", "Ctrl + Shift + S"),
        ("屏幕录制", "Key:Win+Alt+R", "Win + Alt + R"),
        ("游戏栏截屏", "Key:Win+Alt+PrintScreen", "Win + Alt + PrtSc"),
        ("重置显卡驱动", "Key:Win+Ctrl+Shift+B", "Win+Ctrl+Shift+B"),
        ("打开任务栏搜索", "Key:Win+Q", "Win + Q")
    ];

    public static readonly (string Label, string Action, string Hint)[] ComboPresetActions =
    [
        ("Ctrl + 左键", "MouseCombo:Ctrl+MouseLeft", "新标签/跳转"),
        ("Shift + 左键", "MouseCombo:Shift+MouseLeft", "区间连选"),
        ("Alt + 左键", "MouseCombo:Alt+MouseLeft", "多光标/快捷"),
        ("Ctrl + 右键", "MouseCombo:Ctrl+MouseRight", "组合右键"),
        ("Shift + 右键", "MouseCombo:Shift+MouseRight", "扩展菜单"),
        ("Ctrl + 双击左键", "MouseCombo:Ctrl+MouseDoubleClick", "组合双击"),
        ("Ctrl + 滚轮放大", "MouseCombo:Ctrl+MouseWheelUp", "画布/网页放大"),
        ("Ctrl + 滚轮缩小", "MouseCombo:Ctrl+MouseWheelDown", "画布/网页缩小"),
        ("Shift + 滚轮左滚", "MouseCombo:Shift+MouseWheelUp", "横向左滚"),
        ("Shift + 滚轮右滚", "MouseCombo:Shift+MouseWheelDown", "横向右滚"),
        ("Alt + 滚轮上", "MouseCombo:Alt+MouseWheelUp", "精细调节 ↑"),
        ("Alt + 滚轮下", "MouseCombo:Alt+MouseWheelDown", "精细调节 ↓"),
        ("一键切模式", "CyclePreset", "轮换预设"),
        ("接管开关", "ToggleTakeover", "暂停/恢复"),
        ("锁定电脑", "SystemLockScreen", "立即锁屏")
    ];

    public static readonly (string Label, string Action, string Hint)[] StickActions =
    [
        ("光标移动", "StickCursor", "鼠标指针移动"),
        ("页面滚轮", "StickScroll", "上下/左右平滑滚动"),
        ("方向键", "StickArrows", "↑ ↓ ← →"),
        ("WASD 移动", "StickWASD", "W / A / S / D"),
        ("音量与切歌", "StickMedia", "上下音量 · 左右切歌"),
        ("禁用摇杆", "None", "无操作")
    ];

    public static string FormatLabel(string? action)
    {
        if (string.IsNullOrWhiteSpace(action) || action.Equals("None", StringComparison.OrdinalIgnoreCase))
            return "无操作";

        return action switch
        {
            "MouseLeft" => "鼠标左键",
            "MouseRight" => "鼠标右键",
            "MouseMiddle" => "鼠标中键",
            "MouseDoubleClick" => "双击左键",
            "MouseRightDoubleClick" => "双击右键",
            "MouseMiddleDoubleClick" => "双击中键",
            "MouseBack" => "侧键后退",
            "MouseForward" => "侧键前进",
            "MouseLeftHoldToggle" => "左键拖拽锁",
            "MouseWheelUp" => "向上滚轮",
            "MouseWheelDown" => "向下滚轮",
            "PrecisionMode" => "精准减速",
            "BoostMode" => "极速加速",
            "StickCursor" => "光标移动",
            "StickScroll" => "页面滚轮",
            "StickArrows" => "方向键",
            "StickWASD" => "WASD 移动",
            "StickMedia" => "音量与切歌",
            "ToggleTakeover" => "接管开关",
            "CyclePreset" => "一键切换模式",
            "SystemLockScreen" => "锁定电脑",
            "Key:Ctrl+Shift+Tab" => "上一标签页",
            "Key:Ctrl+Tab" => "下一标签页",
            "Key:Ctrl+Shift+T" => "恢复标签",
            "Key:Ctrl+Shift+V" => "纯文本粘贴",
            "Key:Ctrl+Shift+Esc" => "任务管理器",
            "Key:Win+H" => "语音输入",
            "Key:Win+Shift+S" => "快捷截屏",
            "Key:Win+V" => "剪贴板",
            "Key:Win+Space" => "切输入法",
            "Key:Win+OemPeriod" => "表情符号",
            "Key:Win+E" => "资源管理器",
            "Key:Win+I" => "Windows设置",
            "Key:Win+A" => "快捷设置",
            "Key:Win+S" => "系统搜索",
            "Key:Win+R" => "运行窗口",
            "Key:Win+Tab" => "任务视图",
            "Key:Win+Left" => "左分屏",
            "Key:Win+Right" => "右分屏",
            "Key:Win+Up" => "最大化窗口",
            "Key:Win+Down" => "最小化窗口",
            "Key:Win+Ctrl+D" => "新建桌面",
            "Key:Win+Ctrl+Left" => "上一桌面",
            "Key:Win+Ctrl+Right" => "下一桌面",
            "Key:Enter" => "回车确认",
            "Key:Escape" => "取消 Esc",
            "Key:Tab" => "Tab 切换",
            "Key:Backspace" => "退格删除",
            "Key:Delete" => "Delete 删除",
            "Key:Home" => "行首 / 顶部",
            "Key:End" => "行尾 / 底部",
            "Key:Ctrl+X" => "剪切",
            "Key:Ctrl+C" => "复制",
            "Key:Ctrl+V" => "粘贴",
            "Key:Ctrl+Z" => "撤销",
            "Key:Ctrl+Y" => "重做",
            "Key:Ctrl+S" => "保存",
            "Key:Ctrl+F" => "查找",
            "Key:Ctrl+H" => "查找替换",
            "Key:Ctrl+N" => "新建文档",
            "Key:Ctrl+O" => "打开文件",
            "Key:Ctrl+P" => "打印",
            "Key:Ctrl+B" => "加粗",
            "Key:Ctrl+L" => "聚焦地址栏",
            "Key:Ctrl+D" => "添加书签",
            "Key:Ctrl+J" => "下载管理",
            "Key:Ctrl+Shift+N" => "无痕窗口",
            "Key:Shift+Delete" => "强制删除",
            "Key:Apps" => "右键菜单键",
            "Key:Ctrl+A" => "全选",
            "Key:Ctrl+W" => "关闭标签",
            "Key:Ctrl+T" => "新建标签",
            "Key:Ctrl+OemPlus" => "页面放大",
            "Key:Ctrl+OemMinus" => "页面缩小",
            "Key:Ctrl+0" => "重置缩放",
            "Key:Ctrl+F5" => "强制刷新",
            "Key:F2" => "重命名",
            "Key:F5" => "刷新页面",
            "Key:F11" => "全屏切换",
            "Key:F12" => "开发者工具",
            "Key:F" => "视频全屏",
            "Key:M" => "视频静音",
            "Key:Alt+Tab" => "切换窗口",
            "Key:Alt+F4" => "关闭窗口",
            "Key:Win+D" => "显示桌面",
            "Key:Win+M" => "全部最小化",
            "Key:Win+N" => "通知中心",
            "Key:Win+P" => "多屏投影",
            "Key:Win+Ctrl+F4" => "关闭虚拟桌面",
            "Key:Win+OemPlus" => "放大镜",
            "Key:Win+Escape" => "退出放大镜",
            "Key:BrowserBack" => "后退",
            "Key:BrowserForward" => "前进",
            "Key:VolumeUp" => "音量 +",
            "Key:VolumeDown" => "音量 -",
            "Key:VolumeMute" => "静音",
            "Key:Space" => "播放/暂停",
            "Key:MediaPlayPause" => "媒体播停",
            "Key:MediaPrevTrack" => "上一曲",
            "Key:MediaNextTrack" => "下一曲",
            "Key:MediaStop" => "停止播放",
            "Key:Up" => "方向上",
            "Key:Down" => "方向下",
            "Key:Left" => "方向左",
            "Key:Right" => "方向右",
            "Key:PageUp" => "上一页",
            "Key:PageDown" => "下一页",
            _ when action.StartsWith("Macro:", StringComparison.OrdinalIgnoreCase) => "自定义宏",
            _ when action.StartsWith("MouseCombo:", StringComparison.OrdinalIgnoreCase) => FormatMouseComboLabel(action[11..]),
            _ when action.StartsWith("Key:", StringComparison.OrdinalIgnoreCase) => action[4..],
            _ => action
        };
    }

    private static string FormatMouseComboLabel(string spec)
    {
        var parts = spec.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return spec;
        string mouseName = parts[^1].ToUpperInvariant() switch
        {
            "MOUSELEFT" or "LEFT" or "LMB" => "左键",
            "MOUSEDOUBLECLICK" or "MOUSELEFTDOUBLECLICK" or "LEFTDOUBLE" => "双击左键",
            "MOUSERIGHT" or "RIGHT" or "RMB" => "右键",
            "MOUSERIGHTDOUBLECLICK" or "RIGHTDOUBLE" => "双击右键",
            "MOUSEMIDDLE" or "MIDDLE" or "MMB" => "中键",
            "MOUSEMIDDLEDOUBLECLICK" or "MIDDLEDOUBLE" => "双击中键",
            "MOUSEBACK" or "X1" => "侧键后退",
            "MOUSEFORWARD" or "X2" => "侧键前进",
            "MOUSEWHEELUP" or "WHEELUP" => "滚轮上",
            "MOUSEWHEELDOWN" or "WHEELDOWN" => "滚轮下",
            _ => parts[^1]
        };
        if (parts.Length == 1) return mouseName;
        return $"{string.Join("+", parts[..^1])}+{mouseName}";
    }
}
