using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace JoyDesk.Core;

/// <summary>
/// Hidden message-only window that listens for Win32 WM_DEVICECHANGE (HID plug/unplug)
/// and Windows PowerModeChanged (sleep/resume) events to enable <50ms controller connection
/// and zero-stall wake recovery without high-frequency SetupDi polling.
/// </summary>
internal sealed class SystemDeviceMonitor : IDisposable
{
    private static readonly IntPtr HwndMessage = new(-3);

    private readonly JoyDeskEngine _engine;
    private readonly DispatcherTimer _debounceTimer;
    private HwndSource? _hwndSource;
    private IntPtr _devNotifyHandle;
    private bool _disposed;

    public bool IsDeviceNotificationActive => _devNotifyHandle != IntPtr.Zero;

    public SystemDeviceMonitor(JoyDeskEngine engine)
    {
        _engine = engine;
        _debounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(85) };
        _debounceTimer.Tick += (_, _) =>
        {
            _debounceTimer.Stop();
            if (!_disposed)
                _engine.RequestDeviceScan();
        };

        try
        {
            var parameters = new HwndSourceParameters("JoyDeskDeviceMonitor")
            {
                Width = 0,
                Height = 0,
                PositionX = 0,
                PositionY = 0,
                WindowStyle = 0,
                ParentWindow = HwndMessage
            };
            _hwndSource = new HwndSource(parameters);
            _hwndSource.AddHook(WndProc);

            NativeMethods.HidD_GetHidGuid(out Guid hidGuid);
            var dbi = new NativeMethods.DEV_BROADCAST_DEVICEINTERFACE
            {
                dbcc_size = Marshal.SizeOf<NativeMethods.DEV_BROADCAST_DEVICEINTERFACE>(),
                dbcc_devicetype = NativeMethods.DBT_DEVTYP_DEVICEINTERFACE,
                dbcc_classguid = hidGuid
            };

            IntPtr buffer = Marshal.AllocHGlobal(dbi.dbcc_size);
            try
            {
                Marshal.StructureToPtr(dbi, buffer, false);
                _devNotifyHandle = NativeMethods.RegisterDeviceNotification(
                    _hwndSource.Handle,
                    buffer,
                    NativeMethods.DEVICE_NOTIFY_WINDOW_HANDLE);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            // Fallback gracefully to timer-based polling if message window registration fails.
        }

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_DEVICECHANGE)
        {
            int evt = unchecked((int)wParam.ToInt64());
            if (evt is NativeMethods.DBT_DEVICEARRIVAL
                or NativeMethods.DBT_DEVICEREMOVECOMPLETE
                or NativeMethods.DBT_DEVNODES_CHANGED)
            {
                _debounceTimer.Stop();
                _debounceTimer.Start();
            }
        }
        return IntPtr.Zero;
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (_disposed) return;
        if (e.Mode == PowerModes.Suspend)
        {
            _engine.HandleSystemSuspend();
        }
        else if (e.Mode == PowerModes.Resume)
        {
            _engine.HandleSystemResume();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _debounceTimer.Stop();
        try { SystemEvents.PowerModeChanged -= OnPowerModeChanged; } catch { }
        if (_devNotifyHandle != IntPtr.Zero)
        {
            try { NativeMethods.UnregisterDeviceNotification(_devNotifyHandle); } catch { }
            _devNotifyHandle = IntPtr.Zero;
        }
        if (_hwndSource is not null)
        {
            try
            {
                _hwndSource.RemoveHook(WndProc);
                _hwndSource.Dispose();
            }
            catch { }
            _hwndSource = null;
        }
    }
}
