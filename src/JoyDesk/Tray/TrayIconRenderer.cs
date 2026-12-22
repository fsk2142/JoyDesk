using System.Drawing;
using WinForms = System.Windows.Forms;

namespace JoyDesk.Tray;

/// <summary>
/// Loads the embedded high-DPI Switch Pro application icon for the Windows System Tray.
/// </summary>
public static class TrayIconRenderer
{
    public static Icon LoadAppIcon()
    {
        try
        {
            var res = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/JoyDesk;component/Assets/JoyDesk.ico", UriKind.Absolute));
            if (res?.Stream != null)
            {
                using var s = res.Stream;
                Size smallSize = WinForms.SystemInformation.SmallIconSize;
                return new Icon(s, smallSize.Width, smallSize.Height);
            }
        }
        catch { }

        try
        {
            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath))
            {
                var extracted = Icon.ExtractAssociatedIcon(exePath);
                if (extracted != null) return extracted;
            }
        }
        catch { }

        return (Icon)SystemIcons.Application.Clone();
    }
}
