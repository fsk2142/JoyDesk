namespace JoyDesk.Models;

/// <summary>
/// A controller button/stick-direction chord rule supporting 2 to 4 simultaneous inputs
/// (e.g., L + A -> Copy, L + R + X -> Screenshot, L + 左摇杆↑ -> VolumeUp).
/// Fully backward-compatible with legacy 2-key (ModifierKey + TriggerKey) JSON entries.
/// </summary>
public sealed class ComboShortcutRule
{
    public const int MaxComboKeys = 4;

    public string ModifierKey { get; set; } = "L";
    public string TriggerKey { get; set; } = "R";
    public List<string> Keys { get; set; } = [];
    public string Action { get; set; } = "CyclePreset";
    public bool Enabled { get; set; } = true;

    private static readonly Dictionary<string, string> CanonicalKeyTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        ["A"] = "A", ["B"] = "B", ["X"] = "X", ["Y"] = "Y",
        ["L"] = "L", ["R"] = "R", ["ZL"] = "ZL", ["ZR"] = "ZR",
        ["Plus"] = "Plus", ["Minus"] = "Minus", ["Home"] = "Home", ["Capture"] = "Capture",
        ["LStick"] = "LStick", ["RStick"] = "RStick",
        ["DpadUp"] = "DpadUp", ["DpadDown"] = "DpadDown", ["DpadLeft"] = "DpadLeft", ["DpadRight"] = "DpadRight",
        ["LStickUp"] = "LStickUp", ["LStickDown"] = "LStickDown", ["LStickLeft"] = "LStickLeft", ["LStickRight"] = "LStickRight",
        ["RStickUp"] = "RStickUp", ["RStickDown"] = "RStickDown", ["RStickLeft"] = "RStickLeft", ["RStickRight"] = "RStickRight"
    };

    private static string CanonicalizeKeyToken(string raw)
    {
        string trimmed = raw.Trim();
        return CanonicalKeyTokens.TryGetValue(trimmed, out string? canonical) ? canonical : trimmed;
    }

    public static bool IsStickDirectionKey(string? key) =>
        IsLeftStickDirectionKey(key) || IsRightStickDirectionKey(key);

    public static bool IsLeftStickDirectionKey(string? key) =>
        string.Equals(key, "LStickUp", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, "LStickDown", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, "LStickLeft", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, "LStickRight", StringComparison.OrdinalIgnoreCase);

    public static bool IsRightStickDirectionKey(string? key) =>
        string.Equals(key, "RStickUp", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, "RStickDown", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, "RStickLeft", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(key, "RStickRight", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<string> GetEffectiveKeys()
    {
        var result = new List<string>(MaxComboKeys);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (Keys is { Count: > 0 })
        {
            foreach (var raw in Keys)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string k = CanonicalizeKeyToken(raw);
                if (seen.Add(k))
                {
                    result.Add(k);
                    if (result.Count >= MaxComboKeys) break;
                }
            }
        }

        if (result.Count < 2)
        {
            result.Clear();
            seen.Clear();
            if (!string.IsNullOrWhiteSpace(ModifierKey))
            {
                string mk = CanonicalizeKeyToken(ModifierKey);
                if (seen.Add(mk)) result.Add(mk);
            }
            if (!string.IsNullOrWhiteSpace(TriggerKey))
            {
                string tk = CanonicalizeKeyToken(TriggerKey);
                if (seen.Add(tk)) result.Add(tk);
            }
        }

        return result;
    }

    public bool NormalizeKeys()
    {
        var effective = GetEffectiveKeys();
        if (effective.Count < 2) return false;
        Keys = [.. effective];
        ModifierKey = effective[0];
        TriggerKey = effective[^1];
        return true;
    }

    public string CanonicalSignature =>
        string.Join("+", GetEffectiveKeys().OrderBy(k => k, StringComparer.OrdinalIgnoreCase));

    public string DisplayChord =>
        string.Join(" + ", GetEffectiveKeys().Select(FormatKeyShort));

    public static string FormatKeyShort(string? key) => key switch
    {
        "DpadUp" => "↑",
        "DpadDown" => "↓",
        "DpadLeft" => "←",
        "DpadRight" => "→",
        "Minus" => "−",
        "Plus" => "+",
        "LStick" => "L3",
        "RStick" => "R3",
        "Capture" => "截图",
        "Home" => "Home",
        "LStickUp" => "左摇杆↑",
        "LStickDown" => "左摇杆↓",
        "LStickLeft" => "左摇杆←",
        "LStickRight" => "左摇杆→",
        "RStickUp" => "右摇杆↑",
        "RStickDown" => "右摇杆↓",
        "RStickLeft" => "右摇杆←",
        "RStickRight" => "右摇杆→",
        _ => key ?? ""
    };
}

/// <summary>
/// Built-in 3 clean modes (鼠标模式 / 办公模式 / 游戏模式) and built-in controller combo shortcut packs.
/// </summary>
public static class PresetCatalog
{
    public const string DefaultPresetName = "鼠标模式";

    public static readonly string[] BuiltInPresetNames =
    [
        "鼠标模式",
        "办公模式",
        "游戏模式"
    ];

    public static readonly string[] AllPresetNames = BuiltInPresetNames;

    public static bool IsBuiltInPreset(string? presetName) =>
        !string.IsNullOrWhiteSpace(presetName)
        && BuiltInPresetNames.Any(n => string.Equals(n, presetName.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Migrates legacy preset names from earlier JoyDesk versions into the streamlined 3-mode catalog.
    /// </summary>
    public static string MigrateLegacyPresetName(string? presetName)
    {
        if (string.IsNullOrWhiteSpace(presetName)) return DefaultPresetName;
        return presetName.Trim() switch
        {
            "鼠标接管" => "鼠标模式",
            "浏览器" or "窗口管理" or "媒体翻页" or "日常浏览" or "高效办公" or "演示阅读" or "媒体遥控" => "办公模式",
            _ => presetName.Trim()
        };
    }

    public static List<ComboShortcutRule> CreateComboPack(string packName) => packName switch
    {
        "影音阅读组合" =>
        [
            new() { ModifierKey = "L", TriggerKey = "R", Action = "CyclePreset", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "A", Action = "Key:MediaPlayPause", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "DpadLeft", Action = "Key:MediaPrevTrack", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "DpadRight", Action = "Key:MediaNextTrack", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "DpadUp", Action = "Key:VolumeUp", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "DpadDown", Action = "Key:VolumeDown", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "X", Action = "Key:VolumeMute", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "Y", Action = "Key:F11", Enabled = true },
            new() { ModifierKey = "ZL", TriggerKey = "DpadLeft", Action = "Key:PageUp", Enabled = true },
            new() { ModifierKey = "ZL", TriggerKey = "DpadRight", Action = "Key:PageDown", Enabled = true }
        ],
        "精简极客组合" =>
        [
            new() { ModifierKey = "L", TriggerKey = "R", Action = "CyclePreset", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "X", Action = "Key:Alt+Tab", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "Y", Action = "Key:Win+D", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "Minus", Action = "Key:Ctrl+Z", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "Home", Action = "Key:Win+Shift+S", Enabled = true }
        ],
        _ => // "高效办公组合" (Default)
        [
            new() { ModifierKey = "L", TriggerKey = "R", Action = "CyclePreset", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "A", Action = "Key:Ctrl+C", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "B", Action = "Key:Ctrl+V", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "X", Action = "Key:Alt+Tab", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "Y", Action = "Key:Win+Tab", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "DpadLeft", Action = "Key:BrowserBack", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "DpadRight", Action = "Key:BrowserForward", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "DpadUp", Action = "Key:VolumeUp", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "DpadDown", Action = "Key:VolumeDown", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "Minus", Action = "Key:Ctrl+Z", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "Plus", Action = "Key:Ctrl+T", Enabled = true },
            new() { ModifierKey = "L", TriggerKey = "Home", Action = "Key:Win+Shift+S", Enabled = true }
        ]
    };

    public static List<ComboShortcutRule> CreateDefaultComboShortcuts() => CreateComboPack("高效办公组合");

    public static Dictionary<string, string> CreateDefaultAppRules() => new(StringComparer.OrdinalIgnoreCase);

    public static List<string> CreateDefaultGameBlacklist() =>
    [
        "eldenring",
        "cyberpunk2077",
        "cs2",
        "valorant-win64-shipping",
        "genshinimpact",
        "starrail",
        "zenlesszonezero",
        "b1-win64-shipping",
        "client-win64-shipping",
        "dota2",
        "league of legends",
        "monsterhunterwilds",
        "monsterhunterworld",
        "sekiro",
        "witcher3",
        "gta5",
        "rdr2",
        "palworld-win64-shipping",
        "helldivers2",
        "bg3",
        "bg3_dx11",
        "naraka",
        "deltaforce",
        "marvel-win64-shipping"
    ];

    public static Dictionary<string, string> CreatePreset(string presetName) => MigrateLegacyPresetName(presetName) switch
    {
        "办公模式" => new(StringComparer.OrdinalIgnoreCase)
        {
            ["LeftStick"] = "StickCursor",
            ["RightStick"] = "StickScroll",
            ["ZR"] = "MouseLeft",
            ["A"] = "MouseLeft",
            ["ZL"] = "Key:BrowserBack",
            ["B"] = "MouseRight",
            ["L"] = "Key:Ctrl+Shift+Tab",
            ["R"] = "Key:Ctrl+Tab",
            ["X"] = "Key:Ctrl+C",
            ["Y"] = "Key:Ctrl+V",
            ["Minus"] = "Key:Ctrl+Z",
            ["Plus"] = "Key:Alt+Tab",
            ["LStick"] = "Key:Enter",
            ["RStick"] = "Key:Win+D",
            ["DpadUp"] = "Key:Up",
            ["DpadDown"] = "Key:Down",
            ["DpadLeft"] = "Key:Left",
            ["DpadRight"] = "Key:Right",
            ["Capture"] = "ToggleTakeover",
            ["Home"] = "Key:Win+Shift+S"
        },
        "游戏模式" => new(StringComparer.OrdinalIgnoreCase)
        {
            ["LeftStick"] = "None",
            ["RightStick"] = "None",
            ["ZR"] = "None",
            ["A"] = "None",
            ["ZL"] = "None",
            ["B"] = "None",
            ["L"] = "None",
            ["R"] = "None",
            ["X"] = "None",
            ["Y"] = "None",
            ["Minus"] = "None",
            ["Plus"] = "None",
            ["LStick"] = "None",
            ["RStick"] = "None",
            ["DpadUp"] = "None",
            ["DpadDown"] = "None",
            ["DpadLeft"] = "None",
            ["DpadRight"] = "None",
            ["Capture"] = "ToggleTakeover",
            ["Home"] = "None"
        },
        _ => new(StringComparer.OrdinalIgnoreCase) // "鼠标模式" (pure mouse takeover)
        {
            ["LeftStick"] = "StickCursor",
            ["RightStick"] = "StickScroll",
            ["ZR"] = "MouseLeft",
            ["A"] = "MouseLeft",
            ["ZL"] = "MouseRight",
            ["B"] = "MouseRight",
            ["L"] = "MouseMiddle",
            ["R"] = "PrecisionMode",
            ["X"] = "MouseMiddle",
            ["Y"] = "PrecisionMode",
            ["Minus"] = "None",
            ["Plus"] = "None",
            ["LStick"] = "MouseDoubleClick",
            ["RStick"] = "None",
            ["DpadUp"] = "None",
            ["DpadDown"] = "None",
            ["DpadLeft"] = "None",
            ["DpadRight"] = "None",
            ["Capture"] = "ToggleTakeover",
            ["Home"] = "None"
        }
    };

    public static List<MacroDefinition> CreateDefaultMacros() =>
    [
        new MacroDefinition
        {
            Id = "copy_switch_paste",
            Name = "复制并切窗粘贴",
            Steps =
            [
                new MacroStep { Type = "Key", Value = "Ctrl+C" },
                new MacroStep { Type = "Delay", DelayMs = 90 },
                new MacroStep { Type = "Key", Value = "Alt+Tab" },
                new MacroStep { Type = "Delay", DelayMs = 160 },
                new MacroStep { Type = "Key", Value = "Ctrl+V" }
            ]
        },
        new MacroDefinition
        {
            Id = "select_all_copy",
            Name = "全选并复制",
            Steps =
            [
                new MacroStep { Type = "Key", Value = "Ctrl+A" },
                new MacroStep { Type = "Delay", DelayMs = 60 },
                new MacroStep { Type = "Key", Value = "Ctrl+C" }
            ]
        },
        new MacroDefinition
        {
            Id = "save_and_refresh",
            Name = "保存并刷新页面",
            Steps =
            [
                new MacroStep { Type = "Key", Value = "Ctrl+S" },
                new MacroStep { Type = "Delay", DelayMs = 120 },
                new MacroStep { Type = "Key", Value = "F5" }
            ]
        }
    ];
}
