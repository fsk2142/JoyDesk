using System.IO;
using System.Text.Json;

namespace JoyDesk.Models;

/// <summary>
/// Persistent user configuration stored at %AppData%\JoyDesk\joydesk.config.json.
/// Built-in presets are immutable/read-only; user edits live inside CustomPresets.
/// </summary>
public sealed class AppConfig
{
    public const string DefaultCustomPresetName = "自定义";
    public const int MaxPresetNameLength = 32;

    private static readonly object SaveLock = new();

    public string ActivePreset { get; set; } = PresetCatalog.DefaultPresetName;
    public string ControllerSkin { get; set; } = ControllerSkinCatalog.AutoSkinId;
    public bool TakeoverEnabledOnStart { get; set; } = true;
    public bool StartMinimizedToTray { get; set; } = false;
    public bool AutoStartWithWindows { get; set; } = false;
    public bool ShowTrayIcon { get; set; } = true;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool AutoPauseInGames { get; set; } = true;
    public bool AutoSwitchPresetByApp { get; set; } = false;
    public bool EnableComboShortcuts { get; set; } = true;
    public bool EnableRumbleFeedback { get; set; } = true;
    public bool InvertScrollDirection { get; set; } = false;
    public bool UseStandardScrollSteps { get; set; } = false;
    public bool EnableBluetoothPowerSaving { get; set; } = true;
    public int BluetoothPowerSaveDelaySec { get; set; } = 60;
    public bool EnableAutoSleepBluetooth { get; set; } = true;
    public int BluetoothAutoSleepMinutes { get; set; } = 15;

    public List<ComboShortcutRule> ComboShortcuts { get; set; } = PresetCatalog.CreateDefaultComboShortcuts();
    public List<MacroDefinition> CustomMacros { get; set; } = PresetCatalog.CreateDefaultMacros();
    public Dictionary<string, string> AppPresetRules { get; set; } = PresetCatalog.CreateDefaultAppRules();

    public double CursorSpeed { get; set; } = 38.0;
    public double PrecisionMultiplier { get; set; } = 0.34;
    public double BoostMultiplier { get; set; } = 2.0;
    public double AccelerationCurve { get; set; } = 1.28;
    public double LeftStickDeadzone { get; set; } = 0.12;
    public double RightStickDeadzone { get; set; } = 0.15;
    public double ScrollSpeed { get; set; } = 2.0;
    public List<FeelPresetProfile> CustomFeelPresets { get; set; } = [];

    public List<string> GameProcessBlacklist { get; set; } = PresetCatalog.CreateDefaultGameBlacklist();

    public Dictionary<string, Dictionary<string, string>> CustomPresets { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        [DefaultCustomPresetName] = PresetCatalog.CreatePreset(PresetCatalog.DefaultPresetName)
    };

    public Dictionary<string, string> ButtonMappings { get; set; } = PresetCatalog.CreatePreset(PresetCatalog.DefaultPresetName);

    public static Dictionary<string, string> CreatePreset(string presetName) => PresetCatalog.CreatePreset(presetName);
    public static string FormatActionLabel(string? action) => ActionCatalog.FormatLabel(action);

    public string FormatActionLabelWithMacros(string? action)
    {
        if (!string.IsNullOrWhiteSpace(action) && action.StartsWith("Macro:", StringComparison.OrdinalIgnoreCase))
        {
            string id = action[6..].Trim();
            var macro = CustomMacros?.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
            return macro is not null ? $"宏 · {macro.Name}" : "已删除的宏";
        }
        return ActionCatalog.FormatLabel(action);
    }

    public bool IsActivePresetBuiltIn => PresetCatalog.IsBuiltInPreset(ActivePreset);

    public List<string> GetAllPresetNames()
    {
        var list = new List<string>(PresetCatalog.BuiltInPresetNames);
        if (CustomPresets.ContainsKey(DefaultCustomPresetName))
            list.Add(DefaultCustomPresetName);
        foreach (string key in CustomPresets.Keys)
        {
            if (!PresetCatalog.IsBuiltInPreset(key) && !string.Equals(key, DefaultCustomPresetName, StringComparison.OrdinalIgnoreCase))
                list.Add(key);
        }
        return list;
    }

    public Dictionary<string, string> ResolvePresetMappings(string presetName)
    {
        if (PresetCatalog.IsBuiltInPreset(presetName))
            return PresetCatalog.CreatePreset(presetName);

        if (CustomPresets.TryGetValue(presetName, out var custom) && custom is { Count: > 0 })
            return new Dictionary<string, string>(custom, StringComparer.OrdinalIgnoreCase);

        return PresetCatalog.CreatePreset(PresetCatalog.DefaultPresetName);
    }

    private static string TruncatePresetName(string name)
    {
        string trimmed = name.Trim();
        return trimmed.Length > MaxPresetNameLength ? trimmed[..MaxPresetNameLength].TrimEnd() : trimmed;
    }

    public string CreateCustomPresetFrom(string basePresetName, string? desiredName = null)
    {
        string baseName = string.IsNullOrWhiteSpace(basePresetName) ? PresetCatalog.DefaultPresetName : basePresetName.Trim();
        string candidate = string.IsNullOrWhiteSpace(desiredName) ? $"自定义 · {baseName}" : desiredName.Trim();
        candidate = TruncatePresetName(candidate);
        if (string.IsNullOrWhiteSpace(candidate))
            candidate = DefaultCustomPresetName;

        if (PresetCatalog.IsBuiltInPreset(candidate))
            candidate = TruncatePresetName($"自定义 · {candidate}");

        string unique = candidate;
        int suffix = 2;
        while (CustomPresets.ContainsKey(unique) || PresetCatalog.IsBuiltInPreset(unique))
        {
            string suffixText = $" {suffix++}";
            int maxBase = Math.Max(1, MaxPresetNameLength - suffixText.Length);
            string stem = candidate.Length > maxBase ? candidate[..maxBase].TrimEnd() : candidate;
            unique = $"{stem}{suffixText}";
        }

        var cloned = ResolvePresetMappings(baseName);
        CustomPresets[unique] = cloned;
        ActivePreset = unique;
        ButtonMappings = new Dictionary<string, string>(cloned, StringComparer.OrdinalIgnoreCase);
        return unique;
    }

    public bool RenameCustomPreset(string oldName, string newName, out string resolvedName)
    {
        resolvedName = string.Empty;
        if (string.IsNullOrWhiteSpace(oldName) || string.IsNullOrWhiteSpace(newName))
            return false;

        string trimmedOld = oldName.Trim();
        string trimmedNew = TruncatePresetName(newName);
        if (string.IsNullOrWhiteSpace(trimmedNew))
            return false;

        if (PresetCatalog.IsBuiltInPreset(trimmedOld) || PresetCatalog.IsBuiltInPreset(trimmedNew))
            return false;

        if (!CustomPresets.TryGetValue(trimmedOld, out var existing))
            return false;

        if (string.Equals(trimmedOld, trimmedNew, StringComparison.Ordinal))
        {
            resolvedName = trimmedNew;
            return true;
        }

        if (!string.Equals(trimmedOld, trimmedNew, StringComparison.OrdinalIgnoreCase) && CustomPresets.ContainsKey(trimmedNew))
            return false;

        CustomPresets.Remove(trimmedOld);
        CustomPresets[trimmedNew] = existing;

        if (string.Equals(ActivePreset, trimmedOld, StringComparison.OrdinalIgnoreCase))
            ActivePreset = trimmedNew;

        foreach (string proc in AppPresetRules.Keys.ToList())
        {
            if (string.Equals(AppPresetRules[proc], trimmedOld, StringComparison.OrdinalIgnoreCase))
                AppPresetRules[proc] = trimmedNew;
        }

        resolvedName = trimmedNew;
        return true;
    }

    public bool DeleteCustomPreset(string presetName)
    {
        if (PresetCatalog.IsBuiltInPreset(presetName) || CustomPresets.Count <= 1)
            return false;
        if (!CustomPresets.Remove(presetName)) return false;

        foreach (string proc in AppPresetRules.Keys.ToList())
        {
            if (string.Equals(AppPresetRules[proc], presetName, StringComparison.OrdinalIgnoreCase))
                AppPresetRules.Remove(proc);
        }

        if (string.Equals(ActivePreset, presetName, StringComparison.OrdinalIgnoreCase))
        {
            ActivePreset = PresetCatalog.DefaultPresetName;
            ButtonMappings = PresetCatalog.CreatePreset(ActivePreset);
        }
        return true;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string ConfigPath
    {
        get
        {
            string appData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "JoyDesk");
            return Path.Combine(appData, "joydesk.config.json");
        }
    }

    private static double SanitizeRange(double value, double fallback, double min, double max)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0)
            return fallback;
        return Math.Clamp(value, min, max);
    }

    public void Normalize()
    {
        var customMap = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        if (CustomPresets is { Count: > 0 })
        {
            foreach (var kv in CustomPresets)
            {
                if (string.IsNullOrWhiteSpace(kv.Key) || PresetCatalog.IsBuiltInPreset(kv.Key) || kv.Value is null)
                    continue;
                string key = TruncatePresetName(kv.Key);
                if (string.IsNullOrWhiteSpace(key) || PresetCatalog.IsBuiltInPreset(key))
                    continue;
                var inner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var btn in kv.Value)
                {
                    if (!string.IsNullOrWhiteSpace(btn.Key))
                        inner[btn.Key.Trim()] = string.IsNullOrWhiteSpace(btn.Value) ? "None" : btn.Value.Trim();
                }
                if (!inner.ContainsKey("LeftStick")) inner["LeftStick"] = "StickCursor";
                if (!inner.ContainsKey("RightStick")) inner["RightStick"] = "StickScroll";
                customMap[key] = inner;
            }
        }
        if (customMap.Count == 0)
            customMap[DefaultCustomPresetName] = PresetCatalog.CreatePreset(PresetCatalog.DefaultPresetName);
        CustomPresets = customMap;

        string migrated = PresetCatalog.MigrateLegacyPresetName(ActivePreset);
        if (PresetCatalog.IsBuiltInPreset(migrated) || CustomPresets.ContainsKey(migrated))
            ActivePreset = migrated;
        else
            ActivePreset = PresetCatalog.DefaultPresetName;

        ControllerSkin = ControllerSkinCatalog.NormalizeSkinId(ControllerSkin);

        // Normalize combo shortcuts (supports 2..4 keys + stick directions, backward-compatible with 2-key JSON).
        if (ComboShortcuts is null)
        {
            ComboShortcuts = PresetCatalog.CreateDefaultComboShortcuts();
        }
        else
        {
            var sanitizedCombos = new List<ComboShortcutRule>();
            foreach (var c in ComboShortcuts)
            {
                if (c is null || string.IsNullOrWhiteSpace(c.Action)) continue;
                if (c.NormalizeKeys())
                    sanitizedCombos.Add(c);
            }
            ComboShortcuts = sanitizedCombos;
        }

        if (CustomMacros is null)
        {
            CustomMacros = PresetCatalog.CreateDefaultMacros();
        }
        else
        {
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sanitized = new List<MacroDefinition>();
            foreach (var m in CustomMacros)
            {
                if (m is null) continue;
                string id = string.IsNullOrWhiteSpace(m.Id) ? Guid.NewGuid().ToString("N")[..8] : m.Id.Trim();
                if (!seenIds.Add(id)) continue;
                string name = string.IsNullOrWhiteSpace(m.Name) ? "未命名宏" : m.Name.Trim();
                if (name.Length > MacroDefinition.MaxNameLength)
                    name = name[..MacroDefinition.MaxNameLength].TrimEnd();
                var steps = new List<MacroStep>();
                if (m.Steps is not null)
                {
                    foreach (var s in m.Steps)
                    {
                        if (s is null || steps.Count >= MacroDefinition.MaxSteps) break;
                        string type = s.Type?.Trim() ?? "Key";
                        if (type.Equals("Delay", StringComparison.OrdinalIgnoreCase))
                        {
                            steps.Add(new MacroStep { Type = "Delay", Value = "", DelayMs = Math.Clamp(s.DelayMs <= 0 ? 100 : s.DelayMs, 10, 5000) });
                        }
                        else if (type.Equals("Mouse", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(s.Value))
                        {
                            steps.Add(new MacroStep { Type = "Mouse", Value = s.Value.Trim(), DelayMs = 0 });
                        }
                        else if (!string.IsNullOrWhiteSpace(s.Value))
                        {
                            steps.Add(new MacroStep { Type = "Key", Value = s.Value.Trim(), DelayMs = 0 });
                        }
                    }
                }
                sanitized.Add(new MacroDefinition { Id = id, Name = name, Steps = steps });
            }
            CustomMacros = sanitized;
        }

        // Keep AppPresetRules dictionary initialized case-insensitively for backward compatibility.
        var rules = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (AppPresetRules is { Count: > 0 })
        {
            foreach (var kv in AppPresetRules)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                    rules[kv.Key.Trim()] = kv.Value.Trim();
            }
        }
        AppPresetRules = rules;

        // Built-in presets always load pristine read-only mappings; custom presets sync from CustomPresets.
        ButtonMappings = ResolvePresetMappings(ActivePreset);

        if (GameProcessBlacklist is null)
        {
            GameProcessBlacklist = PresetCatalog.CreateDefaultGameBlacklist();
        }
        else
        {
            GameProcessBlacklist = GameProcessBlacklist
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        CursorSpeed = SanitizeRange(CursorSpeed, 38.0, 10.0, 80.0);
        PrecisionMultiplier = SanitizeRange(PrecisionMultiplier, 0.34, 0.20, 0.65);
        BoostMultiplier = SanitizeRange(BoostMultiplier, 2.0, 1.2, 3.5);
        AccelerationCurve = SanitizeRange(AccelerationCurve, 1.28, 1.0, 2.2);
        LeftStickDeadzone = SanitizeRange(LeftStickDeadzone, 0.12, 0.04, 0.30);
        RightStickDeadzone = SanitizeRange(RightStickDeadzone, 0.15, 0.04, 0.35);
        ScrollSpeed = SanitizeRange(ScrollSpeed, 2.0, 0.5, 5.0);

        var cleanFeelPresets = new List<FeelPresetProfile>();
        var seenFeelNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (CustomFeelPresets is { Count: > 0 })
        {
            foreach (var fp in CustomFeelPresets)
            {
                if (fp is null || string.IsNullOrWhiteSpace(fp.Name)) continue;
                string cleanName = fp.Name.Trim();
                if (cleanName.Length > 20) cleanName = cleanName[..20];
                if (!seenFeelNames.Add(cleanName)) continue;
                cleanFeelPresets.Add(new FeelPresetProfile
                {
                    Name = cleanName,
                    CursorSpeed = SanitizeRange(fp.CursorSpeed, 38.0, 10.0, 80.0),
                    AccelerationCurve = SanitizeRange(fp.AccelerationCurve, 1.28, 1.0, 2.2),
                    PrecisionMultiplier = SanitizeRange(fp.PrecisionMultiplier, 0.34, 0.20, 0.65),
                    BoostMultiplier = SanitizeRange(fp.BoostMultiplier, 2.0, 1.2, 3.5),
                    LeftStickDeadzone = SanitizeRange(fp.LeftStickDeadzone, 0.12, 0.04, 0.30),
                    ScrollSpeed = SanitizeRange(fp.ScrollSpeed, 2.0, 0.5, 5.0)
                });
            }
        }
        CustomFeelPresets = cleanFeelPresets;

        BluetoothPowerSaveDelaySec = BluetoothPowerSaveDelaySec <= 0 ? 60 : Math.Clamp(BluetoothPowerSaveDelaySec, 15, 600);
        BluetoothAutoSleepMinutes = BluetoothAutoSleepMinutes <= 0 ? 15 : Math.Clamp(BluetoothAutoSleepMinutes, 3, 120);

        if (!ShowTrayIcon)
        {
            StartMinimizedToTray = false;
            MinimizeToTrayOnClose = false;
        }
    }

    public static AppConfig Load()
    {
        bool hadFile = false;
        try
        {
            if (File.Exists(ConfigPath))
            {
                hadFile = true;
                string json = File.ReadAllText(ConfigPath);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (cfg != null)
                {
                    cfg.Normalize();
                    return cfg;
                }
            }
        }
        catch
        {
            // Back up corrupt config file before resetting to defaults.
        }

        if (hadFile)
        {
            try
            {
                string backupPath = ConfigPath + ".corrupt.json";
                File.Copy(ConfigPath, backupPath, overwrite: true);
            }
            catch { }
        }

        var defaults = new AppConfig();
        defaults.Normalize();
        defaults.Save();
        return defaults;
    }

    public static object ConfigSyncRoot => SaveLock;

    public void Save()
    {
        lock (SaveLock)
        {
            try
            {
                string? dir = Path.GetDirectoryName(ConfigPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                string json = JsonSerializer.Serialize(this, JsonOptions);
                string tmpPath = ConfigPath + ".tmp";
                File.WriteAllText(tmpPath, json);
                File.Move(tmpPath, ConfigPath, overwrite: true);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[JoyDesk] AppConfig.Save failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}

public sealed class FeelPresetProfile
{
    public string Name { get; set; } = "";
    public double CursorSpeed { get; set; } = 38.0;
    public double AccelerationCurve { get; set; } = 1.28;
    public double PrecisionMultiplier { get; set; } = 0.34;
    public double BoostMultiplier { get; set; } = 2.0;
    public double LeftStickDeadzone { get; set; } = 0.12;
    public double ScrollSpeed { get; set; } = 2.0;
}
