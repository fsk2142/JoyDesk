using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace JoyDesk.Core;

public enum SwitchDeviceKind
{
    Unknown = 0,
    SwitchPro = 1,
    JoyConL = 2,
    JoyConR = 3
}

public enum ControllerMode
{
    None = 0,
    SwitchPro = 1,
    DualJoyCon = 2,
    SingleJoyConL = 3,
    SingleJoyConR = 4
}

public sealed record ProControllerState(
    double LeftX,
    double LeftY,
    double RightX,
    double RightY,
    HashSet<string> Buttons,
    byte ReportId,
    int BatteryPercent = -1,
    bool IsCharging = false);

public sealed class StickCalibrator
{
    private const int MinNeutralRaw = 1550;
    private const int MaxNeutralRaw = 2550;
    private const int MaxNeutralSpread = 64;
    private const double DefaultRange = 1450.0;
    private const double MinValidDelta = 550.0;
    private const double MaxValidDelta = 2048.0;

    private readonly object _lock = new();
    private double _lxCenter = 2048.0;
    private double _lyCenter = 2048.0;
    private double _rxCenter = 2048.0;
    private double _ryCenter = 2048.0;

    private double _lxPosDelta = DefaultRange, _lxNegDelta = DefaultRange;
    private double _lyPosDelta = DefaultRange, _lyNegDelta = DefaultRange;
    private double _rxPosDelta = DefaultRange, _rxNegDelta = DefaultRange;
    private double _ryPosDelta = DefaultRange, _ryNegDelta = DefaultRange;

    private int _samples;
    private double _lxSum, _lySum, _rxSum, _rySum;
    private int _lxMin = int.MaxValue, _lxMax = int.MinValue;
    private int _lyMin = int.MaxValue, _lyMax = int.MinValue;
    private int _rxMin = int.MaxValue, _rxMax = int.MinValue;
    private int _ryMin = int.MaxValue, _ryMax = int.MinValue;

    public double LxCenter { get { lock (_lock) return _lxCenter; } }
    public double LyCenter { get { lock (_lock) return _lyCenter; } }
    public double RxCenter { get { lock (_lock) return _rxCenter; } }
    public double RyCenter { get { lock (_lock) return _ryCenter; } }

    private bool _hasFactoryCalibration;

    public void Reset()
    {
        lock (_lock)
        {
            _hasFactoryCalibration = false;
            _samples = 0;
            _lxSum = _lySum = _rxSum = _rySum = 0;
            ResetMinMaxUnlocked();
            _lxCenter = _lyCenter = _rxCenter = _ryCenter = 2048.0;
            _lxPosDelta = _lxNegDelta = _lyPosDelta = _lyNegDelta = DefaultRange;
            _rxPosDelta = _rxNegDelta = _ryPosDelta = _ryNegDelta = DefaultRange;
        }
    }

    public void ApplyFactoryCalibration(int lxCenter, int lyCenter, int rxCenter, int ryCenter)
    {
        ApplyLeftSpiCalibration(lxCenter, lyCenter, 0, 0, 0, 0);
        ApplyRightSpiCalibration(rxCenter, ryCenter, 0, 0, 0, 0);
    }

    public bool ApplyLeftSpiCalibration(int cx, int cy, int xMaxDelta, int xMinDelta, int yMaxDelta, int yMinDelta)
    {
        lock (_lock)
        {
            if (cx is < MinNeutralRaw or > MaxNeutralRaw || cy is < MinNeutralRaw or > MaxNeutralRaw)
                return false;
            _lxCenter = cx;
            _lyCenter = cy;
            if (xMaxDelta is >= (int)MinValidDelta and <= (int)MaxValidDelta) _lxPosDelta = xMaxDelta;
            if (xMinDelta is >= (int)MinValidDelta and <= (int)MaxValidDelta) _lxNegDelta = xMinDelta;
            if (yMaxDelta is >= (int)MinValidDelta and <= (int)MaxValidDelta) _lyPosDelta = yMaxDelta;
            if (yMinDelta is >= (int)MinValidDelta and <= (int)MaxValidDelta) _lyNegDelta = yMinDelta;
            _hasFactoryCalibration = true;
            _samples = 10;
            return true;
        }
    }

    public bool ApplyRightSpiCalibration(int cx, int cy, int xMaxDelta, int xMinDelta, int yMaxDelta, int yMinDelta)
    {
        lock (_lock)
        {
            if (cx is < MinNeutralRaw or > MaxNeutralRaw || cy is < MinNeutralRaw or > MaxNeutralRaw)
                return false;
            _rxCenter = cx;
            _ryCenter = cy;
            if (xMaxDelta is >= (int)MinValidDelta and <= (int)MaxValidDelta) _rxPosDelta = xMaxDelta;
            if (xMinDelta is >= (int)MinValidDelta and <= (int)MaxValidDelta) _rxNegDelta = xMinDelta;
            if (yMaxDelta is >= (int)MinValidDelta and <= (int)MaxValidDelta) _ryPosDelta = yMaxDelta;
            if (yMinDelta is >= (int)MinValidDelta and <= (int)MaxValidDelta) _ryNegDelta = yMinDelta;
            _hasFactoryCalibration = true;
            _samples = 10;
            return true;
        }
    }

    public (double Lx, double Ly, double Rx, double Ry) Normalize(int lxRaw, int lyRaw, int rxRaw, int ryRaw)
    {
        lock (_lock)
        {
            double lx = NormalizeAxis(lxRaw, _lxCenter, _lxPosDelta, _lxNegDelta);
            double ly = NormalizeAxis(lyRaw, _lyCenter, _lyPosDelta, _lyNegDelta);
            double rx = NormalizeAxis(rxRaw, _rxCenter, _rxPosDelta, _rxNegDelta);
            double ry = NormalizeAxis(ryRaw, _ryCenter, _ryPosDelta, _ryNegDelta);
            return (lx, ly, rx, ry);
        }
    }

    private static double NormalizeAxis(int raw, double center, double posDelta, double negDelta)
    {
        double diff = raw - center;
        double denom = diff >= 0 ? posDelta : negDelta;
        return Math.Clamp(diff / Math.Max(MinValidDelta, denom), -1.0, 1.0);
    }

    private void ResetMinMaxUnlocked()
    {
        _lxMin = _lyMin = _rxMin = _ryMin = int.MaxValue;
        _lxMax = _lyMax = _rxMax = _ryMax = int.MinValue;
    }

    public void FeedNeutralSample(int lxRaw, int lyRaw, int rxRaw, int ryRaw)
    {
        lock (_lock)
        {
            if (_hasFactoryCalibration || _samples >= 10) return;
            bool validL = lxRaw is >= MinNeutralRaw and <= MaxNeutralRaw && lyRaw is >= MinNeutralRaw and <= MaxNeutralRaw;
            bool validR = rxRaw is >= MinNeutralRaw and <= MaxNeutralRaw && ryRaw is >= MinNeutralRaw and <= MaxNeutralRaw;
            if (!validL && !validR)
            {
                if (_samples > 0)
                {
                    _samples = 0;
                    _lxSum = _lySum = _rxSum = _rySum = 0;
                    ResetMinMaxUnlocked();
                }
                return;
            }

            int lx = validL ? lxRaw : (int)Math.Round(_lxCenter);
            int ly = validL ? lyRaw : (int)Math.Round(_lyCenter);
            int rx = validR ? rxRaw : (int)Math.Round(_rxCenter);
            int ry = validR ? ryRaw : (int)Math.Round(_ryCenter);

            _lxMin = Math.Min(_lxMin, lx); _lxMax = Math.Max(_lxMax, lx);
            _lyMin = Math.Min(_lyMin, ly); _lyMax = Math.Max(_lyMax, ly);
            _rxMin = Math.Min(_rxMin, rx); _rxMax = Math.Max(_rxMax, rx);
            _ryMin = Math.Min(_ryMin, ry); _ryMax = Math.Max(_ryMax, ry);

            // Reject moving sticks so touching the stick on wake never locks an off-center neutral point
            if (_lxMax - _lxMin > MaxNeutralSpread || _lyMax - _lyMin > MaxNeutralSpread ||
                _rxMax - _rxMin > MaxNeutralSpread || _ryMax - _ryMin > MaxNeutralSpread)
            {
                _samples = 0;
                _lxSum = _lySum = _rxSum = _rySum = 0;
                ResetMinMaxUnlocked();
                return;
            }

            _lxSum += lx;
            _lySum += ly;
            _rxSum += rx;
            _rySum += ry;
            _samples++;
            if (_samples == 10)
            {
                _lxCenter = _lxSum / 10.0;
                _lyCenter = _lySum / 10.0;
                _rxCenter = _rxSum / 10.0;
                _ryCenter = _rySum / 10.0;
            }
        }
    }

    public (double Lx, double Ly, double Rx, double Ry) GetCenters()
    {
        lock (_lock)
            return (_lxCenter, _lyCenter, _rxCenter, _ryCenter);
    }
}

public static class SwitchProPacketParser
{
    private static readonly HashSet<string> EmptyButtons = new(0);
    public static SwitchDeviceKind DetectDeviceKind(string path)
    {
        if (!path.Contains("057e", StringComparison.OrdinalIgnoreCase))
            return SwitchDeviceKind.Unknown;

        if (path.Contains("2009", StringComparison.OrdinalIgnoreCase))
            return SwitchDeviceKind.SwitchPro;
        if (path.Contains("2006", StringComparison.OrdinalIgnoreCase))
            return SwitchDeviceKind.JoyConL;
        if (path.Contains("2007", StringComparison.OrdinalIgnoreCase))
            return SwitchDeviceKind.JoyConR;

        return SwitchDeviceKind.Unknown;
    }

    public static bool IsSwitchProPath(string path) => DetectDeviceKind(path) == SwitchDeviceKind.SwitchPro;

    public static bool IsBluetoothPath(string path) =>
        path.Contains("00001124", StringComparison.OrdinalIgnoreCase) ||
        path.Contains("bth", StringComparison.OrdinalIgnoreCase) ||
        path.Contains("bluetooth", StringComparison.OrdinalIgnoreCase) ||
        path.Contains("vid&0002057e", StringComparison.OrdinalIgnoreCase);

    public static string ExtractBluetoothMac(string path)
    {
        if (!IsBluetoothPath(path)) return "";
        var m = Regex.Match(path, @"[&_#]([0-9a-fA-F]{12})(?:[&_#]|$)");
        if (!m.Success) return "";
        string hex = m.Groups[1].Value.ToUpperInvariant();
        return string.Join(":", Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2)));
    }

    /// <summary>
    /// Builds a Nintendo Switch HID 0x01 subcommand output report padded to the device's
    /// exact HIDP_CAPS.OutputReportByteLength (minimum 49 bytes for Bluetooth HID compatibility).
    /// </summary>
    public static byte[] BuildSubcommandPacket(byte packetCounter, byte subcommand, ReadOnlySpan<byte> args, int outputReportLength = 49)
    {
        int len = Math.Max(49, outputReportLength);
        byte[] buf = new byte[len];
        buf[0] = 0x01;
        buf[1] = (byte)(packetCounter & 0x0F);
        // Neutral HD rumble data (required so controller accepts subcommand)
        buf[2] = 0x00; buf[3] = 0x01; buf[4] = 0x40; buf[5] = 0x40;
        buf[6] = 0x00; buf[7] = 0x01; buf[8] = 0x40; buf[9] = 0x40;
        buf[10] = subcommand;
        int copyLen = Math.Min(args.Length, len - 11);
        if (copyLen > 0)
            args[..copyLen].CopyTo(buf.AsSpan(11));
        return buf;
    }

    /// <summary>
    /// Pads any HID output report (including 2-byte USB 0x80 handshake commands) to the exact
    /// HIDP_CAPS.OutputReportByteLength required by Windows hidusb.sys / hidbth.sys.
    /// </summary>
    public static byte[] PadOutputReport(byte[] data, int outputReportLength)
    {
        if (data.Length == 0 || outputReportLength <= 0 || data.Length >= outputReportLength)
            return data;
        byte[] payload = new byte[outputReportLength];
        Buffer.BlockCopy(data, 0, payload, 0, data.Length);
        return payload;
    }

    /// <summary>
    /// Decodes a 9-byte Nintendo Switch SPI stick calibration block (factory 0x603D or user 0x8012/0x801D).
    /// Left layout: [xMax, yMax], [xCenter, yCenter], [xMin, yMin].
    /// Right layout: [xCenter, yCenter], [xMin, yMin], [xMax, yMax].
    /// </summary>
    public static bool TryParseSpiStick9Bytes(
        ReadOnlySpan<byte> d,
        bool isLeft,
        out int cx,
        out int cy,
        out int xMaxDelta,
        out int xMinDelta,
        out int yMaxDelta,
        out int yMinDelta)
    {
        cx = cy = xMaxDelta = xMinDelta = yMaxDelta = yMinDelta = 0;
        if (d.Length < 9) return false;

        int p0x = ((d[1] << 8) & 0xF00) | d[0];
        int p0y = (d[2] << 4) | (d[1] >> 4);
        int p1x = ((d[4] << 8) & 0xF00) | d[3];
        int p1y = (d[5] << 4) | (d[4] >> 4);
        int p2x = ((d[7] << 8) & 0xF00) | d[6];
        int p2y = (d[8] << 4) | (d[7] >> 4);

        if (isLeft)
        {
            xMaxDelta = p0x; yMaxDelta = p0y;
            cx = p1x; cy = p1y;
            xMinDelta = p2x; yMinDelta = p2y;
        }
        else
        {
            cx = p0x; cy = p0y;
            xMinDelta = p1x; yMinDelta = p1y;
            xMaxDelta = p2x; yMaxDelta = p2y;
        }

        return cx is >= 1550 and <= 2550 && cy is >= 1550 and <= 2550;
    }

    public static ProControllerState? Parse(ReadOnlySpan<byte> b, StickCalibrator calibrator, SwitchDeviceKind kind = SwitchDeviceKind.SwitchPro)
    {
        if (b.Length < 12) return null;
        byte reportId = b[0];
        if (reportId is 0x30 or 0x21)
            return ParseStandardReport(b, reportId, calibrator, kind);
        if (reportId == 0x3F)
            return ParseSimpleReport(b, calibrator);
        return null;
    }

    public static ProControllerState ParseStandardReport(
        ReadOnlySpan<byte> b,
        byte reportId,
        StickCalibrator calibrator,
        SwitchDeviceKind kind = SwitchDeviceKind.SwitchPro)
    {
        if (b.Length < 12)
            return new ProControllerState(0, 0, 0, 0, EmptyButtons, reportId);

        byte right = b[3];
        byte shared = b[4];
        byte left = b[5];

        bool hasRight = kind is SwitchDeviceKind.SwitchPro or SwitchDeviceKind.JoyConR && ((right & 0xCF) != 0 || (shared & 0x16) != 0);
        bool hasLeft = kind is SwitchDeviceKind.SwitchPro or SwitchDeviceKind.JoyConL && ((left & 0xCF) != 0 || (shared & 0x29) != 0);
        HashSet<string> buttons = (hasRight || hasLeft) ? new HashSet<string>(8) : EmptyButtons;

        if (hasRight)
        {
            if ((right & 0x01) != 0) buttons.Add("Y");
            if ((right & 0x02) != 0) buttons.Add("X");
            if ((right & 0x04) != 0) buttons.Add("B");
            if ((right & 0x08) != 0) buttons.Add("A");
            if ((right & 0x40) != 0) buttons.Add("R");
            if ((right & 0x80) != 0) buttons.Add("ZR");

            if ((shared & 0x02) != 0) buttons.Add("Plus");
            if ((shared & 0x04) != 0) buttons.Add("RStick");
            if ((shared & 0x10) != 0) buttons.Add("Home");
        }

        if (hasLeft)
        {
            if ((shared & 0x01) != 0) buttons.Add("Minus");
            if ((shared & 0x08) != 0) buttons.Add("LStick");
            if ((shared & 0x20) != 0) buttons.Add("Capture");

            if ((left & 0x01) != 0) buttons.Add("DpadDown");
            if ((left & 0x02) != 0) buttons.Add("DpadUp");
            if ((left & 0x04) != 0) buttons.Add("DpadRight");
            if ((left & 0x08) != 0) buttons.Add("DpadLeft");
            if ((left & 0x40) != 0) buttons.Add("L");
            if ((left & 0x80) != 0) buttons.Add("ZL");
        }

        int lxRaw = b[6] | ((b[7] & 0x0F) << 8);
        int lyRaw = (b[7] >> 4) | (b[8] << 4);
        int rxRaw = b[9] | ((b[10] & 0x0F) << 8);
        int ryRaw = (b[10] >> 4) | (b[11] << 4);

        calibrator.FeedNeutralSample(lxRaw, lyRaw, rxRaw, ryRaw);
        var (nlx, nly, nrx, nry) = calibrator.Normalize(lxRaw, lyRaw, rxRaw, ryRaw);

        int battNibble = (b[2] >> 4) & 0x0F;
        bool isCharging = (battNibble & 0x01) != 0;
        int battLevel = (battNibble >> 1) & 0x07;
        int batteryPercent = battLevel switch
        {
            >= 4 => 100,
            3 => 75,
            2 => 50,
            1 => 25,
            _ => 5
        };

        double lx = kind == SwitchDeviceKind.JoyConR ? 0 : nlx;
        double ly = kind == SwitchDeviceKind.JoyConR ? 0 : nly;
        double rx = kind == SwitchDeviceKind.JoyConL ? 0 : nrx;
        double ry = kind == SwitchDeviceKind.JoyConL ? 0 : nry;

        return new ProControllerState(lx, ly, rx, ry, buttons, reportId, batteryPercent, isCharging);
    }

    public static ProControllerState ParseSimpleReport(ReadOnlySpan<byte> b, StickCalibrator? calibrator = null)
    {
        if (b.Length < 12)
            return new ProControllerState(0, 0, 0, 0, EmptyButtons, 0x3F);

        byte b1 = b[1];
        byte b2 = b[2];
        byte hat = b[3];
        bool anyBtn = b1 != 0 || (b2 & 0x3F) != 0 || hat < 8;
        HashSet<string> buttons = anyBtn ? new HashSet<string>(8) : EmptyButtons;

        if (anyBtn)
        {
            if ((b1 & 0x01) != 0) buttons.Add("B");
            if ((b1 & 0x02) != 0) buttons.Add("A");
            if ((b1 & 0x04) != 0) buttons.Add("Y");
            if ((b1 & 0x08) != 0) buttons.Add("X");
            if ((b1 & 0x10) != 0) buttons.Add("L");
            if ((b1 & 0x20) != 0) buttons.Add("R");
            if ((b1 & 0x40) != 0) buttons.Add("ZL");
            if ((b1 & 0x80) != 0) buttons.Add("ZR");

            if ((b2 & 0x01) != 0) buttons.Add("Minus");
            if ((b2 & 0x02) != 0) buttons.Add("Plus");
            if ((b2 & 0x04) != 0) buttons.Add("LStick");
            if ((b2 & 0x08) != 0) buttons.Add("RStick");
            if ((b2 & 0x10) != 0) buttons.Add("Home");
            if ((b2 & 0x20) != 0) buttons.Add("Capture");

            if (hat is 0 or 1 or 7) buttons.Add("DpadUp");
            if (hat is 1 or 2 or 3) buttons.Add("DpadRight");
            if (hat is 3 or 4 or 5) buttons.Add("DpadDown");
            if (hat is 5 or 6 or 7) buttons.Add("DpadLeft");
        }

        ushort lxRaw16 = BitConverter.ToUInt16(b.Slice(4, 2));
        ushort lyRaw16 = BitConverter.ToUInt16(b.Slice(6, 2));
        ushort rxRaw16 = BitConverter.ToUInt16(b.Slice(8, 2));
        ushort ryRaw16 = BitConverter.ToUInt16(b.Slice(10, 2));

        double lx, ly, rx, ry;
        if (calibrator is not null)
        {
            int lx12 = lxRaw16 >> 4;
            int ly12 = 4095 - (lyRaw16 >> 4);
            int rx12 = rxRaw16 >> 4;
            int ry12 = 4095 - (ryRaw16 >> 4);
            calibrator.FeedNeutralSample(lx12, ly12, rx12, ry12);
            (lx, ly, rx, ry) = calibrator.Normalize(lx12, ly12, rx12, ry12);
        }
        else
        {
            lx = Math.Clamp((lxRaw16 - 32768.0) / 30000.0, -1.0, 1.0);
            ly = Math.Clamp(-(lyRaw16 - 32768.0) / 30000.0, -1.0, 1.0);
            rx = Math.Clamp((rxRaw16 - 32768.0) / 30000.0, -1.0, 1.0);
            ry = Math.Clamp(-(ryRaw16 - 32768.0) / 30000.0, -1.0, 1.0);
        }

        return new ProControllerState(lx, ly, rx, ry, buttons, 0x3F);
    }

    public static ProControllerState MergeDualJoyCon(ProControllerState left, ProControllerState right)
    {
        HashSet<string> merged;
        if (left.Buttons.Count == 0 && right.Buttons.Count == 0)
            merged = EmptyButtons;
        else if (left.Buttons.Count == 0)
            merged = right.Buttons;
        else if (right.Buttons.Count == 0)
            merged = left.Buttons;
        else
        {
            merged = new HashSet<string>(left.Buttons.Count + right.Buttons.Count);
            foreach (var b in left.Buttons) merged.Add(b);
            foreach (var b in right.Buttons) merged.Add(b);
        }

        int batt = (left.BatteryPercent, right.BatteryPercent) switch
        {
            ( >= 0, >= 0) => Math.Min(left.BatteryPercent, right.BatteryPercent),
            ( >= 0, _) => left.BatteryPercent,
            (_, >= 0) => right.BatteryPercent,
            _ => -1
        };

        return new ProControllerState(
            left.LeftX,
            left.LeftY,
            right.RightX,
            right.RightY,
            merged,
            left.ReportId != 0 ? left.ReportId : right.ReportId,
            batt,
            left.IsCharging || right.IsCharging);
    }
}

public sealed class SwitchProController : IDisposable
{
    private readonly object _stateLock = new();
    private readonly object _ackLock = new();
    private byte _waitingAckSubcmd;
    private TaskCompletionSource<byte[]?>? _ackTcs;
    private long _sessionId;
    private SafeFileHandle? _handle;
    private FileStream? _stream;
    private CancellationTokenSource? _readCts;
    private Task? _readTask;
    private int _packetCounter;
    private int _inputReportLength = 64;
    private int _outputReportLength = 49;
    private volatile bool _receivedStandardReport;
    private volatile bool _readLoopAlive;
    private volatile bool _preferSetOutputReport;
    private volatile bool _isLowPowerMode;
    private volatile bool _rumbleHwEnabled = true;
    private volatile bool _disposed;
    private long _connectedTickMs;
    private long _lastPacketTickMs;
    private long _nextLowPowerAttemptTickMs;
    private readonly SemaphoreSlim _writeSem = new(1, 1);
    private readonly SemaphoreSlim _ackSem = new(1, 1);
    private readonly StickCalibrator _calibrator = new();

    public SwitchDeviceKind Kind { get; private set; } = SwitchDeviceKind.Unknown;
    public bool IsConnected => !_disposed && _readLoopAlive && _handle is { IsInvalid: false, IsClosed: false };
    public bool IsBluetooth { get; private set; }
    public bool HasReceivedStandardReport => _receivedStandardReport;
    public bool IsLowPowerMode => _isLowPowerMode;
    public string BluetoothMac { get; private set; } = "";
    public double PacketIntervalMs { get; private set; }
    public string ConnectionType { get; private set; } = "未连接";
    public string DevicePath { get; private set; } = "";
    public ProControllerState LatestState { get; private set; } = new(0, 0, 0, 0, [], 0);

    public bool HasReceivedPacket => Interlocked.Read(ref _lastPacketTickMs) > 0;

    /// <summary>
    /// True when the handle opened, yet packets have not arrived within silentMs
    /// (either stale USB HID node after switching to Bluetooth, or powered-off BT device).
    /// </summary>
    public bool IsStaleOrSilent(long silentMs = 2600)
    {
        if (!IsConnected) return false;
        long now = Environment.TickCount64;
        long lastPkt = Interlocked.Read(ref _lastPacketTickMs);
        if (lastPkt == 0)
            return now - Interlocked.Read(ref _connectedTickMs) > silentMs;
        return now - lastPkt > silentMs;
    }

    public void RecalibrateSticks() => _calibrator.Reset();

    public event Action? Disconnected;
    /// <summary>
    /// Raised on incoming packets; bool argument is true only when real button or stick activity occurred.
    /// </summary>
    public event Action<bool>? PacketReceived;

    /// <summary>12-byte factory shell/button/grip RGB read from SPI 0x6050..0x605B on connect.</summary>
    public byte[]? HardwareColorBytes { get; private set; }

    public static List<(string Path, SwitchDeviceKind Kind, bool IsBluetooth)> FindAllSwitchDevices()
    {
        var results = new List<(string, SwitchDeviceKind, bool)>();
        NativeMethods.HidD_GetHidGuid(out Guid hidGuid);
        IntPtr devInfo = NativeMethods.SetupDiGetClassDevs(
            ref hidGuid, IntPtr.Zero, IntPtr.Zero,
            NativeMethods.DIGCF_PRESENT | NativeMethods.DIGCF_DEVICEINTERFACE);

        if (devInfo == IntPtr.Zero || devInfo == new IntPtr(-1))
            return results;

        try
        {
            var ifaceData = new NativeMethods.SP_DEVICE_INTERFACE_DATA
            {
                cbSize = Marshal.SizeOf<NativeMethods.SP_DEVICE_INTERFACE_DATA>()
            };

            uint idx = 0;
            while (NativeMethods.SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref hidGuid, idx++, ref ifaceData))
            {
                NativeMethods.SetupDiGetDeviceInterfaceDetail(devInfo, ref ifaceData, IntPtr.Zero, 0, out uint reqSize, IntPtr.Zero);
                if (reqSize == 0) continue;

                IntPtr detailBuf = Marshal.AllocHGlobal((int)reqSize);
                try
                {
                    Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                    if (!NativeMethods.SetupDiGetDeviceInterfaceDetail(devInfo, ref ifaceData, detailBuf, reqSize, out _, IntPtr.Zero))
                        continue;

                    string path = Marshal.PtrToStringUni(detailBuf + 4) ?? "";
                    SwitchDeviceKind kind = SwitchProPacketParser.DetectDeviceKind(path);
                    if (kind != SwitchDeviceKind.Unknown)
                    {
                        results.Add((path, kind, SwitchProPacketParser.IsBluetoothPath(path)));
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuf);
                }
            }
        }
        finally
        {
            NativeMethods.SetupDiDestroyDeviceInfoList(devInfo);
        }

        return results;
    }

    public bool TryConnect(string path, SwitchDeviceKind kind, bool isBluetooth, bool enableRumbleHw = true)
    {
        if (_disposed) return false;
        Disconnect();

        IntPtr rawHandle = NativeMethods.CreateFile(
            path,
            NativeMethods.GENERIC_READ | NativeMethods.GENERIC_WRITE,
            NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE,
            IntPtr.Zero,
            NativeMethods.OPEN_EXISTING,
            NativeMethods.FILE_FLAG_OVERLAPPED,
            IntPtr.Zero);

        if (rawHandle == IntPtr.Zero || rawHandle == new IntPtr(-1))
            return false;

        SafeFileHandle? safeHandle = null;
        FileStream? stream = null;
        CancellationTokenSource? cts = null;
        try
        {
            safeHandle = new SafeFileHandle(rawHandle, ownsHandle: true);
            QueryHidCaps(safeHandle, out int inLen, out int outLen);
            int inputLen = Math.Max(64, inLen);
            int outputLen = Math.Max(49, outLen);
            // bufferSize: 0 disables BufferedFileStreamStrategy so concurrent ReadAsync + WriteAsync
            // on the same OVERLAPPED HID handle never block each other on a shared buffer/semaphore.
            stream = new FileStream(safeHandle, FileAccess.ReadWrite, bufferSize: 0, isAsync: true);
            cts = new CancellationTokenSource();

            long sessionId;
            CancellationToken ct;
            lock (_stateLock)
            {
                if (_disposed)
                {
                    cts.Dispose();
                    stream.Dispose();
                    safeHandle.Dispose();
                    return false;
                }

                sessionId = ++_sessionId;
                _inputReportLength = inputLen;
                _outputReportLength = outputLen;
                _handle = safeHandle;
                _stream = stream;
                _readCts = cts;
                Kind = kind;
                DevicePath = path;
                IsBluetooth = isBluetooth;
                BluetoothMac = SwitchProPacketParser.ExtractBluetoothMac(path);
                PacketIntervalMs = 0;
                ConnectionType = isBluetooth ? "蓝牙" : "USB 有线";
                _receivedStandardReport = false;
                _preferSetOutputReport = false;
                _isLowPowerMode = false;
                _rumbleHwEnabled = enableRumbleHw;
                _readLoopAlive = true;
                Interlocked.Exchange(ref _connectedTickMs, Environment.TickCount64);
                Interlocked.Exchange(ref _lastPacketTickMs, 0);
                Interlocked.Exchange(ref _nextLowPowerAttemptTickMs, 0);
                _calibrator.Reset();
                ct = cts.Token;
            }

            // Start async reader BEFORE sending init subcommands (required by Windows bthhid.sys)
            _readTask = Task.Run(() => ReadLoopAsync(sessionId, stream, kind, inputLen, ct), ct);
            _ = Task.Run(() => InitializeControllerAsync(sessionId, kind, isBluetooth, enableRumbleHw, ct), ct);
            return true;
        }
        catch
        {
            try { cts?.Dispose(); } catch { }
            try { stream?.Dispose(); } catch { }
            try { safeHandle?.Dispose(); } catch { }
            return false;
        }
    }

    private static void QueryHidCaps(SafeFileHandle handle, out int inputLen, out int outputLen)
    {
        inputLen = 64;
        outputLen = 49;
        if (NativeMethods.HidD_GetPreparsedData(handle, out IntPtr preparsed) && preparsed != IntPtr.Zero)
        {
            try
            {
                if (NativeMethods.HidP_GetCaps(preparsed, out var caps) == NativeMethods.HIDP_STATUS_SUCCESS)
                {
                    if (caps.InputReportByteLength > 0) inputLen = caps.InputReportByteLength;
                    if (caps.OutputReportByteLength > 0) outputLen = caps.OutputReportByteLength;
                }
            }
            finally
            {
                NativeMethods.HidD_FreePreparsedData(preparsed);
            }
        }
    }

    private async Task InitializeControllerAsync(long sessionId, SwitchDeviceKind kind, bool isBluetooth, bool enableRumbleHw, CancellationToken ct)
    {
        try
        {
            await Task.Delay(isBluetooth ? 60 : 40, ct);

            if (!isBluetooth)
            {
                // Fast USB HID handshake first (compatible with both official & 3rd-party Switch Pro controllers):
                // 0x80 0x02 (handshake) -> 0x80 0x04 (force USB HID streaming / disable timeout)
                await WriteRawAsync([0x80, 0x02], ct, sessionId);
                await Task.Delay(40, ct);
                await WriteRawAsync([0x80, 0x04], ct, sessionId);
                await Task.Delay(40, ct);
            }

            // ACK-driven fast subcommand sequence FIRST: enter 60Hz/125Hz 0x30 stream & lock P1 solid LED ASAP
            // (avoids 230ms delay on third-party controllers that ignore SPI 0x10 / IMU 0x40 ACKs)
            for (int attempt = 0; attempt < 4 && !ct.IsCancellationRequested && IsSessionActive(sessionId); attempt++)
            {
                if (!isBluetooth && attempt > 0 && !_receivedStandardReport)
                {
                    if (attempt == 1)
                    {
                        // Fallback to full 3Mbit baudrate negotiation sequence (0x02 -> 0x03 -> 0x02 -> 0x04)
                        await WriteRawAsync([0x80, 0x02], ct, sessionId);
                        await Task.Delay(50, ct);
                        await WriteRawAsync([0x80, 0x03], ct, sessionId);
                        await Task.Delay(50, ct);
                    }
                    await WriteRawAsync([0x80, 0x02], ct, sessionId);
                    await Task.Delay(40, ct);
                    await WriteRawAsync([0x80, 0x04], ct, sessionId);
                    await Task.Delay(40, ct);
                }

                // 0x03 [0x30]: Switch to 60Hz standard full report mode (stops Bluetooth 4-LED scan)
                var modeAck = await SendSubcommandWithAckAsync(0x03, [0x30], ct, sessionId, timeoutMs: 150);

                // 0x30 [0x01]: Set Player 1 LED solid ON (low nibble 0x01 = P1 solid, high nibble 0x00 = no flash)
                var ledAck = await SendSubcommandWithAckAsync(0x30, [0x01], ct, sessionId, timeoutMs: 150);

                if (_receivedStandardReport && (modeAck is not null || ledAck is not null))
                    break;

                await Task.Delay(isBluetooth ? 120 : 60, ct);
                if (_receivedStandardReport)
                {
                    await SendSubcommandWithAckAsync(0x30, [0x01], ct, sessionId, timeoutMs: 120);
                    break;
                }
            }

            if (ct.IsCancellationRequested || !IsSessionActive(sessionId))
                return;

            // Explicitly power down 6-axis IMU (gyro/accel) to save controller battery (JoyDesk uses sticks only)
            await SendSubcommandWithAckAsync(0x40, [0x00], ct, sessionId, timeoutMs: 110);

            // 0x48 [0x01/0x00]: Enable or power down HD rumble amp based on user preference
            await SendSubcommandWithAckAsync(0x48, [enableRumbleHw ? (byte)0x01 : (byte)0x00], ct, sessionId, timeoutMs: 110);

            // Read user SPI stick calibration first (0x8010, 22 bytes: magic 0xB2 0xA1 + 9B L + magic + 9B R),
            // then fall back to factory SPI calibration (0x603D, 18 bytes) for any stick without user calibration.
            var userSpiReply = await SendSubcommandWithAckAsync(0x10, [0x10, 0x80, 0x00, 0x00, 0x16], ct, sessionId, timeoutMs: 120);
            var (hasUserL, hasUserR) = TryApplySpiUserCalibration(userSpiReply);

            if (!hasUserL || !hasUserR)
            {
                var factorySpiReply = await SendSubcommandWithAckAsync(0x10, [0x3D, 0x60, 0x00, 0x00, 0x12], ct, sessionId, timeoutMs: 120);
                TryApplySpiFactoryCalibration(factorySpiReply, applyLeft: !hasUserL, applyRight: !hasUserR);
            }

            // Read factory shell/button/grip RGB colors from SPI 0x6050 (12 bytes) for edition auto-detection
            var colorReply = await SendSubcommandWithAckAsync(0x10, [0x50, 0x60, 0x00, 0x00, 0x0C], ct, sessionId, timeoutMs: 110);
            if (colorReply is { Length: >= 32 } && colorReply[15] == 0x50 && colorReply[16] == 0x60)
            {
                byte[] colors = new byte[12];
                Buffer.BlockCopy(colorReply, 20, colors, 0, 12);
                HardwareColorBytes = colors;
            }
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    private (bool LeftApplied, bool RightApplied) TryApplySpiUserCalibration(byte[]? reply)
    {
        if (reply is null || reply.Length < 42) return (false, false);
        if (reply[15] != 0x10 || reply[16] != 0x80) return (false, false);

        bool leftOk = false;
        bool rightOk = false;
        if (reply[20] == 0xB2 && reply[21] == 0xA1 &&
            SwitchProPacketParser.TryParseSpiStick9Bytes(reply.AsSpan(22, 9), isLeft: true, out int lcx, out int lcy, out int lxMax, out int lxMin, out int lyMax, out int lyMin))
        {
            leftOk = _calibrator.ApplyLeftSpiCalibration(lcx, lcy, lxMax, lxMin, lyMax, lyMin);
        }
        if (reply[31] == 0xB2 && reply[32] == 0xA1 &&
            SwitchProPacketParser.TryParseSpiStick9Bytes(reply.AsSpan(33, 9), isLeft: false, out int rcx, out int rcy, out int rxMax, out int rxMin, out int ryMax, out int ryMin))
        {
            rightOk = _calibrator.ApplyRightSpiCalibration(rcx, rcy, rxMax, rxMin, ryMax, ryMin);
        }
        return (leftOk, rightOk);
    }

    private void TryApplySpiFactoryCalibration(byte[]? reply, bool applyLeft = true, bool applyRight = true)
    {
        // 0x21 SPI reply payload: reply[15..19] = address+len echo (0x3D 0x60 0x00 0x00 0x12), reply[20..37] = 18 bytes of L+R factory stick data
        if (reply is null || reply.Length < 38) return;
        if (reply[15] != 0x3D || reply[16] != 0x60) return;

        if (applyLeft && SwitchProPacketParser.TryParseSpiStick9Bytes(reply.AsSpan(20, 9), isLeft: true, out int lcx, out int lcy, out int lxMax, out int lxMin, out int lyMax, out int lyMin))
            _calibrator.ApplyLeftSpiCalibration(lcx, lcy, lxMax, lxMin, lyMax, lyMin);

        if (applyRight && SwitchProPacketParser.TryParseSpiStick9Bytes(reply.AsSpan(29, 9), isLeft: false, out int rcx, out int rcy, out int rxMax, out int rxMin, out int ryMax, out int ryMin))
            _calibrator.ApplyRightSpiCalibration(rcx, rcy, rxMax, rxMin, ryMax, ryMin);
    }

    private async Task<byte[]?> SendSubcommandWithAckAsync(byte subcommand, byte[] args, CancellationToken ct, long sessionId, int timeoutMs = 150)
    {
        bool acquired = false;
        try
        {
            await _ackSem.WaitAsync(ct);
            acquired = true;
            if (!IsSessionActive(sessionId)) return null;

            var tcs = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_ackLock)
            {
                _waitingAckSubcmd = subcommand;
                _ackTcs = tcs;
            }

            try
            {
                await SendSubcommandAsync(subcommand, args, ct, sessionId);
                using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                waitCts.CancelAfter(timeoutMs);
                var completed = await Task.WhenAny(tcs.Task, Task.Delay(Timeout.Infinite, waitCts.Token));
                if (completed == tcs.Task)
                    return await tcs.Task;
                return null;
            }
            finally
            {
                lock (_ackLock)
                {
                    if (ReferenceEquals(_ackTcs, tcs))
                    {
                        _ackTcs = null;
                        _waitingAckSubcmd = 0;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (ObjectDisposedException)
        {
            return null;
        }
        finally
        {
            if (acquired)
            {
                try { _ackSem.Release(); } catch (ObjectDisposedException) { }
            }
        }
    }

    public void SetRumbleHardwareEnabled(bool enabled)
    {
        if (_rumbleHwEnabled == enabled) return;
        _rumbleHwEnabled = enabled;
        long sessionId;
        CancellationToken ct;
        lock (_stateLock)
        {
            if (_disposed || !_readLoopAlive || _readCts is null || _handle is not { IsInvalid: false, IsClosed: false })
                return;
            sessionId = _sessionId;
            try { ct = _readCts.Token; }
            catch (ObjectDisposedException) { return; }
        }
        _ = Task.Run(() => SendSubcommandAsync(0x48, [enabled ? (byte)0x01 : (byte)0x00], ct, sessionId), ct);
    }

    /// <summary>
    /// Enters event-driven 0x3F report mode on idle Bluetooth Switch Pro (60Hz -> 0Hz TX radio power saving).
    /// Automatically exits back to 0x30 on the very first button press or stick movement.
    /// </summary>
    public void EnterLowPowerMode()
    {
        long now = Environment.TickCount64;
        if (now < Interlocked.Read(ref _nextLowPowerAttemptTickMs))
            return;

        long sessionId;
        CancellationToken ct;
        lock (_stateLock)
        {
            if (_disposed || !_readLoopAlive || !IsBluetooth ||
                !_receivedStandardReport || _isLowPowerMode || _readCts is null)
                return;
            _isLowPowerMode = true;
            sessionId = _sessionId;
            try { ct = _readCts.Token; }
            catch (ObjectDisposedException) { _isLowPowerMode = false; return; }
        }
        _ = Task.Run(async () =>
        {
            try
            {
                var ack = await SendSubcommandWithAckAsync(0x03, [0x3F], ct, sessionId, timeoutMs: 150);
                if (ack is null)
                {
                    // Back off 15s so controllers that ignore 0x3F ACKs are never spammed every loop tick.
                    Interlocked.Exchange(ref _nextLowPowerAttemptTickMs, Environment.TickCount64 + 15_000);
                    lock (_stateLock) { _isLowPowerMode = false; }
                }
            }
            catch
            {
                Interlocked.Exchange(ref _nextLowPowerAttemptTickMs, Environment.TickCount64 + 15_000);
                lock (_stateLock) { _isLowPowerMode = false; }
            }
        }, ct);
    }

    public void ExitLowPowerMode()
    {
        Interlocked.Exchange(ref _nextLowPowerAttemptTickMs, 0);
        long sessionId;
        CancellationToken ct;
        lock (_stateLock)
        {
            if (!_isLowPowerMode) return;
            _isLowPowerMode = false;
            Interlocked.Exchange(ref _lastPacketTickMs, Environment.TickCount64);
            if (_disposed || !_readLoopAlive || _readCts is null) return;
            sessionId = _sessionId;
            try { ct = _readCts.Token; }
            catch (ObjectDisposedException) { return; }
        }
        _ = Task.Run(async () =>
        {
            try
            {
                // Retry up to 3 times until 0x21 ACK confirms return to 60Hz 0x30 stream (prevents false drop if 1 BT packet is lost)
                for (int i = 0; i < 3 && !ct.IsCancellationRequested && IsSessionActive(sessionId); i++)
                {
                    var ack = await SendSubcommandWithAckAsync(0x03, [0x30], ct, sessionId, timeoutMs: 150);
                    if (ack is not null) break;
                }
                await SendSubcommandAsync(0x30, [0x01], ct, sessionId);
            }
            catch { }
        }, ct);
    }

    /// <summary>
    /// Gracefully puts a Bluetooth controller into low-power sleep (HCI disconnect 0x06 [0x00]),
    /// matching Nintendo Switch console auto-sleep. Never touches USB wired controllers.
    /// </summary>
    public bool PutBluetoothToSleep()
    {
        long sessionId;
        CancellationToken ct;
        lock (_stateLock)
        {
            if (_disposed || !_readLoopAlive || !IsBluetooth || _readCts is null)
                return false;
            sessionId = _sessionId;
            try { ct = _readCts.Token; }
            catch (ObjectDisposedException) { return false; }
        }

        try
        {
            SendSubcommandAsync(0x06, [0x00], ct, sessionId).Wait(120);
            Thread.Sleep(25);
        }
        catch { }

        Disconnect();
        return true;
    }

    private bool IsSessionActive(long sessionId)
    {
        lock (_stateLock)
            return !_disposed && _readLoopAlive && _sessionId == sessionId && _handle is { IsInvalid: false, IsClosed: false };
    }

    public void SendRumblePulse(bool doublePulse)
    {
        long sessionId;
        CancellationToken ct;
        lock (_stateLock)
        {
            if (_disposed || !_readLoopAlive || _readCts is null || _handle is not { IsInvalid: false, IsClosed: false })
                return;
            sessionId = _sessionId;
            try { ct = _readCts.Token; }
            catch (ObjectDisposedException) { return; }
        }

        _ = Task.Run(async () =>
        {
            bool temporarilyEnabledRumble = false;
            try
            {
                if (!_rumbleHwEnabled)
                {
                    temporarilyEnabledRumble = true;
                    await SendSubcommandAsync(0x48, [0x01], ct, sessionId);
                }
                await SendRumblePacketAsync(active: true, ct, sessionId);
                await Task.Delay(60, ct);
                await SendRumblePacketAsync(active: false, ct, sessionId);

                if (doublePulse)
                {
                    await Task.Delay(55, ct);
                    await SendRumblePacketAsync(active: true, ct, sessionId);
                    await Task.Delay(60, ct);
                    await SendRumblePacketAsync(active: false, ct, sessionId);
                }
            }
            catch { }
            finally
            {
                if (temporarilyEnabledRumble && !_rumbleHwEnabled && IsSessionActive(sessionId))
                {
                    try { await SendSubcommandAsync(0x48, [0x00], ct, sessionId); } catch { }
                }
            }
        }, ct);
    }

    private Task SendRumblePacketAsync(bool active, CancellationToken ct, long sessionId)
    {
        byte[] buf = new byte[Math.Max(49, _outputReportLength)];
        buf[0] = 0x10;
        buf[1] = (byte)(Interlocked.Increment(ref _packetCounter) & 0x0F);
        if (active)
        {
            buf[2] = 0x28; buf[3] = 0x88; buf[4] = 0x60; buf[5] = 0x61;
            buf[6] = 0x28; buf[7] = 0x88; buf[8] = 0x60; buf[9] = 0x61;
        }
        else
        {
            buf[2] = 0x00; buf[3] = 0x01; buf[4] = 0x40; buf[5] = 0x40;
            buf[6] = 0x00; buf[7] = 0x01; buf[8] = 0x40; buf[9] = 0x40;
        }
        return WriteRawAsync(buf, ct, sessionId);
    }

    private Task SendSubcommandAsync(byte subcommand, byte[] args, CancellationToken ct, long sessionId)
    {
        byte counter = (byte)(Interlocked.Increment(ref _packetCounter) & 0x0F);
        byte[] buf = SwitchProPacketParser.BuildSubcommandPacket(counter, subcommand, args, _outputReportLength);
        return WriteRawAsync(buf, ct, sessionId);
    }

    private async Task WriteRawAsync(byte[] data, CancellationToken ct, long sessionId)
    {
        if (_disposed || !IsSessionActive(sessionId)) return;

        // Always pad to exact HIDP_CAPS.OutputReportByteLength (including 2-byte USB 0x80 commands;
        // Windows hidusb.sys strictly rejects output buffers shorter than OutputReportByteLength).
        byte[] payload = SwitchProPacketParser.PadOutputReport(data, _outputReportLength);

        bool entered = false;
        try
        {
            await _writeSem.WaitAsync(ct);
            entered = true;

            FileStream? stream;
            SafeFileHandle? handle;
            lock (_stateLock)
            {
                if (_disposed || _sessionId != sessionId || !_readLoopAlive) return;
                stream = _stream;
                handle = _handle;
            }

            if (stream is null || handle is null || handle.IsInvalid || handle.IsClosed) return;

            if (!_preferSetOutputReport)
            {
                try
                {
                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeoutCts.CancelAfter(200);
                    await stream.WriteAsync(payload.AsMemory(0, payload.Length), timeoutCts.Token);
                    return;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch
                {
                    // Fallback for Windows Bluetooth HID drivers that prefer HidD_SetOutputReport
                }
            }

            try
            {
                if (!handle.IsInvalid && !handle.IsClosed &&
                    NativeMethods.HidD_SetOutputReport(handle, payload, (uint)payload.Length) &&
                    IsBluetooth)
                {
                    // Only latch SetOutputReport on Bluetooth; USB Switch Pro requires Interrupt OUT (WriteFile).
                    _preferSetOutputReport = true;
                }
            }
            catch { }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        finally
        {
            if (entered)
            {
                try { _writeSem.Release(); }
                catch (ObjectDisposedException) { }
            }
        }
    }

    private async Task ReadLoopAsync(long sessionId, FileStream stream, SwitchDeviceKind kind, int inputLen, CancellationToken ct)
    {
        byte[] buffer = new byte[Math.Max(64, inputLen)];
        var sw = Stopwatch.StartNew();
        long lastMs = 0;
        bool prevHadButtons = false;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct);
                if (read <= 0) break;

                if (!IsSessionActive(sessionId)) break;

                if (buffer[0] is 0x30 or 0x21 or 0x3F)
                {
                    Interlocked.Exchange(ref _lastPacketTickMs, Environment.TickCount64);

                    long now = sw.ElapsedMilliseconds;
                    if (lastMs > 0)
                    {
                        double delta = Math.Clamp(now - lastMs, 1.0, 200.0);
                        PacketIntervalMs = PacketIntervalMs <= 0 ? delta : PacketIntervalMs * 0.85 + delta * 0.15;
                    }
                    lastMs = now;
                }

                if (buffer[0] is 0x30 or 0x21)
                    _receivedStandardReport = true;

                // Signal ACK-driven handshake immediately on matching 0x21 subcommand reply
                if (buffer[0] == 0x21 && read >= 15 && (buffer[13] & 0x80) != 0)
                {
                    TaskCompletionSource<byte[]?>? matchedTcs = null;
                    lock (_ackLock)
                    {
                        if (_ackTcs is not null && buffer[14] == _waitingAckSubcmd)
                        {
                            matchedTcs = _ackTcs;
                            _ackTcs = null;
                            _waitingAckSubcmd = 0;
                        }
                    }
                    if (matchedTcs is not null)
                    {
                        byte[] copy = new byte[read];
                        Buffer.BlockCopy(buffer, 0, copy, 0, read);
                        matchedTcs.TrySetResult(copy);
                    }
                }

                var parsed = SwitchProPacketParser.Parse(buffer.AsSpan(0, read), _calibrator, kind);
                if (parsed is not null)
                {
                    LatestState = parsed;
                    bool hasButtons = parsed.Buttons.Count > 0;
                    bool hasStick = Math.Abs(parsed.LeftX) > 0.06 || Math.Abs(parsed.LeftY) > 0.06
                        || Math.Abs(parsed.RightX) > 0.06 || Math.Abs(parsed.RightY) > 0.06;
                    bool hasActivity = hasButtons || prevHadButtons || hasStick;
                    prevHadButtons = hasButtons;

                    // Instant seamless wake from 0x3F low-power mode on first input
                    if (_isLowPowerMode && (hasButtons || Math.Abs(parsed.LeftX) > 0.14 || Math.Abs(parsed.LeftY) > 0.14 || Math.Abs(parsed.RightX) > 0.14 || Math.Abs(parsed.RightY) > 0.14))
                    {
                        ExitLowPowerMode();
                    }

                    PacketReceived?.Invoke(hasActivity);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch { }
        finally
        {
            bool unexpectedDrop = !ct.IsCancellationRequested;
            if (unexpectedDrop)
            {
                if (DisconnectIfSession(sessionId))
                    Disconnected?.Invoke();
            }
            else
            {
                lock (_stateLock)
                {
                    if (_sessionId == sessionId)
                    {
                        _readLoopAlive = false;
                        LatestState = new(0, 0, 0, 0, [], 0);
                    }
                }
            }
        }
    }

    private bool DisconnectIfSession(long expectedSessionId)
    {
        CancellationTokenSource? cts;
        FileStream? stream;
        SafeFileHandle? handle;

        lock (_stateLock)
        {
            if (_sessionId != expectedSessionId) return false;
            _sessionId++;
            _readLoopAlive = false;
            cts = _readCts; _readCts = null;
            stream = _stream; _stream = null;
            handle = _handle; _handle = null;
            ResetMetadataUnlocked();
        }

        DisposeConnectionResources(cts, stream, handle);
        return true;
    }

    public void Disconnect()
    {
        CancellationTokenSource? cts;
        FileStream? stream;
        SafeFileHandle? handle;

        lock (_stateLock)
        {
            _sessionId++;
            _readLoopAlive = false;
            cts = _readCts; _readCts = null;
            stream = _stream; _stream = null;
            handle = _handle; _handle = null;
            ResetMetadataUnlocked();
        }

        DisposeConnectionResources(cts, stream, handle);
    }

    private void ResetMetadataUnlocked()
    {
        Kind = SwitchDeviceKind.Unknown;
        IsBluetooth = false;
        BluetoothMac = "";
        DevicePath = "";
        PacketIntervalMs = 0;
        ConnectionType = "未连接";
        _receivedStandardReport = false;
        _preferSetOutputReport = false;
        _isLowPowerMode = false;
        HardwareColorBytes = null;
        Interlocked.Exchange(ref _lastPacketTickMs, 0);
        LatestState = new(0, 0, 0, 0, [], 0);
        lock (_ackLock)
        {
            _ackTcs?.TrySetResult(null);
            _ackTcs = null;
            _waitingAckSubcmd = 0;
        }
    }

    private static void DisposeConnectionResources(CancellationTokenSource? cts, FileStream? stream, SafeFileHandle? handle)
    {
        try { cts?.Cancel(); } catch { }
        try { stream?.Dispose(); } catch { }
        try { handle?.Dispose(); } catch { }
        try { cts?.Dispose(); } catch { }
    }

    public void Dispose()
    {
        _disposed = true;
        Disconnect();
        try { _writeSem.Dispose(); } catch { }
        try { _ackSem.Dispose(); } catch { }
    }
}

/// <summary>
/// Manages Switch Pro, Dual Joy-Con (L+R merged), and Single Joy-Con (L or R pure-cursor mode).
/// </summary>
public sealed class SwitchControllerHub : IDisposable
{
    private readonly SwitchProController _pro = new();
    private readonly SwitchProController _joyL = new();
    private readonly SwitchProController _joyR = new();
    private readonly Dictionary<string, long> _stalePathCooldown = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _sleepSuppressedUntil = new(StringComparer.OrdinalIgnoreCase);

    public event Action<bool>? PacketReceived;

    public SwitchControllerHub()
    {
        _pro.PacketReceived += active => PacketReceived?.Invoke(active);
        _joyL.PacketReceived += active => PacketReceived?.Invoke(active);
        _joyR.PacketReceived += active => PacketReceived?.Invoke(active);
    }

    public ControllerMode Mode
    {
        get
        {
            if (_pro.IsConnected) return ControllerMode.SwitchPro;
            if (_joyL.IsConnected && _joyR.IsConnected) return ControllerMode.DualJoyCon;
            if (_joyL.IsConnected) return ControllerMode.SingleJoyConL;
            if (_joyR.IsConnected) return ControllerMode.SingleJoyConR;
            return ControllerMode.None;
        }
    }

    public bool IsConnected => Mode != ControllerMode.None;

    public bool IsBluetooth => Mode switch
    {
        ControllerMode.SwitchPro => _pro.IsBluetooth,
        ControllerMode.DualJoyCon => _joyL.IsBluetooth || _joyR.IsBluetooth,
        ControllerMode.SingleJoyConL => _joyL.IsBluetooth,
        ControllerMode.SingleJoyConR => _joyR.IsBluetooth,
        _ => false
    };

    public string BluetoothMac => Mode switch
    {
        ControllerMode.SwitchPro => _pro.BluetoothMac,
        ControllerMode.DualJoyCon => !string.IsNullOrEmpty(_joyL.BluetoothMac) ? _joyL.BluetoothMac : _joyR.BluetoothMac,
        ControllerMode.SingleJoyConL => _joyL.BluetoothMac,
        ControllerMode.SingleJoyConR => _joyR.BluetoothMac,
        _ => ""
    };

    public double PacketIntervalMs => Mode switch
    {
        ControllerMode.SwitchPro => _pro.PacketIntervalMs,
        ControllerMode.DualJoyCon => Math.Max(_joyL.PacketIntervalMs, _joyR.PacketIntervalMs),
        ControllerMode.SingleJoyConL => _joyL.PacketIntervalMs,
        ControllerMode.SingleJoyConR => _joyR.PacketIntervalMs,
        _ => 0
    };

    public string DetectedSkinId => Mode switch
    {
        ControllerMode.SwitchPro => Models.ControllerSkinCatalog.MatchEditionFromSpiColors(_pro.HardwareColorBytes, Mode),
        ControllerMode.DualJoyCon => Models.ControllerSkinCatalog.MatchEditionFromSpiColors(_joyL.HardwareColorBytes ?? _joyR.HardwareColorBytes, Mode),
        ControllerMode.SingleJoyConL => Models.ControllerSkinCatalog.MatchEditionFromSpiColors(_joyL.HardwareColorBytes, Mode),
        ControllerMode.SingleJoyConR => Models.ControllerSkinCatalog.MatchEditionFromSpiColors(_joyR.HardwareColorBytes, Mode),
        _ => Models.ControllerSkinCatalog.StandardSkinId
    };

    public string ConnectionLabel => Mode switch
    {
        ControllerMode.SwitchPro => $"Switch Pro ({_pro.ConnectionType})",
        ControllerMode.DualJoyCon => "双持 Joy-Con (蓝牙合流)",
        ControllerMode.SingleJoyConL => "单只 Joy-Con (L) · 纯光标模式",
        ControllerMode.SingleJoyConR => "单只 Joy-Con (R) · 纯光标模式",
        _ => "未连接"
    };

    public ProControllerState GetMergedState() => Mode switch
    {
        ControllerMode.SwitchPro => _pro.LatestState,
        ControllerMode.DualJoyCon => SwitchProPacketParser.MergeDualJoyCon(_joyL.LatestState, _joyR.LatestState),
        ControllerMode.SingleJoyConL => _joyL.LatestState,
        ControllerMode.SingleJoyConR => _joyR.LatestState,
        _ => new(0, 0, 0, 0, [], 0)
    };

    public void ClearCooldowns()
    {
        _stalePathCooldown.Clear();
        _sleepSuppressedUntil.Clear();
    }

    public bool PollAndConnect(bool enableRumbleHw, out bool hadConnectFailure)
    {
        var devices = SwitchProController.FindAllSwitchDevices();
        bool newlyConnected = false;
        hadConnectFailure = false;
        long now = Environment.TickCount64;

        // Periodically purge expired cooldown entries
        if (_stalePathCooldown.Count > 0)
        {
            var expired = _stalePathCooldown.Where(kv => kv.Value <= now).Select(kv => kv.Key).ToList();
            foreach (var key in expired) _stalePathCooldown.Remove(key);
        }

        // Clear sleep-suppression as soon as a sleeping path actually disappears from SetupDi (or expires)
        if (_sleepSuppressedUntil.Count > 0)
        {
            var presentPaths = new HashSet<string>(devices.Select(d => d.Path), StringComparer.OrdinalIgnoreCase);
            var toClear = _sleepSuppressedUntil
                .Where(kv => kv.Value <= now || !presentPaths.Contains(kv.Key))
                .Select(kv => kv.Key)
                .ToList();
            foreach (var key in toClear) _sleepSuppressedUntil.Remove(key);
        }

        var proDevs = devices.Where(d => d.Kind == SwitchDeviceKind.SwitchPro).ToList();
        if (proDevs.Count > 0)
        {
            if (PollSingleController(_pro, proDevs, SwitchDeviceKind.SwitchPro, now, enableRumbleHw, out bool failedPro))
            {
                _joyL.Disconnect();
                _joyR.Disconnect();
                newlyConnected = true;
            }
            hadConnectFailure |= failedPro;
            if (_pro.IsConnected)
                return newlyConnected;
        }
        else if (_pro.IsConnected)
        {
            _pro.Disconnect();
        }

        // No Switch Pro connected -> check Joy-Con (L) & Joy-Con (R) with identical stale/path checks
        var leftDevs = devices.Where(d => d.Kind == SwitchDeviceKind.JoyConL).ToList();
        if (PollSingleController(_joyL, leftDevs, SwitchDeviceKind.JoyConL, now, enableRumbleHw, out bool failedL))
            newlyConnected = true;
        hadConnectFailure |= failedL;

        var rightDevs = devices.Where(d => d.Kind == SwitchDeviceKind.JoyConR).ToList();
        if (PollSingleController(_joyR, rightDevs, SwitchDeviceKind.JoyConR, now, enableRumbleHw, out bool failedR))
            newlyConnected = true;
        hadConnectFailure |= failedR;

        return newlyConnected;
    }

    private bool PollSingleController(
        SwitchProController ctrl,
        List<(string Path, SwitchDeviceKind Kind, bool IsBluetooth)> candidates,
        SwitchDeviceKind kind,
        long now,
        bool enableRumbleHw,
        out bool failedToOpen)
    {
        failedToOpen = false;
        if (candidates.Count == 0)
        {
            if (ctrl.IsConnected) ctrl.Disconnect();
            return false;
        }

        if (ctrl.IsConnected)
        {
            bool stillPresent = candidates.Any(d => d.Path.Equals(ctrl.DevicePath, StringComparison.OrdinalIgnoreCase));
            bool hasAlternate = candidates.Any(d => !d.Path.Equals(ctrl.DevicePath, StringComparison.OrdinalIgnoreCase));
            // Only apply silent-drop timeout when in continuous 0x30 stream mode (never false-kill 0x3F controllers or our own low-power mode)
            bool bluetoothDropped = ctrl.IsBluetooth && ctrl.HasReceivedStandardReport && !ctrl.IsLowPowerMode && ctrl.IsStaleOrSilent(2200);
            bool usbStuckUninit = !ctrl.IsBluetooth && !ctrl.HasReceivedPacket && ctrl.IsStaleOrSilent(3000);
            bool alternateSilent = hasAlternate && !ctrl.IsLowPowerMode && ctrl.IsStaleOrSilent(ctrl.IsBluetooth ? 900 : 1800);

            if (!stillPresent || bluetoothDropped || usbStuckUninit || alternateSilent)
            {
                if (!string.IsNullOrEmpty(ctrl.DevicePath))
                    _stalePathCooldown[ctrl.DevicePath] = now + 5000;
                ctrl.Disconnect();
            }
        }

        if (!ctrl.IsConnected)
        {
            var ordered = candidates
                .Where(d => !(_sleepSuppressedUntil.TryGetValue(d.Path, out long blockUntil) && blockUntil > now))
                .OrderBy(d => _stalePathCooldown.TryGetValue(d.Path, out long until) && until > now ? 1 : 0)
                .ThenByDescending(d => d.IsBluetooth)
                .ToList();

            foreach (var dev in ordered)
            {
                if (ctrl.TryConnect(dev.Path, kind, dev.IsBluetooth, enableRumbleHw))
                    return true;
                failedToOpen = true;
            }
        }

        return false;
    }

    public void SetLowPowerMode(bool enable)
    {
        if (_pro.IsConnected && _pro.IsBluetooth)
        {
            if (enable) _pro.EnterLowPowerMode();
            else _pro.ExitLowPowerMode();
        }
        if (_joyL.IsConnected && _joyL.IsBluetooth)
        {
            if (enable) _joyL.EnterLowPowerMode();
            else _joyL.ExitLowPowerMode();
        }
        if (_joyR.IsConnected && _joyR.IsBluetooth)
        {
            if (enable) _joyR.EnterLowPowerMode();
            else _joyR.ExitLowPowerMode();
        }
    }

    public void SetRumbleHardwareEnabled(bool enabled)
    {
        if (_pro.IsConnected) _pro.SetRumbleHardwareEnabled(enabled);
        if (_joyL.IsConnected) _joyL.SetRumbleHardwareEnabled(enabled);
        if (_joyR.IsConnected) _joyR.SetRumbleHardwareEnabled(enabled);
    }

    public bool PutBluetoothControllersToSleep()
    {
        bool slept = false;
        long suppressUntil = Environment.TickCount64 + 6000;
        if (_pro.IsConnected && _pro.IsBluetooth)
        {
            if (!string.IsNullOrEmpty(_pro.DevicePath)) _sleepSuppressedUntil[_pro.DevicePath] = suppressUntil;
            slept |= _pro.PutBluetoothToSleep();
        }
        if (_joyL.IsConnected && _joyL.IsBluetooth)
        {
            if (!string.IsNullOrEmpty(_joyL.DevicePath)) _sleepSuppressedUntil[_joyL.DevicePath] = suppressUntil;
            slept |= _joyL.PutBluetoothToSleep();
        }
        if (_joyR.IsConnected && _joyR.IsBluetooth)
        {
            if (!string.IsNullOrEmpty(_joyR.DevicePath)) _sleepSuppressedUntil[_joyR.DevicePath] = suppressUntil;
            slept |= _joyR.PutBluetoothToSleep();
        }
        return slept;
    }

    public void SendRumblePulse(bool doublePulse)
    {
        if (_pro.IsConnected) _pro.SendRumblePulse(doublePulse);
        if (_joyL.IsConnected) _joyL.SendRumblePulse(doublePulse);
        if (_joyR.IsConnected) _joyR.SendRumblePulse(doublePulse);
    }

    public void RecalibrateSticks()
    {
        _pro.RecalibrateSticks();
        _joyL.RecalibrateSticks();
        _joyR.RecalibrateSticks();
    }

    public void DisconnectAll()
    {
        _pro.Disconnect();
        _joyL.Disconnect();
        _joyR.Disconnect();
    }

    public void Dispose()
    {
        _pro.Dispose();
        _joyL.Dispose();
        _joyR.Dispose();
    }
}
