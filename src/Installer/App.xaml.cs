using System.IO;
using System.Windows;

namespace JoyDeskSetup;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Silent install mode (used for unattended deployment & end-to-end verification):
        //   JoyDeskSetup.exe --silent-install "<TargetDir>" [--no-desktop] [--no-startmenu] [--autostart]
        int silentInstallIdx = Array.FindIndex(e.Args, a => a.Equals("--silent-install", StringComparison.OrdinalIgnoreCase));
        if (silentInstallIdx >= 0)
        {
            try
            {
                string targetDir = (silentInstallIdx + 1 < e.Args.Length && !e.Args[silentInstallIdx + 1].StartsWith("--"))
                    ? e.Args[silentInstallIdx + 1]
                    : InstallerCore.GetDefaultInstallDir();

                bool createDesktop = !e.Args.Any(a => a.Equals("--no-desktop", StringComparison.OrdinalIgnoreCase));
                bool createStartMenu = !e.Args.Any(a => a.Equals("--no-startmenu", StringComparison.OrdinalIgnoreCase));
                bool autoStart = e.Args.Any(a => a.Equals("--autostart", StringComparison.OrdinalIgnoreCase));

                InstallerCore.PerformInstall(targetDir, createDesktop, createStartMenu, autoStart);
                Shutdown(0);
            }
            catch
            {
                Shutdown(1);
            }
            return;
        }

        // Silent uninstall mode:
        //   JoyDeskSetup.exe --silent-uninstall
        if (e.Args.Any(a => a.Equals("--silent-uninstall", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                string? installDir = InstallerCore.PerformUninstallCleanup();
                InstallerCore.ScheduleDirectorySelfDelete(installDir);
                Shutdown(0);
            }
            catch
            {
                Shutdown(1);
            }
            return;
        }

        // Interactive uninstall mode (triggered from Windows Settings -> Installed Apps)
        if (e.Args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase)))
        {
            RunInteractiveUninstall();
            Shutdown();
            return;
        }

        var win = new MainWindow();
        win.Show();
    }

    private static void RunInteractiveUninstall()
    {
        var confirm = MessageBox.Show(
            "确定要卸载 JoyDesk 并移除快捷方式和开机自启项吗？",
            "卸载 JoyDesk",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            string? installDir = InstallerCore.PerformUninstallCleanup();

            // Show completion dialog BEFORE scheduling self-delete so the process exits
            // immediately after the user clicks OK, preventing any file-lock race on JoyDeskSetup.exe.
            MessageBox.Show("JoyDesk 已卸载完成。", "卸载 JoyDesk", MessageBoxButton.OK, MessageBoxImage.Information);

            InstallerCore.ScheduleDirectorySelfDelete(installDir);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"卸载过程中出现问题：{ex.Message}", "卸载 JoyDesk", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
