using System.Windows;
using JoyDesk.Core;
using JoyDesk.Models;
using JoyDesk.Tray;

namespace JoyDesk;

/// <summary>
/// Application entry point: single-instance guard, graceful exit event, engine bootstrap, OSD overlay, and TrayManager wiring.
/// </summary>
public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = @"Local\JoyDesk_SingleInstance_Mutex";
    private const string ActivateEventName = @"Local\JoyDesk_Activate_Event";
    public const string GracefulExitEventName = @"Local\JoyDesk_Exit_Event";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _activateEvent;
    private EventWaitHandle? _exitEvent;
    private Thread? _ipcListenerThread;
    private volatile bool _exiting;

    private JoyDeskEngine? _engine;
    private SystemDeviceMonitor? _deviceMonitor;
    private MainWindow? _mainWindow;
    private OsdOverlayWindow? _osdWindow;
    private TrayManager? _trayManager;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool isElevatedRestart = e.Args.Any(a => a.Equals("--elevated-restart", StringComparison.OrdinalIgnoreCase));
        bool isFirstInstance = false;
        int maxAttempts = isElevatedRestart ? 50 : 1;
        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            _instanceMutex?.Dispose();
            _instanceMutex = new Mutex(true, SingleInstanceMutexName, out isFirstInstance);
            if (isFirstInstance) break;
            if (attempt + 1 < maxAttempts) Thread.Sleep(60);
        }
        if (!isFirstInstance)
        {
            try
            {
                using var ev = EventWaitHandle.OpenExisting(ActivateEventName);
                ev.Set();
            }
            catch { }
            Shutdown();
            return;
        }

        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, GracefulExitEventName);
        var waitHandles = new WaitHandle[] { _activateEvent, _exitEvent };

        _ipcListenerThread = new Thread(() =>
        {
            while (!_exiting)
            {
                try
                {
                    int signaled = WaitHandle.WaitAny(waitHandles);
                    if (_exiting) break;
                    if (signaled == 0)
                        Dispatcher.BeginInvoke(ShowMainWindow);
                    else if (signaled == 1)
                    {
                        Dispatcher.BeginInvoke(ExitApp);
                        break;
                    }
                }
                catch
                {
                    break;
                }
            }
        })
        { IsBackground = true, Name = "JoyDesk-SingleInstanceListener" };
        _ipcListenerThread.Start();

        var config = AppConfig.Load();
        _engine = new JoyDeskEngine(config);
        _deviceMonitor = new SystemDeviceMonitor(_engine);
        _engine.SetDeviceMonitorActive(_deviceMonitor.IsDeviceNotificationActive);
        _engine.Start();

        _engine.NotificationRaised += note => Dispatcher.BeginInvoke(() =>
        {
            if (_exiting) return;
            _osdWindow ??= new OsdOverlayWindow();
            _osdWindow.ShowToast(note);
        });

        _trayManager = new TrayManager(_engine, ShowMainWindow, ApplyPresetFromTray, ExitApp);
        (bool Conn, bool Bt, bool Takeover, bool GamePaused, ControllerMode Mode, string Preset, int Batt, bool Chg)? lastTrayKey = null;
        _engine.SnapshotUpdated += snap =>
        {
            var key = (snap.IsConnected, snap.IsBluetooth, snap.IsTakeoverEnabled, snap.IsPausedForGame, snap.Mode, snap.EffectivePreset, snap.BatteryPercent, snap.IsCharging);
            if (lastTrayKey.HasValue && lastTrayKey.Value == key) return;
            lastTrayKey = key;
            Dispatcher.BeginInvoke(() =>
            {
                if (_exiting) return;
                _trayManager?.UpdateStatus(snap);
            });
        };

        bool forceShow = ShouldForceShowOnStartup(e.Args);
        bool startMinimized = !forceShow &&
                              config.ShowTrayIcon &&
                              (config.StartMinimizedToTray ||
                               e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase)));
        if (!startMinimized)
        {
            ShowMainWindow();
        }
        else
        {
            _engine.SetUiVisible(false);
            var trimTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            trimTimer.Tick += (_, _) =>
            {
                trimTimer.Stop();
                if (!_exiting && (_mainWindow is null || !_mainWindow.IsVisible))
                    TrimWorkingSet();
            };
            trimTimer.Start();
        }
    }

    internal static bool ShouldForceShowOnStartup(string[] args, string? baseDir = null)
    {
        if (args.Any(a => a.Equals("--show", StringComparison.OrdinalIgnoreCase)))
            return true;

        try
        {
            string dir = string.IsNullOrWhiteSpace(baseDir) ? AppContext.BaseDirectory : baseDir;
            string markerPath = System.IO.Path.Combine(dir, ".launch-show");
            if (System.IO.File.Exists(markerPath))
            {
                TimeSpan age = DateTime.UtcNow - System.IO.File.GetLastWriteTimeUtc(markerPath);
                try { System.IO.File.Delete(markerPath); } catch { }
                if (age >= TimeSpan.FromSeconds(-5) && age <= TimeSpan.FromSeconds(30))
                    return true;
            }
        }
        catch { }

        return false;
    }

    public void SetTrayVisible(bool visible) => _trayManager?.SetVisible(visible);

    private void ApplyPresetFromTray(string presetName)
    {
        if (_engine == null) return;
        lock (AppConfig.ConfigSyncRoot)
        {
            _engine.Config.ActivePreset = presetName;
            _engine.Config.ButtonMappings = _engine.Config.ResolvePresetMappings(presetName);
        }
        _engine.Config.Save();
        _engine.SyncActiveMappings();
        _mainWindow?.RefreshFromConfig();
        _trayManager?.UpdateStatus();
        if (!_exiting)
        {
            _osdWindow ??= new OsdOverlayWindow();
            _osdWindow.ShowToast(new OsdNotification($"已切换预设：{presetName}", "全部 18 键映射已立即生效", "green"));
        }
    }

    private void ShowMainWindow()
    {
        if (_engine == null) return;
        _mainWindow ??= new MainWindow(_engine);
        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Topmost = true;
        _mainWindow.Topmost = false;
        _mainWindow.Activate();
        _mainWindow.Focus();
    }

    internal static void TrimWorkingSet()
    {
        try
        {
            GC.Collect(1, GCCollectionMode.Optimized, blocking: false);
            using var proc = System.Diagnostics.Process.GetCurrentProcess();
            NativeMethods.SetProcessWorkingSetSize(proc.Handle, (IntPtr)(-1), (IntPtr)(-1));
        }
        catch { }
    }

    public void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        try { _exitEvent?.Set(); } catch { }
        try { _activateEvent?.Set(); } catch { }
        try { _ipcListenerThread?.Join(300); } catch { }
        _deviceMonitor?.Dispose();
        _deviceMonitor = null;
        _engine?.Dispose();
        _engine = null;
        var tray = _trayManager;
        _trayManager = null;
        try { tray?.Dispose(); } catch { }
        var osd = _osdWindow;
        _osdWindow = null;
        try { osd?.Close(); } catch { }
        try { _activateEvent?.Dispose(); } catch { }
        try { _exitEvent?.Dispose(); } catch { }
        try { _instanceMutex?.ReleaseMutex(); _instanceMutex?.Dispose(); } catch { }
        Shutdown();
    }
}
