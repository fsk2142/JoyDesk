using System.Diagnostics;

namespace JoyDesk.Core;

public static class GameModeDetector
{
    private static readonly string[] KnownGameInstallSegments =
    [
        @"\steamapps\common\",
        @"\epic games\",
        @"\riot games\",
        @"\xboxgames\"
    ];

    private static IntPtr _cachedHwnd = IntPtr.Zero;
    private static int _cachedBlacklistHash;
    private static bool _cachedIsGame;
    private static string _cachedReason = "";

    private static string? QueryProcessImagePath(uint pid)
    {
        IntPtr hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc == IntPtr.Zero) return null;
        try
        {
            var sb = new System.Text.StringBuilder(1024);
            int size = sb.Capacity;
            return NativeMethods.QueryFullProcessImageName(hProc, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally
        {
            NativeMethods.CloseHandle(hProc);
        }
    }

    private static int ComputeBlacklistHash(IEnumerable<string> blacklist)
    {
        var hc = new HashCode();
        foreach (string entry in blacklist)
        {
            if (!string.IsNullOrWhiteSpace(entry))
                hc.Add(entry.Trim(), StringComparer.OrdinalIgnoreCase);
        }
        return hc.ToHashCode();
    }

    public static (bool IsGameActive, string Reason) Detect(IEnumerable<string> blacklist)
    {
        // 1. Check Direct3D exclusive fullscreen state (lightweight shell query).
        if (NativeMethods.SHQueryUserNotificationState(out int state) == 0 &&
            state == NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN)
        {
            return (true, "检测到全屏 3D 游戏");
        }

        // 2. Check foreground window process against game blacklist or known game store directories.
        IntPtr hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            _cachedHwnd = IntPtr.Zero;
            return (false, "");
        }

        int blHash = ComputeBlacklistHash(blacklist);
        if (hwnd == _cachedHwnd && blHash == _cachedBlacklistHash)
        {
            return (_cachedIsGame, _cachedReason);
        }

        bool isGame = false;
        string reason = "";
        _ = NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid != 0)
        {
            try
            {
                string? exePath = QueryProcessImagePath(pid);
                string? name = !string.IsNullOrEmpty(exePath)
                    ? System.IO.Path.GetFileNameWithoutExtension(exePath)
                    : null;

                if (string.IsNullOrEmpty(name))
                {
                    using var proc = Process.GetProcessById((int)pid);
                    name = proc.ProcessName;
                }

                foreach (string entry in blacklist)
                {
                    if (!string.IsNullOrWhiteSpace(entry) &&
                        name.Equals(entry.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        isGame = true;
                        reason = $"游戏进程 ({name})";
                        break;
                    }
                }

                if (!isGame && !string.IsNullOrWhiteSpace(exePath))
                {
                    foreach (string seg in KnownGameInstallSegments)
                    {
                        if (exePath.Contains(seg, StringComparison.OrdinalIgnoreCase))
                        {
                            isGame = true;
                            reason = $"游戏库前台运行 ({name})";
                            break;
                        }
                    }
                }
            }
            catch { }
        }

        _cachedHwnd = hwnd;
        _cachedBlacklistHash = blHash;
        _cachedIsGame = isGame;
        _cachedReason = reason;
        return (isGame, reason);
    }
}
