using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Principal;
using Microsoft.Win32;

namespace JoyDeskSetup;

/// <summary>
/// Shared installation & uninstallation engine used by both the WPF wizard and silent CLI modes.
/// </summary>
internal static class InstallerCore
{
    public const string AppVersion = "1.0.0";
    private const string UninstallRegSubKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\JoyDesk";
    private const string RunRegSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string GracefulExitEventName = @"Local\JoyDesk_Exit_Event";

    private static readonly string[] OwnedAppFiles =
    [
        "JoyDesk.exe",
        "JoyDesk.dll",
        "JoyDesk.runtimeconfig.json",
        "JoyDesk.deps.json",
        "JoyDesk.ico",
        "JoyDeskIcon.png",
        "JoyDesk.VisualElementsManifest.xml",
        ".launch-show"
    ];

    private static readonly string[] LegacyObsoleteFiles =
    [
        "Microsoft.Web.WebView2.Core.dll",
        "Microsoft.Web.WebView2.Wpf.dll",
        "WebView2Loader.dll"
    ];

    public static bool IsRunningAsAdministrator()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static string GetDefaultInstallDir()
    {
        string baseDir = IsRunningAsAdministrator()
            ? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
        return Path.Combine(baseDir, "JoyDesk");
    }

    private static void RetryIo(Action action, int maxAttempts = 5)
    {
        Exception? last = null;
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (IOException ex) { last = ex; }
            catch (UnauthorizedAccessException ex) { last = ex; }
            Thread.Sleep(150 * attempt);
        }
        if (last is not null) throw last;
    }

    public static void PerformInstall(
        string targetDir,
        bool createDesktop,
        bool createStartMenu,
        bool autoStart,
        Action<int, int>? reportProgress = null)
    {
        // Step 1: Stop any running JoyDesk instance gracefully first
        reportProgress?.Invoke(1, 12);
        StopRunningJoyDesk();
        string fullTargetRoot = Path.GetFullPath(targetDir);
        if (IsProtectedSystemDirectory(fullTargetRoot))
            throw new InvalidOperationException("不能直接安装到系统根目录或公共目录，请指定独立子目录（例如 ...\\JoyDesk）。");
        Directory.CreateDirectory(fullTargetRoot);
        string fullTargetPrefix = fullTargetRoot.EndsWith(Path.DirectorySeparatorChar)
            ? fullTargetRoot
            : fullTargetRoot + Path.DirectorySeparatorChar;
        Thread.Sleep(150);

        // Step 2: Extract embedded payload.zip (with Zip-Slip guard & AV retry) & copy uninstaller executable
        reportProgress?.Invoke(2, 40);
        using Stream? resStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("JoyDeskSetup.payload.zip");
        if (resStream is null)
            throw new InvalidOperationException("安装包内部文件损坏（缺少 payload.zip）。");

        using (var archive = new ZipArchive(resStream, ZipArchiveMode.Read))
        {
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                string destPath = Path.GetFullPath(Path.Combine(fullTargetRoot, entry.FullName));
                if (!destPath.StartsWith(fullTargetPrefix, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"检测到非法压缩包路径：{entry.FullName}");

                string? destFolder = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(destFolder))
                    Directory.CreateDirectory(destFolder);
                RetryIo(() => entry.ExtractToFile(destPath, overwrite: true));
            }
        }

        string uninstExe = Path.Combine(fullTargetRoot, "JoyDeskSetup.exe");
        string? currentExe = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(currentExe) && File.Exists(currentExe) &&
            !string.Equals(Path.GetFullPath(currentExe), Path.GetFullPath(uninstExe), StringComparison.OrdinalIgnoreCase))
        {
            RetryIo(() => File.Copy(currentExe, uninstExe, overwrite: true));
        }

        // Clean up obsolete legacy WebView2 binaries left over from older versions during upgrade
        foreach (string legacyFile in LegacyObsoleteFiles)
        {
            string legacyPath = Path.Combine(fullTargetRoot, legacyFile);
            try { if (File.Exists(legacyPath)) File.Delete(legacyPath); } catch { }
        }
        Thread.Sleep(120);

        // Step 3: Create shortcuts & boot auto-start entry (resilient against Defender Controlled Folder Access)
        reportProgress?.Invoke(3, 72);
        string appExe = Path.Combine(fullTargetRoot, "JoyDesk.exe");
        string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        bool isAdmin = IsRunningAsAdministrator();
        string startRoot = isAdmin
            ? Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
            : Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        string oppositeStartRoot = isAdmin
            ? Environment.GetFolderPath(Environment.SpecialFolder.Programs)
            : Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
        string startDir = Path.Combine(startRoot, "JoyDesk");
        string oppositeStartDir = Path.Combine(oppositeStartRoot, "JoyDesk");

        if (createDesktop)
        {
            try
            {
                string desktopLnk = Path.Combine(desktopDir, "JoyDesk.lnk");
                ShortcutHelper.CreateShortcut(desktopLnk, appExe, fullTargetRoot, "JoyDesk — Switch 手柄桌面控制中心", appExe, "JoyDesk.App");
            }
            catch { }
        }

        if (createStartMenu)
        {
            // Remove stale shortcut folder from the opposite Start Menu scope so Windows 11 never indexes a dead .lnk.
            try { if (Directory.Exists(oppositeStartDir)) Directory.Delete(oppositeStartDir, recursive: true); } catch { }
            try
            {
                Directory.CreateDirectory(startDir);
                ShortcutHelper.CreateShortcut(
                    Path.Combine(startDir, "JoyDesk.lnk"),
                    appExe,
                    fullTargetRoot,
                    "JoyDesk — Switch 手柄桌面控制中心",
                    appExe,
                    "JoyDesk.App");
            }
            catch { }
        }

        ShortcutHelper.NotifyShellIconChanged(desktopDir, startDir, oppositeStartDir, fullTargetRoot);

        try
        {
            using var runKey = Registry.CurrentUser.CreateSubKey(RunRegSubKey);
            if (autoStart)
                runKey.SetValue("JoyDesk", $"\"{appExe}\" --minimized");
            else
                runKey.DeleteValue("JoyDesk", false);
        }
        catch { }
        Thread.Sleep(100);

        // Step 4: Register Windows Installed Apps Uninstall entry & clean opposite hive to avoid duplicates
        reportProgress?.Invoke(4, 92);
        try
        {
            RegistryKey regRoot = isAdmin ? Registry.LocalMachine : Registry.CurrentUser;
            RegistryKey oppositeRoot = isAdmin ? Registry.CurrentUser : Registry.LocalMachine;
            try { oppositeRoot.DeleteSubKeyTree(UninstallRegSubKey, false); } catch { }

            using var uninstKey = regRoot.CreateSubKey(UninstallRegSubKey);
            uninstKey.SetValue("DisplayName", "JoyDesk");
            uninstKey.SetValue("DisplayVersion", AppVersion);
            uninstKey.SetValue("Publisher", "JoyDesk");
            long installedBytes = 0;
            try
            {
                foreach (string f in Directory.EnumerateFiles(fullTargetRoot))
                    installedBytes += new FileInfo(f).Length;
            }
            catch { }
            int estimatedKb = installedBytes > 0 ? (int)Math.Ceiling(installedBytes / 1024.0) : 13500;
            uninstKey.SetValue("InstallLocation", fullTargetRoot);
            uninstKey.SetValue("DisplayIcon", $"{appExe},0");
            uninstKey.SetValue("UninstallString", $"\"{uninstExe}\" --uninstall");
            uninstKey.SetValue("EstimatedSize", estimatedKb, RegistryValueKind.DWord);
            uninstKey.SetValue("NoModify", 1, RegistryValueKind.DWord);
            uninstKey.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        catch { }
    }

    public static string? PerformUninstallCleanup(string? explicitInstallDir = null)
    {
        StopRunningJoyDesk();

        string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string desktopLnk = Path.Combine(desktopDir, "JoyDesk.lnk");
        string userStartMenu = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            "JoyDesk");
        string commonStartMenu = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            "JoyDesk");

        try { if (File.Exists(desktopLnk)) File.Delete(desktopLnk); } catch { }
        try { if (Directory.Exists(userStartMenu)) Directory.Delete(userStartMenu, recursive: true); } catch { }
        try { if (Directory.Exists(commonStartMenu)) Directory.Delete(commonStartMenu, recursive: true); } catch { }
        ShortcutHelper.NotifyShellIconChanged(desktopDir, userStartMenu, commonStartMenu);

        try
        {
            using var runKey = Registry.CurrentUser.OpenSubKey(RunRegSubKey, true);
            runKey?.DeleteValue("JoyDesk", false);
        }
        catch { }

        // Resolve target install directory with strict priority:
        // 1. Explicit directory argument
        // 2. Directory of the running JoyDeskSetup.exe
        // 3. Current working directory if it contains JoyDesk.exe
        // 4. Primary uninstall registry hive (HKLM first when admin, HKCU first otherwise)
        string? installDir = !string.IsNullOrWhiteSpace(explicitInstallDir) ? explicitInstallDir : null;

        if (string.IsNullOrWhiteSpace(installDir))
        {
            string? exeDir = Path.GetDirectoryName(Environment.ProcessPath);
            if (!string.IsNullOrWhiteSpace(exeDir) && File.Exists(Path.Combine(exeDir, "JoyDesk.exe")))
                installDir = exeDir;
        }

        if (string.IsNullOrWhiteSpace(installDir) && File.Exists(Path.Combine(Environment.CurrentDirectory, "JoyDesk.exe")))
        {
            installDir = Environment.CurrentDirectory;
        }

        if (string.IsNullOrWhiteSpace(installDir))
        {
            RegistryKey[] hiveOrder = IsRunningAsAdministrator()
                ? [Registry.LocalMachine, Registry.CurrentUser]
                : [Registry.CurrentUser, Registry.LocalMachine];

            foreach (var hive in hiveOrder)
            {
                if (!string.IsNullOrWhiteSpace(installDir)) break;
                try
                {
                    using var key = hive.OpenSubKey(UninstallRegSubKey, false);
                    installDir = key?.GetValue("InstallLocation") as string;
                }
                catch { }
            }
        }

        // Delete ONLY JoyDesk's explicit owned app files & obsolete legacy binaries (never recursively wipe user files!)
        if (!string.IsNullOrWhiteSpace(installDir) && Directory.Exists(installDir))
        {
            foreach (string fileName in OwnedAppFiles.Concat(LegacyObsoleteFiles))
            {
                string fullPath = Path.Combine(installDir, fileName);
                try
                {
                    if (File.Exists(fullPath))
                        RetryIo(() => File.Delete(fullPath), maxAttempts: 3);
                }
                catch { }
            }
        }

        try { Registry.LocalMachine.DeleteSubKeyTree(UninstallRegSubKey, false); } catch { }
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallRegSubKey, false); } catch { }

        return installDir;
    }

    private static bool IsProtectedSystemDirectory(string fullPath)
    {
        string normalized = fullPath.TrimEnd('\\');
        if (normalized.Length <= 3) return true; // Drive root like C:\

        Environment.SpecialFolder[] protectedFolders =
        [
            Environment.SpecialFolder.Windows,
            Environment.SpecialFolder.System,
            Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.UserProfile,
            Environment.SpecialFolder.DesktopDirectory,
            Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolder.LocalApplicationData
        ];

        foreach (var sf in protectedFolders)
        {
            string p = Environment.GetFolderPath(sf).TrimEnd('\\');
            if (!string.IsNullOrEmpty(p) && normalized.Equals(p, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        string temp = Path.GetTempPath().TrimEnd('\\');
        return normalized.Equals(temp, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Schedules safe deletion of JoyDeskSetup.exe and the empty install directory AFTER this process exits.
    /// Passes the directory via environment variable (no cmd.exe string injection) and uses plain `rmdir`
    /// (without /s) so non-empty user directories are never wiped.
    /// </summary>
    public static void ScheduleDirectorySelfDelete(string? installDir)
    {
        if (string.IsNullOrWhiteSpace(installDir) || !Directory.Exists(installDir))
            return;

        string safeDir = Path.GetFullPath(installDir).TrimEnd('\\');
        if (IsProtectedSystemDirectory(safeDir))
            return;

        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = "/Q /C ping 127.0.0.1 -n 2 >nul & " +
                        "for /L %i in (1,1,10) do (del /f /q \"%JOYDESK_UNINSTALL_DIR%\\JoyDeskSetup.exe\" 2>nul & " +
                        "rmdir \"%JOYDESK_UNINSTALL_DIR%\" 2>nul & " +
                        "if not exist \"%JOYDESK_UNINSTALL_DIR%\\JoyDeskSetup.exe\" exit /b 0 & " +
                        "ping 127.0.0.1 -n 2 >nul)",
            WorkingDirectory = Path.GetTempPath(),
            CreateNoWindow = true,
            UseShellExecute = false
        };
        psi.Environment["JOYDESK_UNINSTALL_DIR"] = safeDir;
        Process.Start(psi);
    }

    private static void StopRunningJoyDesk()
    {
        // 1. Signal graceful exit event so JoyDesk can release mouse buttons, HID handles, and tray icon cleanly.
        try
        {
            using var exitEv = EventWaitHandle.OpenExisting(GracefulExitEventName);
            exitEv.Set();
        }
        catch { }

        var procs = Process.GetProcessesByName("JoyDesk");
        if (procs.Length == 0) return;

        // Wait up to 2 seconds for graceful shutdown
        long deadline = Environment.TickCount64 + 2000;
        foreach (var p in procs)
        {
            try
            {
                int remaining = (int)Math.Max(0, deadline - Environment.TickCount64);
                if (!p.HasExited && remaining > 0)
                    p.WaitForExit(remaining);
            }
            catch { }
        }

        // Fallback hard kill for any stubborn process
        foreach (var p in procs)
        {
            try
            {
                if (!p.HasExited)
                {
                    p.Kill();
                    p.WaitForExit(1500);
                }
            }
            catch { }
            finally
            {
                p.Dispose();
            }
        }
    }
}
