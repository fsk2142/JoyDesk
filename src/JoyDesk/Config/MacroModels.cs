namespace JoyDesk.Models;

/// <summary>
/// A single executable step inside a user-defined JoyDesk macro.
/// Type is "Key" (keyboard shortcut spec), "Mouse" (one-shot mouse action / MouseCombo), or "Delay" (milliseconds).
/// </summary>
public sealed class MacroStep
{
    public string Type { get; set; } = "Key";
    public string Value { get; set; } = "";
    public int DelayMs { get; set; } = 0;

    public string TypeBadge => Type.ToUpperInvariant() switch
    {
        "DELAY" => "延时",
        "MOUSE" => "鼠标",
        _ => "按键"
    };

    public string DisplaySummary => Type.ToUpperInvariant() switch
    {
        "DELAY" => $"等待 {DelayMs} ms",
        "MOUSE" => ActionCatalog.FormatLabel(Value),
        _ => string.IsNullOrWhiteSpace(Value) ? "未设置按键" : Value
    };
}

/// <summary>
/// A named user-defined macro sequence that can be bound directly to any controller button or combo chord.
/// </summary>
public sealed class MacroDefinition
{
    public const int MaxSteps = 24;
    public const int MaxNameLength = 24;

    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "新建宏";
    public List<MacroStep> Steps { get; set; } = new();

    public string ActionToken => $"Macro:{Id}";

    public string CompactHint
    {
        get
        {
            if (Steps is null || Steps.Count == 0) return "空宏";
            var preview = Steps
                .Where(s => !string.Equals(s.Type, "Delay", StringComparison.OrdinalIgnoreCase))
                .Take(3)
                .Select(s => s.DisplaySummary)
                .ToList();
            string joined = preview.Count > 0 ? string.Join(" → ", preview) : $"{Steps.Count} 步";
            return $"{Steps.Count} 步 · {joined}";
        }
    }
}
