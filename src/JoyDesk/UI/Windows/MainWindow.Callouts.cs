using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using JoyDesk.UI.Helpers;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;

namespace JoyDesk;

/// <summary>
/// NuPhyIO-inspired horizontal visual hardware button strip.
/// Each of the 18 Switch hardware buttons is drawn in its authentic physical form
/// (curved ZL/ZR triggers, L/R bumpers, circular ABXY diamond caps, cross D-pad arrows,
/// concave L3/R3 thumbsticks, square Capture, ringed Home, Minus/Plus) alongside its mapped action.
/// Clicking any button selects it, illuminates it on the 3D controller above, and rotates it dead-center.
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<string, Border> _keyStripCards = new();
    private readonly Dictionary<string, TextBlock> _keyStripActionLabels = new();
    private readonly Dictionary<string, Border> _keyStripUnderline = new();

    private static readonly WpfBrush StripHoverBg = FreezeSolid(0xF8, 0xFA, 0xFC);
    private static readonly WpfBrush StripSelectedBg = FreezeSolid(0xF0, 0xF9, 0xFF);
    private static readonly WpfBrush StripDefaultBorder = FreezeSolid(0xE5, 0xE7, 0xEB);
    private static readonly WpfBrush CapDarkBg = FreezeSolid(0x1E, 0x22, 0x2A);
    private static readonly WpfBrush CapDarkBorder = FreezeSolid(0x33, 0x41, 0x55);
    private static readonly WpfBrush CapHomeRing = FreezeSolid(0x38, 0xBD, 0xF8);

    private static SolidColorBrush FreezeSolid(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(WpfColor.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private enum KeyVisualShape
    {
        Trigger,   // ZL / ZR
        Bumper,    // L / R
        FaceCircle,// X / Y / A / B
        Stick,     // L3 / R3
        Dpad,      // D-pad arrows
        Minus,     // -
        Plus,      // +
        Capture,   // Square Capture
        Home       // Circle Home with blue ring
    }

    private sealed record HardwareKeySpec(
        string Key,
        string ShortCap,
        string DisplayName,
        KeyVisualShape Shape,
        string GroupId,
        bool IsStickShortcut = false,
        string? StickSubtitle = null);

    private static readonly (string Id, string ShortLabel, string SectionTitle)[] MappingGroups =
    [
        ("All", "全部", ""),
        ("Sticks", "摇杆", "双摇杆与按压"),
        ("Face", "面键", "右侧面键 ABXY"),
        ("Shoulders", "肩键", "肩键与扳机"),
        ("Dpad", "方向键", "十字方向键"),
        ("System", "系统键", "中控系统键")
    ];

    private string _activeMappingGroup = "All";
    private readonly List<(Border Pill, TextBlock Label, string GroupId)> _mappingGroupPills = new();
    private readonly Dictionary<string, StackPanel> _mappingGroupSections = new();

    private static readonly HardwareKeySpec[] HardwareKeys =
    [
        // Sticks (4 slots -> full 4-column row, zero trailing gap)
        new("LeftStick", "LS", "左摇杆 · 推动", KeyVisualShape.Stick, "Sticks"),
        new("LStick", "L3", "L3 左摇杆按压", KeyVisualShape.Stick, "Sticks"),
        new("RightStick", "RS", "右摇杆 · 推动", KeyVisualShape.Stick, "Sticks"),
        new("RStick", "R3", "R3 右摇杆按压", KeyVisualShape.Stick, "Sticks"),
        // Face ABXY (4 slots)
        new("X", "X", "X 键", KeyVisualShape.FaceCircle, "Face"),
        new("A", "A", "A 键", KeyVisualShape.FaceCircle, "Face"),
        new("B", "B", "B 键", KeyVisualShape.FaceCircle, "Face"),
        new("Y", "Y", "Y 键", KeyVisualShape.FaceCircle, "Face"),
        // Shoulders & Triggers (4 slots)
        new("ZL", "ZL", "ZL 扳机", KeyVisualShape.Trigger, "Shoulders"),
        new("L", "L", "L 肩键", KeyVisualShape.Bumper, "Shoulders"),
        new("R", "R", "R 肩键", KeyVisualShape.Bumper, "Shoulders"),
        new("ZR", "ZR", "ZR 扳机", KeyVisualShape.Trigger, "Shoulders"),
        // D-Pad (4 slots)
        new("DpadUp", "▲", "方向上", KeyVisualShape.Dpad, "Dpad"),
        new("DpadDown", "▼", "方向下", KeyVisualShape.Dpad, "Dpad"),
        new("DpadLeft", "◀", "方向左", KeyVisualShape.Dpad, "Dpad"),
        new("DpadRight", "▶", "方向右", KeyVisualShape.Dpad, "Dpad"),
        // Center System (4 slots)
        new("Minus", "−", "− 减号", KeyVisualShape.Minus, "System"),
        new("Plus", "+", "+ 加号", KeyVisualShape.Plus, "System"),
        new("Capture", "◎", "截图键", KeyVisualShape.Capture, "System"),
        new("Home", "⌂", "Home 键", KeyVisualShape.Home, "System")
    ];

    private void BuildHardwareKeyStrip()
    {
        BuildMappingGroupFilterPills();

        HardwareKeyGroupsPanel.Children.Clear();
        _mappingGroupSections.Clear();
        _keyStripCards.Clear();
        _keyStripActionLabels.Clear();
        _keyStripUnderline.Clear();

        foreach (var (groupId, _, sectionTitle) in MappingGroups)
        {
            if (groupId == "All") continue;

            var section = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var header = new TextBlock
            {
                Text = sectionTitle,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiPalette.TextSecondary,
                Margin = new Thickness(6, 2, 0, 6)
            };
            section.Children.Add(header);

            var grid = new System.Windows.Controls.Primitives.UniformGrid
            {
                Columns = 4,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch
            };

            foreach (var spec in HardwareKeys.Where(k => k.GroupId == groupId))
            {
                grid.Children.Add(CreateHardwareKeyCard(spec));
            }

            section.Children.Add(grid);
            HardwareKeyGroupsPanel.Children.Add(section);
            _mappingGroupSections[groupId] = section;
        }

        SelectMappingGroup("All");
    }

    private void BuildMappingGroupFilterPills()
    {
        if (MappingGroupFilterPanel is null) return;
        MappingGroupFilterPanel.Children.Clear();
        _mappingGroupPills.Clear();

        foreach (var (groupId, shortLabel, _) in MappingGroups)
        {
            string capturedId = groupId;
            var txt = new TextBlock
            {
                Text = shortLabel,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Foreground = UiPalette.TextSecondary,
                VerticalAlignment = VerticalAlignment.Center
            };
            var pill = new Border
            {
                Height = 24,
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(10, 0, 10, 0),
                Margin = new Thickness(0, 0, 4, 0),
                Background = System.Windows.Media.Brushes.Transparent,
                Cursor = System.Windows.Input.Cursors.Hand,
                Child = txt
            };
            pill.MouseEnter += (_, _) =>
            {
                if (_activeMappingGroup != capturedId)
                    pill.Background = StripHoverBg;
            };
            pill.MouseLeave += (_, _) =>
            {
                if (_activeMappingGroup != capturedId)
                    pill.Background = System.Windows.Media.Brushes.Transparent;
            };
            pill.MouseLeftButtonDown += (_, _) => SelectMappingGroup(capturedId);

            MappingGroupFilterPanel.Children.Add(pill);
            _mappingGroupPills.Add((pill, txt, groupId));
        }
    }

    private void SelectMappingGroup(string groupId)
    {
        _activeMappingGroup = groupId;
        foreach (var (pill, label, id) in _mappingGroupPills)
        {
            bool active = id == groupId;
            pill.Background = active ? UiPalette.ActiveGreenBg : System.Windows.Media.Brushes.Transparent;
            label.Foreground = active ? UiPalette.EmeraldDarkText : UiPalette.TextSecondary;
            label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium;
        }

        foreach (var kv in _mappingGroupSections)
        {
            kv.Value.Visibility = (groupId == "All" || kv.Key == groupId)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        if (HardwareKeyGroupsPanel is not null)
            MotionHelper.FadeIn(HardwareKeyGroupsPanel, 120);
        MappingScrollViewer?.ScrollToTop();
    }

    private Border CreateHardwareKeyCard(HardwareKeySpec spec)
    {
        var accentBar = new Border
        {
            Width = 2.5,
            Height = 18,
            CornerRadius = new CornerRadius(1.25),
            Background = System.Windows.Media.Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        if (!spec.IsStickShortcut)
            _keyStripUnderline[spec.Key] = accentBar;

        UIElement glyph = CreateHardwareKeyGlyph(spec);
        var glyphBox = new Grid { Width = 30, HorizontalAlignment = System.Windows.HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        glyphBox.Children.Add(glyph);

        var keyNameLabel = new TextBlock
        {
            Text = spec.DisplayName,
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            Foreground = UiPalette.TextPrimary,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 10, 0)
        };

        string initialLabel = spec.IsStickShortcut ? (spec.StickSubtitle ?? "手感设置 ›") : GetActionLabel(spec.Key);
        var actionLabel = new TextBlock
        {
            Text = initialLabel,
            FontSize = 11.5,
            FontWeight = spec.IsStickShortcut ? FontWeights.Medium : (initialLabel == "无操作" ? FontWeights.Normal : FontWeights.Medium),
            Foreground = spec.IsStickShortcut ? UiPalette.SkyDarkText : (initialLabel == "无操作" ? UiPalette.TextMuted : UiPalette.TextSecondary),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 116
        };
        if (!spec.IsStickShortcut)
            _keyStripActionLabels[spec.Key] = actionLabel;

        var rowGrid = new Grid { VerticalAlignment = VerticalAlignment.Center };
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(accentBar, 0);
        Grid.SetColumn(glyphBox, 1);
        Grid.SetColumn(keyNameLabel, 2);
        Grid.SetColumn(actionLabel, 3);
        rowGrid.Children.Add(accentBar);
        rowGrid.Children.Add(glyphBox);
        rowGrid.Children.Add(keyNameLabel);
        rowGrid.Children.Add(actionLabel);

        var row = new Border
        {
            Height = 34,
            Padding = new Thickness(8, 0, 10, 0),
            Margin = new Thickness(4, 0, 4, 4),
            CornerRadius = new CornerRadius(7),
            Background = spec.IsStickShortcut ? UiPalette.SlateSoftBg : System.Windows.Media.Brushes.Transparent,
            BorderBrush = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
            Tag = spec.Key,
            ToolTip = spec.IsStickShortcut
                ? $"{spec.DisplayName} — 点击前往「手感设置」调整速度、曲线与死区"
                : $"{spec.DisplayName} — 点击弹出快捷映射设置",
            Child = rowGrid
        };

        if (spec.IsStickShortcut)
        {
            row.MouseEnter += (_, _) => row.Background = StripSelectedBg;
            row.MouseLeave += (_, _) => row.Background = UiPalette.SlateSoftBg;
            row.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                SetActiveInspectorTab(1);
            };
        }
        else
        {
            string capturedKey = spec.Key;
            row.MouseEnter += (_, _) =>
            {
                if (capturedKey != _selectedButton)
                    row.Background = StripHoverBg;
            };
            row.MouseLeave += (_, _) =>
            {
                if (capturedKey != _selectedButton)
                    row.Background = System.Windows.Media.Brushes.Transparent;
            };
            row.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                SelectButton(capturedKey, autoSwitchView: true, openPopoverTarget: row);
            };
            _keyStripCards[spec.Key] = row;
        }

        return row;
    }

    private static UIElement CreateHardwareKeyGlyph(HardwareKeySpec spec)
    {
        return spec.Shape switch
        {
            KeyVisualShape.FaceCircle => new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Background = CapDarkBg,
                BorderBrush = CapDarkBorder,
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = spec.ShortCap,
                    FontSize = 10.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = System.Windows.Media.Brushes.White,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            },

            KeyVisualShape.Trigger => new Border
            {
                Width = 28,
                Height = 20,
                CornerRadius = new CornerRadius(8, 8, 3, 3),
                Background = CapDarkBg,
                BorderBrush = CapDarkBorder,
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = spec.ShortCap,
                    FontSize = 9.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = System.Windows.Media.Brushes.White,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            },

            KeyVisualShape.Bumper => new Border
            {
                Width = 26,
                Height = 16,
                CornerRadius = new CornerRadius(6, 6, 2, 2),
                Background = CapDarkBg,
                BorderBrush = CapDarkBorder,
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = spec.ShortCap,
                    FontSize = 9.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = System.Windows.Media.Brushes.White,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            },

            KeyVisualShape.Stick => CreateStickGlyph(spec.ShortCap),

            KeyVisualShape.Dpad => new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(4),
                Background = CapDarkBg,
                BorderBrush = CapDarkBorder,
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = spec.ShortCap,
                    FontSize = 9.5,
                    Foreground = System.Windows.Media.Brushes.White,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            },

            KeyVisualShape.Capture => new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(3.5),
                Background = CapDarkBg,
                BorderBrush = CapDarkBorder,
                BorderThickness = new Thickness(1),
                Child = new Ellipse
                {
                    Width = 9,
                    Height = 9,
                    Stroke = System.Windows.Media.Brushes.White,
                    StrokeThickness = 1.4
                }
            },

            KeyVisualShape.Home => new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Background = CapDarkBg,
                BorderBrush = CapHomeRing,
                BorderThickness = new Thickness(1.6),
                Child = new TextBlock
                {
                    Text = "⌂",
                    FontSize = 11.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = System.Windows.Media.Brushes.White,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, -1, 0, 0)
                }
            },

            _ => new Border // Minus / Plus
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                Background = CapDarkBg,
                BorderBrush = CapDarkBorder,
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = spec.ShortCap,
                    FontSize = 12,
                    FontWeight = FontWeights.Bold,
                    Foreground = System.Windows.Media.Brushes.White,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, -1, 0, 0)
                }
            }
        };
    }

    private static UIElement CreateStickGlyph(string text)
    {
        var g = new Grid { Width = 24, Height = 24 };
        g.Children.Add(new Ellipse
        {
            Width = 24,
            Height = 24,
            Fill = CapDarkBg,
            Stroke = CapDarkBorder,
            StrokeThickness = 1.2
        });
        g.Children.Add(new Ellipse
        {
            Width = 17,
            Height = 17,
            Stroke = FreezeSolid(0x47, 0x55, 0x69),
            StrokeThickness = 1
        });
        g.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 8.5,
            FontWeight = FontWeights.Bold,
            Foreground = System.Windows.Media.Brushes.White,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });
        return g;
    }

    private void RefreshAllCalloutLabels()
    {
        foreach (var kv in _keyStripActionLabels)
        {
            string label = GetActionLabel(kv.Key);
            kv.Value.Text = label;
        }
        UpdateSelectedHeader();
        RefreshKeyStripStyles(new HashSet<string>());
    }

    private void RefreshKeyStripStyles(HashSet<string> pressed)
    {
        foreach (var spec in HardwareKeys)
        {
            bool isPressed = pressed.Contains(spec.Key);
            bool isSelected = spec.Key == _selectedButton;

            if (_keyStripCards.TryGetValue(spec.Key, out var row))
            {
                row.Background = isPressed
                    ? UiPalette.ActiveGreenBg
                    : isSelected
                        ? StripSelectedBg
                        : System.Windows.Media.Brushes.Transparent;
            }

            if (_keyStripUnderline.TryGetValue(spec.Key, out var accent))
            {
                accent.Background = isPressed
                    ? UiPalette.ActiveGreen
                    : isSelected
                        ? UiPalette.SelectedBorder
                        : System.Windows.Media.Brushes.Transparent;
            }

            if (_keyStripActionLabels.TryGetValue(spec.Key, out var al))
            {
                if (isPressed)
                {
                    al.Foreground = UiPalette.EmeraldDarkText;
                    al.FontWeight = FontWeights.SemiBold;
                }
                else if (isSelected)
                {
                    al.Foreground = UiPalette.SkyDarkText;
                    al.FontWeight = FontWeights.SemiBold;
                }
                else
                {
                    al.Foreground = al.Text == "无操作" ? UiPalette.TextMuted : UiPalette.TextSecondary;
                    al.FontWeight = al.Text == "无操作" ? FontWeights.Normal : FontWeights.Medium;
                }
            }
        }
    }
}
