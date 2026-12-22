using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace JoyDeskSetup;

public partial class MainWindow : Window
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private string _installedDir = string.Empty;
    private bool _isInstalling;

    public MainWindow()
    {
        InitializeComponent();

        bool isAdmin = InstallerCore.IsRunningAsAdministrator();
        PrivilegeBadgeText.Text = isAdmin
            ? "Windows 11 x64 · 管理员模式"
            : "Windows 11 x64 · 标准用户模式";

        InstallPathBox.Text = InstallerCore.GetDefaultInstallDir();
        UpdateDiskSpaceDisplay(InstallPathBox.Text);

        LaunchAfterCheck.Checked += (_, _) => FinishBtn.Content = "完成并启动";
        LaunchAfterCheck.Unchecked += (_, _) => FinishBtn.Content = "完成";
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int dark = 0;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        int round = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
    }

    private void MinimizeBtn_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void CloseBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!_isInstalling) Close();
    }

    private void InstallPathBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ErrorBanner.Visibility = Visibility.Collapsed;
        UpdateDiskSpaceDisplay(InstallPathBox.Text);
    }

    private void UpdateDiskSpaceDisplay(string path)
    {
        try
        {
            string? root = Path.GetPathRoot(path.Trim());
            if (!string.IsNullOrWhiteSpace(root))
            {
                var drive = new DriveInfo(root);
                if (drive.IsReady)
                {
                    double freeGb = drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
                    DiskSpaceText.Text = $"需要约 13.5 MB · 可用 {freeGb:F1} GB";
                    return;
                }
            }
        }
        catch { }

        DiskSpaceText.Text = "需要约 13.5 MB";
    }

    private void BrowseBtn_Click(object sender, RoutedEventArgs e)
    {
        string current = InstallPathBox.Text.Trim();
        string? initialDir = Directory.Exists(current) ? current : Path.GetDirectoryName(current);
        if (string.IsNullOrWhiteSpace(initialDir) || !Directory.Exists(initialDir))
            initialDir = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

        var dlg = new OpenFolderDialog
        {
            Title = "选择 JoyDesk 安装目录",
            InitialDirectory = initialDir
        };

        if (dlg.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
        {
            string chosen = dlg.FolderName.TrimEnd('\\');
            InstallPathBox.Text = chosen.EndsWith("JoyDesk", StringComparison.OrdinalIgnoreCase)
                ? chosen
                : Path.Combine(chosen, "JoyDesk");
        }
    }

    private async void InstallBtn_Click(object sender, RoutedEventArgs e)
    {
        string targetDir = InstallPathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(targetDir))
        {
            ShowError("请输入有效的安装目录。");
            return;
        }

        ErrorBanner.Visibility = Visibility.Collapsed;
        _isInstalling = true;
        CloseTitleBtn.IsEnabled = false;

        ConfigView.Visibility = Visibility.Collapsed;
        ProgressView.Visibility = Visibility.Visible;
        SetStepState(1, 12);

        bool createDesktop = DesktopShortcutCheck.IsChecked == true;
        bool createStartMenu = StartMenuCheck.IsChecked == true;
        bool autoStart = AutoStartCheck.IsChecked == true;

        try
        {
            await Task.Run(() => PerformInstall(targetDir, createDesktop, createStartMenu, autoStart));

            SetStepState(5, 100);
            await Task.Delay(260);

            _installedDir = targetDir;
            InstalledPathText.Text = targetDir;
            ProgressView.Visibility = Visibility.Collapsed;
            CompleteView.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            ProgressView.Visibility = Visibility.Collapsed;
            ConfigView.Visibility = Visibility.Visible;
            ShowError($"安装失败：{ex.Message}");
        }
        finally
        {
            _isInstalling = false;
            CloseTitleBtn.IsEnabled = true;
        }
    }

    private void FinishBtn_Click(object sender, RoutedEventArgs e)
    {
        if (LaunchAfterCheck.IsChecked == true && !string.IsNullOrWhiteSpace(_installedDir))
        {
            string exePath = Path.Combine(_installedDir, "JoyDesk.exe");
            if (File.Exists(exePath))
            {
                // Write a short-lived marker so JoyDesk shows its main window immediately
                // even if StartMinimizedToTray is enabled (explorer.exe cannot forward CLI args).
                try
                {
                    string markerPath = Path.Combine(_installedDir, ".launch-show");
                    File.WriteAllText(markerPath, DateTime.UtcNow.ToString("O"));
                }
                catch { }

                try
                {
                    // Launch via explorer.exe so JoyDesk runs cleanly in the user's normal desktop session.
                    var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
                    psi.ArgumentList.Add(exePath);
                    Process.Start(psi);
                }
                catch
                {
                    Process.Start(new ProcessStartInfo(exePath)
                    {
                        Arguments = "--show",
                        WorkingDirectory = _installedDir,
                        UseShellExecute = true
                    });
                }
            }
        }
        Close();
    }

    private void ShowError(string message)
    {
        ErrorBannerText.Text = message;
        ErrorBanner.Visibility = Visibility.Visible;
    }

    private void SetStepState(int activeStep, int percent)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
        Dispatcher.Invoke(() =>
        {
            if (SystemParameters.ClientAreaAnimation)
            {
                var anim = new System.Windows.Media.Animation.DoubleAnimation(percent, TimeSpan.FromMilliseconds(220))
                {
                    EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
                };
                InstallProgress.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, anim);
            }
            else
            {
                InstallProgress.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
                InstallProgress.Value = percent;
            }
            ProgressPercentText.Text = $"{percent}%";

            var accent = (Brush)FindResource("AccentPrimary");
            var primary = (Brush)FindResource("TextPrimary");
            var secondary = (Brush)FindResource("TextSecondary");
            var muted = (Brush)FindResource("TextMuted");

            UpdateStepVisual(Step1Icon, Step1Text, 1, activeStep, accent, primary, secondary, muted);
            UpdateStepVisual(Step2Icon, Step2Text, 2, activeStep, accent, primary, secondary, muted);
            UpdateStepVisual(Step3Icon, Step3Text, 3, activeStep, accent, primary, secondary, muted);
            UpdateStepVisual(Step4Icon, Step4Text, 4, activeStep, accent, primary, secondary, muted);
        });
    }

    private static void UpdateStepVisual(
        TextBlock icon, TextBlock label, int stepIndex, int activeStep,
        Brush accent, Brush primary, Brush secondary, Brush muted)
    {
        if (stepIndex < activeStep)
        {
            icon.Text = "✓";
            icon.Foreground = accent;
            label.Foreground = primary;
        }
        else if (stepIndex == activeStep)
        {
            icon.Text = "●";
            icon.Foreground = accent;
            label.Foreground = primary;
        }
        else
        {
            icon.Text = "○";
            icon.Foreground = muted;
            label.Foreground = secondary;
        }
    }

    private void PerformInstall(string targetDir, bool createDesktop, bool createStartMenu, bool autoStart)
    {
        InstallerCore.PerformInstall(targetDir, createDesktop, createStartMenu, autoStart, SetStepState);
    }
}
