using JoyDesk.Models;

namespace JoyDesk.Core;

public sealed record MappingConflict(
    string Severity,   // "Error" | "Warning"
    string Title,
    string Detail,
    string[] InvolvedKeys);

/// <summary>
/// Automatically detects conflicting single-button mappings and chord/combo shortcut rules
/// for the currently active preset.
/// </summary>
public static class MappingConflictDetector
{
    private static readonly HashSet<string> HoldSensitiveActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "MouseLeft", "MouseRight", "MouseMiddle"
    };

    public static List<MappingConflict> Detect(AppConfig config)
    {
        var conflicts = new List<MappingConflict>();
        if (config is null) return conflicts;

        var activeMap = config.ButtonMappings ?? [];
        var combos = config.ComboShortcuts ?? [];

        // 1. Duplicate combo chord (same set of keys ignoring order/case)
        var seenChords = new Dictionary<string, ComboShortcutRule>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in combos)
        {
            if (rule is null || !rule.Enabled) continue;
            var keys = rule.GetEffectiveKeys();
            if (keys.Count < 2) continue;
            string canonical = string.Join("+", keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase));

            if (seenChords.TryGetValue(canonical, out var first))
            {
                conflicts.Add(new MappingConflict(
                    "Error",
                    $"重复组合键：{rule.DisplayChord}",
                    $"「{first.DisplayChord} → {config.FormatActionLabelWithMacros(first.Action)}」与「{rule.DisplayChord} → {config.FormatActionLabelWithMacros(rule.Action)}」触发按键完全相同，后者会被覆盖。",
                    keys.ToArray()));
            }
            else
            {
                seenChords[canonical] = rule;
            }

            // 2. Conflict with system reserved emergency chord (any 3~4 key chord containing L + R + Home)
            if (keys.Count >= 3 &&
                keys.Contains("L", StringComparer.OrdinalIgnoreCase) &&
                keys.Contains("R", StringComparer.OrdinalIgnoreCase) &&
                keys.Contains("Home", StringComparer.OrdinalIgnoreCase))
            {
                conflicts.Add(new MappingConflict(
                    "Error",
                    $"与系统紧急热键冲突：{rule.DisplayChord}",
                    "L + R + Home 为系统保留热键（一键暂停/恢复桌面接管），包含此三键的组合会被系统拦截，请更换其他组合键。",
                    keys.ToArray()));
            }
        }

        // Built-in presets are intentionally read-only with curated redundant ergonomics (e.g. ZR/A -> LMB);
        // skip advisory warnings (rules 3 & 4) on built-in presets so users aren't shown unfixable banners.
        if (PresetCatalog.IsBuiltInPreset(config.ActivePreset))
            return conflicts;

        // 3. Combo modifiers collide with a primary hold mouse button (e.g., MouseLeft/MouseRight)
        if (config.EnableComboShortcuts && combos.Count > 0)
        {
            var warnedModifiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rule in combos)
            {
                if (rule is null || !rule.Enabled) continue;
                var keys = rule.GetEffectiveKeys();
                if (keys.Count < 2) continue;

                // Engine treats keys[0..^1] as modifier keys
                for (int k = 0; k < keys.Count - 1; k++)
                {
                    string mod = keys[k];
                    if (ComboShortcutRule.IsStickDirectionKey(mod) || warnedModifiers.Contains(mod)) continue;

                    if (activeMap.TryGetValue(mod, out string? modAction) &&
                        modAction is not null &&
                        !string.IsNullOrWhiteSpace(modAction) &&
                        HoldSensitiveActions.Contains(modAction))
                    {
                        warnedModifiers.Add(mod);
                        conflicts.Add(new MappingConflict(
                            "Warning",
                            $"修饰键与长按动作冲突：{mod}",
                            $"组合键「{rule.DisplayChord}」以 {mod} 作为修饰键，但 {mod} 当前绑定为持续按住动作「{config.FormatActionLabelWithMacros(modAction)}」，组合触发时可能互相干扰。",
                            [mod]));
                    }
                }
            }
        }

        // 4. Duplicate single-button action bindings within the active preset (excluding None & curated ergonomic dual pairs)
        var actionToButtons = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (btnKey, action) in activeMap)
        {
            if (string.IsNullOrWhiteSpace(action) ||
                string.Equals(action, "None", StringComparison.OrdinalIgnoreCase))
                continue;
            if (string.Equals(btnKey, "LeftStick", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(btnKey, "RightStick", StringComparison.OrdinalIgnoreCase))
                continue;

            if (!actionToButtons.TryGetValue(action, out var list))
            {
                list = [];
                actionToButtons[action] = list;
            }
            list.Add(btnKey);
        }

        foreach (var (action, buttons) in actionToButtons)
        {
            if (buttons.Count >= 2)
            {
                if (IsCuratedErgonomicDualPair(action, buttons))
                    continue;

                string btnNames = string.Join("、", buttons.Select(FormatButtonShortName));
                conflicts.Add(new MappingConflict(
                    "Warning",
                    $"重复动作映射：{config.FormatActionLabelWithMacros(action)}",
                    $"按键 {btnNames} 均绑定到了「{config.FormatActionLabelWithMacros(action)}」，如非刻意冗余配置建议调整。",
                    buttons.ToArray()));
            }
        }

        return conflicts;
    }

    private static bool IsCuratedErgonomicDualPair(string action, List<string> buttons)
    {
        if (buttons.Count != 2) return false;
        bool HasPair(string a, string b) =>
            (string.Equals(buttons[0], a, StringComparison.OrdinalIgnoreCase) && string.Equals(buttons[1], b, StringComparison.OrdinalIgnoreCase)) ||
            (string.Equals(buttons[0], b, StringComparison.OrdinalIgnoreCase) && string.Equals(buttons[1], a, StringComparison.OrdinalIgnoreCase));

        return (string.Equals(action, "MouseLeft", StringComparison.OrdinalIgnoreCase) && HasPair("ZR", "A")) ||
               (string.Equals(action, "MouseRight", StringComparison.OrdinalIgnoreCase) && HasPair("ZL", "B")) ||
               (string.Equals(action, "MouseMiddle", StringComparison.OrdinalIgnoreCase) && HasPair("L", "X")) ||
               (string.Equals(action, "PrecisionMode", StringComparison.OrdinalIgnoreCase) && HasPair("R", "Y"));
    }

    private static string FormatButtonShortName(string key) => key switch
    {
        "DpadUp" => "方向上",
        "DpadDown" => "方向下",
        "DpadLeft" => "方向左",
        "DpadRight" => "方向右",
        "LStick" => "左摇杆按下",
        "RStick" => "右摇杆按下",
        "Plus" => "+",
        "Minus" => "-",
        "Capture" => "截图键",
        _ => key
    };
}
