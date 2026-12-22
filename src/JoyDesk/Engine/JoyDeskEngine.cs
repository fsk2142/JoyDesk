using System.Collections.Concurrent;
using System.Diagnostics;
using JoyDesk.Models;

namespace JoyDesk.Core;

public sealed record EngineSnapshot(
    bool IsConnected,
    string ConnectionType,
    bool IsTakeoverEnabled,
    bool IsPausedForGame,
    string GamePauseReason,
    double LeftX,
    double LeftY,
    double RightX,
    double RightY,
    string PressedButtonsText,
    byte LastReportId,
    int BatteryPercent = -1,
    bool IsCharging = false,
    ControllerMode Mode = ControllerMode.None,
    string EffectivePreset = "",
    bool IsBluetooth = false,
    string BluetoothMac = "",
    double PacketIntervalMs = 0,
    string DetectedSkinId = "Standard");

public sealed record OsdNotification(string Title, string Subtitle, string AccentKind);

public sealed class JoyDeskEngine : IDisposable
{
    private const long ModifierHoldThresholdMs = 180;

    private readonly SwitchControllerHub _hub = new();
    private readonly ConcurrentQueue<Action> _commands = new();
    private readonly AutoResetEvent _wakeEvent = new(false);
    private CancellationTokenSource? _cts;
    private Thread? _loopThread;
    private volatile bool _disposed;

    private volatile AppConfig _config;
    private volatile bool _takeoverEnabled;
    private bool _pausedForGame;
    private volatile bool _selfCheckMode;
    private volatile bool _configCaptureMode;
    private bool _waitAllButtonsReleased;
    private volatile bool _uiVisible;
    private string _gamePauseReason = "";
    private volatile string _effectivePreset;
    private volatile Dictionary<string, string> _activeMappings;
    private volatile List<(string Id, ComboShortcutRule Rule, string[] Keys)> _activeCombos;
    private volatile Dictionary<string, MacroDefinition> _activeMacros;
    private readonly object _macroLock = new();
    private CancellationTokenSource? _macroCts;
    private ControllerMode _lastMode = ControllerMode.None;
    private EngineSnapshot? _latestSnapshot;

    private readonly HashSet<string> _prevButtons = new();
    private readonly HashSet<string> _suppressedButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _takeoverSuppressedButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _firedCombos = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _consumedComboKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _pendingModifierSinceMs = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _activeModifierKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _keyRepeatNextMs = new();
    private readonly Dictionary<string, long> _stickRepeatNextMs = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<ushort> _heldStickVks = new();
    private readonly List<string> _scratchRemove = new(8);
    private bool _leftMouseHeld, _rightMouseHeld, _middleMouseHeld;
    private double _leftAccumX, _leftAccumY, _rightAccumX, _rightAccumY;
    private double _leftScrollX, _leftScrollY, _rightScrollX, _rightScrollY;
    private long _suppressLeftStickUntilMs;
    private long _suppressRightStickUntilMs;
    private double _cachedDpiScale = 1.0;
    private long _lastDpiQueryMs = -10_000;
    private long _lastToggleMs = -1000;
    private long _lastInputActivityMs;
    private long _lastUserInteractionMs;
    private bool _resetIdleTimer;
    private volatile bool _deviceScanRequested;
    private volatile bool _deviceMonitorActive;
    private int _quickRetryRemaining;
    private long _nextQuickRetryMs;

    private bool _leftDragLocked;

    // Optional zero-overhead test sinks so unit tests can verify input logic without OS SendInput side effects.
    internal Action<string>? KeyComboSink;
    internal Action<ushort>? KeyDownSink;
    internal Action<ushort>? KeyUpSink;
    internal Action<uint>? MouseButtonSink;
    internal Action? DoubleClickSink;
    internal Action<string>? MouseComboSink;
    internal Action<int, bool>? MouseWheelSink;
    internal Action<int, int>? MoveMouseSink;
    internal Action<string>? ExtraMouseActionSink;
    internal Action<string>? SystemActionSink;
    internal bool RunMacrosSynchronouslyForTest;

    private static readonly HashSet<string> RepeatableKeySpecs = new(StringComparer.OrdinalIgnoreCase)
    {
        "Up", "Down", "Left", "Right",
        "PageUp", "PageDown", "PgUp", "PgDn",
        "VolumeUp", "VolumeDown",
        "Backspace", "Back", "Delete", "Del", "Tab"
    };

    public AppConfig Config => _config;
    public bool IsTakeoverEnabled => _takeoverEnabled;
    public bool IsSelfCheckMode => _selfCheckMode;
    public bool IsConfigCaptureMode => _configCaptureMode;
    public string EffectivePreset => _effectivePreset;
    public EngineSnapshot? LatestSnapshot => _latestSnapshot;

    public event Action<EngineSnapshot>? SnapshotUpdated;
    public event Action<OsdNotification>? NotificationRaised;
    public event Action<string>? PresetCycled;
    public event Action<string, string>? DiagnosticEvent;

    public JoyDeskEngine(AppConfig config)
    {
        _config = config;
        _takeoverEnabled = config.TakeoverEnabledOnStart;
        _effectivePreset = config.ActivePreset;
        _activeMappings = new Dictionary<string, string>(config.ButtonMappings, StringComparer.OrdinalIgnoreCase);
        _activeCombos = BuildComboList(config.ComboShortcuts);
        _activeMacros = BuildMacroMap(config.CustomMacros);
        InputInjector.InputBlockedByUipi += OnInputBlockedByUipi;
        _hub.PacketReceived += hasActivity =>
        {
            if (_disposed) return;
            if (hasActivity || _uiVisible || _selfCheckMode || _configCaptureMode)
                try { _wakeEvent.Set(); } catch (ObjectDisposedException) { }
        };
    }

    private void OnInputBlockedByUipi()
    {
        if (_disposed) return;
        RaiseDiagnostic("WARN", "[UIPI] 前台为管理员权限窗口，Windows 安全隔离已拦截模拟输入");
        RaiseNotification(new OsdNotification(
            "当前窗口受管理员权限隔离",
            "Windows UIPI 拦截了模拟输入，切回普通窗口即可恢复",
            "amber"));
    }

    private readonly object _diagHistoryLock = new();
    private readonly Queue<(DateTime Time, string Level, string Message)> _diagHistory = new();
    private const int MaxDiagHistory = 200;

    public IReadOnlyList<(DateTime Time, string Level, string Message)> GetDiagnosticHistory()
    {
        lock (_diagHistoryLock) return _diagHistory.ToList();
    }

    private void RaiseDiagnostic(string level, string message)
    {
        lock (_diagHistoryLock)
        {
            _diagHistory.Enqueue((DateTime.Now, level, message));
            while (_diagHistory.Count > MaxDiagHistory) _diagHistory.Dequeue();
        }
        try { DiagnosticEvent?.Invoke(level, message); } catch { }
    }

    public void SetDeviceMonitorActive(bool active) => _deviceMonitorActive = active;

    public void RequestDeviceScan(bool clearCooldowns = false)
    {
        EnqueueOrRun(() =>
        {
            if (clearCooldowns) _hub.ClearCooldowns();
            _deviceScanRequested = true;
            _quickRetryRemaining = 2;
        });
    }

    public void HandleSystemSuspend()
    {
        EnqueueOrRun(() =>
        {
            ReleaseHeldMouseButtons();
            _keyRepeatNextMs.Clear();
            _pendingModifierSinceMs.Clear();
            _hub.DisconnectAll();
            _lastMode = ControllerMode.None;
        });
    }

    public void HandleSystemResume()
    {
        RequestDeviceScan(clearCooldowns: true);
    }

    public void SetUiVisible(bool visible)
    {
        _uiVisible = visible;
        if (visible && !_disposed)
            try { _wakeEvent.Set(); } catch (ObjectDisposedException) { }
    }

    private void EnqueueOrRun(Action action)
    {
        if (_loopThread is { IsAlive: true } && Thread.CurrentThread != _loopThread)
        {
            _commands.Enqueue(action);
            if (!_disposed)
                try { _wakeEvent.Set(); } catch (ObjectDisposedException) { }
        }
        else
        {
            action();
        }
    }

    private static List<(string Id, ComboShortcutRule Rule, string[] Keys)> BuildComboList(IEnumerable<ComboShortcutRule> rules)
    {
        var list = new List<(string Id, ComboShortcutRule Rule, string[] Keys)>();
        foreach (var c in rules)
        {
            if (!c.Enabled) continue;
            var eff = c.GetEffectiveKeys();
            if (eff.Count < 2) continue;
            list.Add((c.CanonicalSignature, c, [.. eff]));
        }
        list.Sort((a, b) => b.Keys.Length.CompareTo(a.Keys.Length));
        return list;
    }

    private static Dictionary<string, MacroDefinition> BuildMacroMap(IEnumerable<MacroDefinition>? macros)
    {
        var map = new Dictionary<string, MacroDefinition>(StringComparer.OrdinalIgnoreCase);
        if (macros is null) return map;
        foreach (var m in macros)
        {
            if (m is null || string.IsNullOrWhiteSpace(m.Id)) continue;
            var clonedSteps = m.Steps is null
                ? new List<MacroStep>()
                : m.Steps.Select(s => new MacroStep { Type = s.Type, Value = s.Value, DelayMs = s.DelayMs }).ToList();
            map[m.Id.Trim()] = new MacroDefinition { Id = m.Id.Trim(), Name = m.Name, Steps = clonedSteps };
        }
        return map;
    }

    private void CancelRunningMacro()
    {
        lock (_macroLock)
        {
            try { _macroCts?.Cancel(); } catch { }
            _macroCts = null;
        }
    }

    public void Start()
    {
        _cts = new CancellationTokenSource();
        _loopThread = new Thread(() => RunLoop(_cts.Token))
        {
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal,
            Name = "JoyDesk-InputLoop"
        };
        _loopThread.Start();
    }

    public void ReloadConfig(AppConfig config)
    {
        _config = config;
        SyncActiveMappings();
    }

    /// <summary>
    /// Immediately synchronizes the active runtime mapping snapshot with Config.
    /// Uses an atomic reference swap so the input loop never reads a mutated dictionary.
    /// </summary>
    public void SyncActiveMappings()
    {
        var cfg = _config;
        lock (AppConfig.ConfigSyncRoot)
        {
            _effectivePreset = cfg.ActivePreset;
            _activeMappings = new Dictionary<string, string>(cfg.ButtonMappings, StringComparer.OrdinalIgnoreCase);
            _activeCombos = BuildComboList(cfg.ComboShortcuts);
            _activeMacros = BuildMacroMap(cfg.CustomMacros);
        }
        EnqueueOrRun(() =>
        {
            ReleaseHeldMouseButtons();
            _pendingModifierSinceMs.Clear();
            _keyRepeatNextMs.Clear();
            _resetIdleTimer = true;
            _hub.SetRumbleHardwareEnabled(cfg.EnableRumbleFeedback || _selfCheckMode);
            if (!cfg.EnableBluetoothPowerSaving || string.Equals(_effectivePreset, "游戏模式", StringComparison.OrdinalIgnoreCase))
                _hub.SetLowPowerMode(false);
        });
    }

    public void CycleNextPreset()
    {
        EnqueueOrRun(CycleNextPresetOnLoopThread);
    }

    private void RaiseNotification(OsdNotification note)
    {
        try { NotificationRaised?.Invoke(note); } catch { }
    }

    private void RaisePresetCycled(string preset)
    {
        try { PresetCycled?.Invoke(preset); } catch { }
    }

    private void CycleNextPresetOnLoopThread()
    {
        var cfg = _config;
        string next;
        Dictionary<string, string> nextMappings;
        List<(string Id, ComboShortcutRule Rule, string[] Keys)> nextCombos;

        lock (AppConfig.ConfigSyncRoot)
        {
            var all = cfg.GetAllPresetNames();
            if (all.Count == 0) return;
            int idx = all.FindIndex(n => string.Equals(n, cfg.ActivePreset, StringComparison.OrdinalIgnoreCase));
            next = all[(idx + 1) % all.Count];
            cfg.ActivePreset = next;
            cfg.ButtonMappings = cfg.ResolvePresetMappings(next);
            nextMappings = new Dictionary<string, string>(cfg.ButtonMappings, StringComparer.OrdinalIgnoreCase);
            nextCombos = BuildComboList(cfg.ComboShortcuts);
            cfg.Save();
        }

        _effectivePreset = next;
        _activeMappings = nextMappings;
        _activeCombos = nextCombos;
        ReleaseHeldMouseButtons();
        _keyRepeatNextMs.Clear();
        _pendingModifierSinceMs.Clear();
        if (string.Equals(next, "游戏模式", StringComparison.OrdinalIgnoreCase))
            _hub.SetLowPowerMode(false);
        if (cfg.EnableRumbleFeedback && _hub.IsConnected)
            _hub.SendRumblePulse(doublePulse: false);
        RaiseDiagnostic("INFO", $"[模式切换] 组合键切换至预设「{next}」");
        RaiseNotification(new OsdNotification($"已切换至 · {next}", "组合键快速切模式已生效", next == "游戏模式" ? "amber" : "green"));
        RaisePresetCycled(next);
    }

    public void SetTakeoverEnabled(bool enabled, bool rumble = true)
    {
        if (_takeoverEnabled == enabled) return;
        _takeoverEnabled = enabled;
        if (!enabled) CancelRunningMacro();

        EnqueueOrRun(() =>
        {
            ReleaseHeldMouseButtons();
            _keyRepeatNextMs.Clear();
            _pendingModifierSinceMs.Clear();
            if (enabled)
            {
                _resetIdleTimer = true;
                _hub.SetLowPowerMode(false);
            }
        });

        if (rumble && _config.EnableRumbleFeedback && _hub.IsConnected)
        {
            _hub.SendRumblePulse(doublePulse: !enabled);
        }

        RaiseNotification(enabled
            ? new OsdNotification("已开启桌面接管", "摇杆控鼠与快捷键已生效", "green")
            : new OsdNotification("已暂停桌面接管", "按截图键或 L+R+Home 恢复", "slate"));
    }

    public void ToggleTakeover() => SetTakeoverEnabled(!_takeoverEnabled, rumble: true);

    public void RecalibrateSticks()
    {
        EnqueueOrRun(() => _resetIdleTimer = true);
        _hub.RecalibrateSticks();
        RaiseNotification(new OsdNotification("正在重新校准摇杆中点", "请保持左右摇杆自然回中约 1 秒", "green"));
    }

    public void SetSelfCheckMode(bool active)
    {
        if (_selfCheckMode == active) return;
        _selfCheckMode = active;
        if (active) CancelRunningMacro();
        EnqueueOrRun(() =>
        {
            ReleaseHeldMouseButtons();
            _keyRepeatNextMs.Clear();
            _stickRepeatNextMs.Clear();
            _pendingModifierSinceMs.Clear();
            _prevButtons.Clear();
            _waitAllButtonsReleased = !active;
            if (active)
            {
                _hub.SetLowPowerMode(false);
                _hub.SetRumbleHardwareEnabled(true);
            }
            else
            {
                _hub.SetRumbleHardwareEnabled(_config.EnableRumbleFeedback);
            }
        });
    }

    public void SetConfigCaptureMode(bool active)
    {
        if (_configCaptureMode == active) return;
        _configCaptureMode = active;
        if (active) CancelRunningMacro();
        EnqueueOrRun(() =>
        {
            ReleaseHeldMouseButtons();
            _keyRepeatNextMs.Clear();
            _stickRepeatNextMs.Clear();
            _pendingModifierSinceMs.Clear();
            _prevButtons.Clear();
            _waitAllButtonsReleased = !active;
            if (active)
                _hub.SetLowPowerMode(false);
        });
    }

    public void PulseRumbleQuiet()
    {
        if (_hub.IsConnected)
            _hub.SendRumblePulse(doublePulse: false);
    }

    public void TestRumble()
    {
        if (_hub.IsConnected)
        {
            EnqueueOrRun(() => _resetIdleTimer = true);
            _hub.SendRumblePulse(doublePulse: false);
            RaiseNotification(new OsdNotification("HD 震动测试已发送", "手柄已收到短震反馈脉冲", "green"));
        }
        else
        {
            RaiseNotification(new OsdNotification("未检测到已连接手柄", "请先通过 USB 或蓝牙连接 Switch 手柄", "slate"));
        }
    }

    private void RunLoop(CancellationToken ct)
    {
        bool timerRaised = false;
        var sw = Stopwatch.StartNew();
        long prevTicks = sw.ElapsedTicks;
        double tickFreq = Stopwatch.Frequency;
        long lastDeviceCheckMs = -5000;
        long lastGameCheckMs = -5000;
        long lastUiEmitMs = 0;
        ControllerMode lastTrayMode = (ControllerMode)(-1);
        bool lastTrayBt = false, lastTrayTakeover = false, lastTrayPaused = false;
        string lastTrayPreset = "";
        bool wokeFromIdle = false;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                while (_commands.TryDequeue(out var cmd))
                {
                    try { cmd(); } catch { }
                }

                long nowTicks = sw.ElapsedTicks;
                double maxDt = wokeFromIdle ? 0.012 : 0.05;
                double dt = Math.Clamp((nowTicks - prevTicks) / tickFreq, 0.001, maxDt);
                wokeFromIdle = false;
                prevTicks = nowTicks;
                long nowMs = sw.ElapsedMilliseconds;

                if (_resetIdleTimer)
                {
                    _resetIdleTimer = false;
                    _lastUserInteractionMs = nowMs;
                }

                // 1. Check Game Mode every ~800ms (skip completely when no controller connected & not paused).
                if (nowMs - lastGameCheckMs >= 800)
                {
                    lastGameCheckMs = nowMs;
                    var cfg = _config;
                    if (cfg.AutoPauseInGames)
                    {
                        if (_hub.Mode != ControllerMode.None || _pausedForGame)
                        {
                            var (isGame, reason) = GameModeDetector.Detect(cfg.GameProcessBlacklist);
                            if (isGame && !_pausedForGame)
                            {
                                _pausedForGame = true;
                                _gamePauseReason = reason;
                                ReleaseHeldMouseButtons();
                                _keyRepeatNextMs.Clear();
                                _pendingModifierSinceMs.Clear();
                                _hub.DisconnectAll();
                                _lastMode = ControllerMode.None;
                                RaiseDiagnostic("INFO", $"[游戏模式] 检测到游戏进程 ({reason})，自动释放手柄控制权");
                                RaiseNotification(new OsdNotification("游戏模式 · 自动让出", $"已释放手柄控制权 ({reason})", "amber"));
                            }
                            else if (!isGame && _pausedForGame)
                            {
                                _pausedForGame = false;
                                _gamePauseReason = "";
                                _deviceScanRequested = true;
                                RaiseDiagnostic("INFO", "[游戏模式] 游戏已退出，正在恢复手柄桌面接管");
                                RaiseNotification(new OsdNotification("已退出游戏模式", "正在恢复手柄桌面接管", "green"));
                            }
                        }
                    }
                    else if (_pausedForGame)
                    {
                        _pausedForGame = false;
                        _gamePauseReason = "";
                        _deviceScanRequested = true;
                    }
                }

                // 2. Event-driven + low-frequency fallback HID discovery (with fast retries on fresh arrival).
                long fallbackPollIntervalMs = _deviceMonitorActive ? 5000 : 1500;
                bool dueQuickRetry = _quickRetryRemaining > 0 && nowMs >= _nextQuickRetryMs;
                bool dueDeviceScan = _deviceScanRequested || dueQuickRetry || (nowMs - lastDeviceCheckMs >= fallbackPollIntervalMs);
                if (!_pausedForGame && dueDeviceScan)
                {
                    _deviceScanRequested = false;
                    lastDeviceCheckMs = nowMs;
                    var cfg = _config;
                    bool newlyConnected = _hub.PollAndConnect(cfg.EnableRumbleFeedback || _selfCheckMode, out bool hadConnectFailure);
                    if (hadConnectFailure && _quickRetryRemaining > 0)
                    {
                        _quickRetryRemaining--;
                        _nextQuickRetryMs = nowMs + (_quickRetryRemaining == 1 ? 150 : 250);
                    }
                    else
                    {
                        _quickRetryRemaining = 0;
                    }

                    ControllerMode currentMode = _hub.Mode;
                    if (newlyConnected || (currentMode != _lastMode && currentMode != ControllerMode.None))
                    {
                        _lastMode = currentMode;
                        _lastInputActivityMs = nowMs;
                        _lastUserInteractionMs = nowMs;
                        if (cfg.EnableRumbleFeedback && _takeoverEnabled)
                        {
                            _hub.SendRumblePulse(doublePulse: false);
                        }
                        RaiseDiagnostic("INFO", $"[连接] 已连接 {_hub.ConnectionLabel}（当前预设：{_effectivePreset}）");
                        RaiseNotification(new OsdNotification($"{_hub.ConnectionLabel}", $"当前预设：{_effectivePreset}", "green"));
                    }
                    else if (currentMode == ControllerMode.None && _lastMode != ControllerMode.None)
                    {
                        RaiseDiagnostic("WARN", $"[断开] 手柄已断开连接（原模式：{_lastMode}）");
                        _lastMode = ControllerMode.None;
                    }
                }

                // 3. Process controller state with delta-time normalized velocity.
                var mode = _hub.Mode;
                var state = _hub.GetMergedState();
                bool hasStickActivity = false;

                if (!_pausedForGame && !_selfCheckMode && !_configCaptureMode && mode != ControllerMode.None)
                {
                    if (_waitAllButtonsReleased)
                    {
                        if (state.Buttons.Count == 0)
                        {
                            _waitAllButtonsReleased = false;
                            _prevButtons.Clear();
                        }
                        else
                        {
                            _prevButtons.Clear();
                            foreach (var b in state.Buttons) _prevButtons.Add(b);
                        }
                    }
                    else
                    {
                        ProcessButtons(state.Buttons, nowMs, state);
                    }

                    if (_takeoverEnabled)
                    {
                        hasStickActivity = ProcessSticks(state, mode, dt, nowMs);
                    }

                    bool anyStickMoved = hasStickActivity
                        || Math.Abs(state.LeftX) > _config.LeftStickDeadzone
                        || Math.Abs(state.LeftY) > _config.LeftStickDeadzone
                        || Math.Abs(state.RightX) > _config.RightStickDeadzone
                        || Math.Abs(state.RightY) > _config.RightStickDeadzone;

                    if (state.Buttons.Count > 0 || anyStickMoved)
                    {
                        _lastInputActivityMs = nowMs;
                        _lastUserInteractionMs = nowMs;
                    }

                    // 3b. Bluetooth controller hardware power saving (never touches USB; disabled during manual 游戏模式 so controller never disconnects mid-game)
                    bool isManualGamePreset = string.Equals(_effectivePreset, "游戏模式", StringComparison.OrdinalIgnoreCase);
                    if (_hub.IsBluetooth && !isManualGamePreset)
                    {
                        var pcfg = _config;
                        long idleMs = nowMs - _lastUserInteractionMs;

                        if (pcfg.EnableAutoSleepBluetooth && idleMs >= pcfg.BluetoothAutoSleepMinutes * 60_000L)
                        {
                            ReleaseHeldMouseButtons();
                            _keyRepeatNextMs.Clear();
                            _pendingModifierSinceMs.Clear();
                            if (_hub.PutBluetoothControllersToSleep())
                            {
                                _lastMode = ControllerMode.None;
                                mode = ControllerMode.None;
                                RaiseDiagnostic("INFO", $"[休眠] 蓝牙手柄连续 {pcfg.BluetoothAutoSleepMinutes} 分钟无操作，已发送省电休眠指令");
                                RaiseNotification(new OsdNotification(
                                    "手柄已自动休眠省电",
                                    $"连续 {pcfg.BluetoothAutoSleepMinutes} 分钟无操作，按手柄任意键即可唤醒重连",
                                    "slate"));
                            }
                        }
                        else if (pcfg.EnableBluetoothPowerSaving && mode == ControllerMode.SwitchPro)
                        {
                            long lowPowerThresholdMs = !_takeoverEnabled
                                ? Math.Min(15_000L, pcfg.BluetoothPowerSaveDelaySec * 1000L)
                                : pcfg.BluetoothPowerSaveDelaySec * 1000L;
                            if (idleMs >= lowPowerThresholdMs)
                            {
                                _hub.SetLowPowerMode(true);
                            }
                        }
                    }
                }
                else
                {
                    _prevButtons.Clear();
                    _keyRepeatNextMs.Clear();
                    _stickRepeatNextMs.Clear();
                    _pendingModifierSinceMs.Clear();
                    ReleaseHeldMouseButtons();
                    if (_selfCheckMode || _configCaptureMode)
                    {
                        _lastInputActivityMs = nowMs;
                        _lastUserInteractionMs = nowMs;
                    }
                }

                // 4. Emit UI telemetry at ~25Hz ONLY when main window is visible; when hidden in tray,
                // emit strictly on discrete tray-relevant state transitions (0 background UI wakeups!).
                bool btNow = _hub.IsBluetooth;
                string presetNow = _effectivePreset;
                bool trayStateChanged = mode != lastTrayMode || btNow != lastTrayBt ||
                    _takeoverEnabled != lastTrayTakeover || _pausedForGame != lastTrayPaused ||
                    !string.Equals(presetNow, lastTrayPreset, StringComparison.Ordinal);
                bool shouldEmit = trayStateChanged || (_uiVisible && nowMs - lastUiEmitMs >= 40);
                if (shouldEmit)
                {
                    lastUiEmitMs = nowMs;
                    lastTrayMode = mode;
                    lastTrayBt = btNow;
                    lastTrayTakeover = _takeoverEnabled;
                    lastTrayPaused = _pausedForGame;
                    lastTrayPreset = presetNow;

                    string btnText = (_uiVisible && state.Buttons.Count > 0) ? string.Join(" + ", state.Buttons) : "无";
                    var snapshot = new EngineSnapshot(
                        mode != ControllerMode.None,
                        _hub.ConnectionLabel,
                        _takeoverEnabled,
                        _pausedForGame,
                        _gamePauseReason,
                        state.LeftX,
                        state.LeftY,
                        state.RightX,
                        state.RightY,
                        btnText,
                        state.ReportId,
                        state.BatteryPercent,
                        state.IsCharging,
                        mode,
                        presetNow,
                        btNow,
                        _hub.BluetoothMac,
                        _hub.PacketIntervalMs,
                        _hub.DetectedSkinId);
                    _latestSnapshot = snapshot;
                    try { SnapshotUpdated?.Invoke(snapshot); } catch { }
                }

                // 5. Adaptive power & timer resolution: only raise Windows 1ms timer when actively moving/pressing.
                bool activeInputWindow = (nowMs - _lastInputActivityMs) < 500
                    || _leftMouseHeld || _rightMouseHeld || _middleMouseHeld
                    || _pendingModifierSinceMs.Count > 0;
                bool highRateNeeded = mode != ControllerMode.None && !_pausedForGame &&
                    ((_takeoverEnabled && activeInputWindow) || _selfCheckMode || _configCaptureMode);

                if (highRateNeeded && !timerRaised)
                    timerRaised = NativeMethods.timeBeginPeriod(1) == 0;
                else if (!highRateNeeded && timerRaised)
                {
                    NativeMethods.timeEndPeriod(1);
                    timerRaised = false;
                }

                if (highRateNeeded)
                {
                    Thread.Sleep(8);
                }
                else
                {
                    int idleWaitMs = (mode != ControllerMode.None && !_pausedForGame)
                        ? (_uiVisible ? 40 : 160)
                        : 200;
                    if (_quickRetryRemaining > 0)
                        idleWaitMs = Math.Min(idleWaitMs, (int)Math.Clamp(_nextQuickRetryMs - nowMs, 10, idleWaitMs));
                    wokeFromIdle = true;
                    _wakeEvent.WaitOne(idleWaitMs);
                }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    ReleaseHeldMouseButtons();
                    RaiseDiagnostic("WARN", $"[引擎守护] 主循环捕获异常并已自动恢复：{ex.GetType().Name}: {ex.Message}");
                    Thread.Sleep(200);
                }
            }
        }
        finally
        {
            if (timerRaised) NativeMethods.timeEndPeriod(1);
            ReleaseHeldMouseButtons();
            _hub.DisconnectAll();
        }
    }

    internal bool ProcessSticks(ProControllerState state, ControllerMode mode, double dt, long nowMs)
    {
        if (string.Equals(_effectivePreset, "游戏模式", StringComparison.OrdinalIgnoreCase))
            return false;

        bool moved = false;
        var cfg = _config;
        var mappings = _activeMappings;

        bool precision = state.Buttons.Any(b =>
            mappings.TryGetValue(b, out var act) &&
            act.Equals("PrecisionMode", StringComparison.OrdinalIgnoreCase));
        bool boost = !precision && state.Buttons.Any(b =>
            mappings.TryGetValue(b, out var act) &&
            act.Equals("BoostMode", StringComparison.OrdinalIgnoreCase));

        string leftRole = mappings.TryGetValue("LeftStick", out var lr) && !string.IsNullOrWhiteSpace(lr) ? lr : "StickCursor";
        string rightRole = mappings.TryGetValue("RightStick", out var rr) && !string.IsNullOrWhiteSpace(rr) ? rr : "StickScroll";

        bool suppressL = nowMs < _suppressLeftStickUntilMs;
        bool suppressR = nowMs < _suppressRightStickUntilMs;

        if (mode == ControllerMode.SingleJoyConR)
        {
            if (!suppressR)
            {
                string effectiveR = rightRole.Equals("StickScroll", StringComparison.OrdinalIgnoreCase) ? "StickCursor" : rightRole;
                moved |= ExecuteStickRole("R", effectiveR, state.RightX, state.RightY, cfg.RightStickDeadzone, precision, boost, cfg, dt, nowMs);
            }
            return moved;
        }

        if (!suppressL)
            moved |= ExecuteStickRole("L", leftRole, state.LeftX, state.LeftY, cfg.LeftStickDeadzone, precision, boost, cfg, dt, nowMs);
        if (mode != ControllerMode.SingleJoyConL && !suppressR)
            moved |= ExecuteStickRole("R", rightRole, state.RightX, state.RightY, cfg.RightStickDeadzone, precision, boost, cfg, dt, nowMs);

        return moved;
    }

    private double GetDpiScale(long nowMs)
    {
        if (nowMs - _lastDpiQueryMs >= 2000)
        {
            _lastDpiQueryMs = nowMs;
            try
            {
                uint dpi = NativeMethods.GetDpiForSystem();
                if (dpi >= 96)
                    _cachedDpiScale = Math.Clamp(dpi / 96.0, 1.0, 2.5);
            }
            catch { }
        }
        return _cachedDpiScale;
    }

    public bool ProcessStickForTest(string stickId, string role, double sx, double sy, double dt = 0.016, bool precision = false, bool boost = false, long nowMs = 1000)
    {
        var cfg = _config;
        double dz = stickId == "L" ? cfg.LeftStickDeadzone : cfg.RightStickDeadzone;
        return ExecuteStickRole(stickId, role, sx, sy, dz, precision, boost, cfg, dt, nowMs);
    }

    public void ReleaseAllHeldInputsForTest() => ReleaseHeldMouseButtons();

    private bool ExecuteStickRole(string stickId, string role, double sx, double sy, double deadzone, bool precision, bool boost, AppConfig cfg, double dt, long nowMs)
    {
        if (string.IsNullOrWhiteSpace(role) || role.Equals("None", StringComparison.OrdinalIgnoreCase))
            return false;

        bool isLeft = stickId == "L";
        ref double accumX = ref (isLeft ? ref _leftAccumX : ref _rightAccumX);
        ref double accumY = ref (isLeft ? ref _leftAccumY : ref _rightAccumY);
        ref double scrollX = ref (isLeft ? ref _leftScrollX : ref _rightScrollX);
        ref double scrollY = ref (isLeft ? ref _leftScrollY : ref _rightScrollY);

        if (role.Equals("StickCursor", StringComparison.OrdinalIgnoreCase))
        {
            double cx = sx;
            double cy = -sy;
            double mag = Math.Sqrt(cx * cx + cy * cy);
            if (mag > deadzone)
            {
                double norm = Math.Clamp((mag - deadzone) / (1.0 - deadzone), 0.0, 1.0);
                double response = 0.22 * norm + 0.78 * Math.Pow(norm, cfg.AccelerationCurve);
                double speedScale = precision ? cfg.PrecisionMultiplier : (boost ? cfg.BoostMultiplier : 1.0);
                double dpiScale = MoveMouseSink is not null ? 1.0 : GetDpiScale(nowMs);
                double pixelsPerSec = cfg.CursorSpeed * 115.0 * speedScale * dpiScale;

                accumX += (cx / mag) * response * pixelsPerSec * dt;
                accumY += (cy / mag) * response * pixelsPerSec * dt;

                int dx = (int)Math.Truncate(accumX);
                int dy = (int)Math.Truncate(accumY);
                if (dx != 0 || dy != 0)
                {
                    accumX -= dx;
                    accumY -= dy;
                    EmitMoveMouse(dx, dy);
                }
                return true;
            }
            accumX = 0;
            accumY = 0;
            return false;
        }

        if (role.Equals("StickScroll", StringComparison.OrdinalIgnoreCase))
        {
            bool scrolled = false;
            double scrollDir = cfg.InvertScrollDirection ? -1.0 : 1.0;
            int threshold = cfg.UseStandardScrollSteps ? 120 : 12;

            if (Math.Abs(sy) > deadzone)
            {
                scrolled = true;
                double norm = Math.Clamp((Math.Abs(sy) - deadzone) / (1.0 - deadzone), 0.0, 1.0);
                scrollY += Math.Sign(sy) * scrollDir * Math.Pow(norm, 1.35) * 3000.0 * cfg.ScrollSpeed * dt;
                int delta = (int)Math.Truncate(scrollY);
                if (Math.Abs(delta) >= threshold)
                {
                    int emit = cfg.UseStandardScrollSteps ? (delta / 120) * 120 : delta;
                    if (emit != 0)
                    {
                        scrollY -= emit;
                        EmitMouseWheel(emit, horizontal: false);
                    }
                }
            }
            else scrollY = 0;

            if (Math.Abs(sx) > deadzone)
            {
                scrolled = true;
                double norm = Math.Clamp((Math.Abs(sx) - deadzone) / (1.0 - deadzone), 0.0, 1.0);
                scrollX += Math.Sign(sx) * Math.Pow(norm, 1.35) * 2400.0 * cfg.ScrollSpeed * dt;
                int delta = (int)Math.Truncate(scrollX);
                if (Math.Abs(delta) >= threshold)
                {
                    int emit = cfg.UseStandardScrollSteps ? (delta / 120) * 120 : delta;
                    if (emit != 0)
                    {
                        scrollX -= emit;
                        EmitMouseWheel(emit, horizontal: true);
                    }
                }
            }
            else scrollX = 0;
            return scrolled;
        }

        if (role.Equals("StickArrows", StringComparison.OrdinalIgnoreCase))
            return ProcessStickDirectionalKeys(stickId, sx, sy, "Up", "Down", "Left", "Right", 140, 140, nowMs);

        if (role.Equals("StickWASD", StringComparison.OrdinalIgnoreCase))
            return ProcessStickHeldKeys(sx, sy, "W", "S", "A", "D");

        if (role.Equals("StickMedia", StringComparison.OrdinalIgnoreCase))
            return ProcessStickDirectionalKeys(stickId, sx, sy, "VolumeUp", "VolumeDown", "MediaPrevTrack", "MediaNextTrack", 160, 420, nowMs);

        return false;
    }

    private bool ProcessStickHeldKeys(double sx, double sy, string upKey, string downKey, string leftKey, string rightKey)
    {
        const double enterThreshold = 0.45;
        const double exitThreshold = 0.30;
        bool active = false;

        void SyncKey(string keyName, double axisVal, bool positive)
        {
            if (!InputInjector.TryMapKey(keyName, out ushort vk)) return;
            double v = positive ? axisVal : -axisVal;
            bool isHeld = _heldStickVks.Contains(vk);
            if (!isHeld && v >= enterThreshold)
            {
                _heldStickVks.Add(vk);
                EmitKeyDown(vk);
                active = true;
            }
            else if (isHeld && v <= exitThreshold)
            {
                _heldStickVks.Remove(vk);
                EmitKeyUp(vk);
            }
            else if (isHeld)
            {
                active = true;
            }
        }

        SyncKey(upKey, sy, positive: true);
        SyncKey(downKey, sy, positive: false);
        SyncKey(leftKey, sx, positive: false);
        SyncKey(rightKey, sx, positive: true);
        return active;
    }

    private bool ProcessStickDirectionalKeys(string stickId, double sx, double sy, string upKey, string downKey, string leftKey, string rightKey, long vertRepeatMs, long horizRepeatMs, long nowMs)
    {
        const double threshold = 0.55;
        bool active = false;

        void CheckAxis(string dirTag, bool pressed, string keySpec, long repeatMs)
        {
            string id = $"{stickId}:{dirTag}";
            if (pressed)
            {
                active = true;
                if (!_stickRepeatNextMs.TryGetValue(id, out long nextMs) || nowMs >= nextMs)
                {
                    EmitKeyCombo(keySpec);
                    _stickRepeatNextMs[id] = nowMs + (nextMs == 0 ? Math.Max(220, repeatMs) : repeatMs);
                }
            }
            else
            {
                _stickRepeatNextMs.Remove(id);
            }
        }

        CheckAxis("U", sy > threshold, upKey, vertRepeatMs);
        CheckAxis("D", sy < -threshold, downKey, vertRepeatMs);
        CheckAxis("L", sx < -threshold, leftKey, horizRepeatMs);
        CheckAxis("R", sx > threshold, rightKey, horizRepeatMs);
        return active;
    }

    private static bool IsComboTokenActive(string token, HashSet<string> current, ProControllerState? stickState)
    {
        const double stickThreshold = 0.62;
        if (stickState is not null && ComboShortcutRule.IsStickDirectionKey(token))
        {
            return token switch
            {
                "LStickUp" => stickState.LeftY > stickThreshold && Math.Abs(stickState.LeftY) >= Math.Abs(stickState.LeftX) * 0.75,
                "LStickDown" => stickState.LeftY < -stickThreshold && Math.Abs(stickState.LeftY) >= Math.Abs(stickState.LeftX) * 0.75,
                "LStickLeft" => stickState.LeftX < -stickThreshold && Math.Abs(stickState.LeftX) >= Math.Abs(stickState.LeftY) * 0.75,
                "LStickRight" => stickState.LeftX > stickThreshold && Math.Abs(stickState.LeftX) >= Math.Abs(stickState.LeftY) * 0.75,
                "RStickUp" => stickState.RightY > stickThreshold && Math.Abs(stickState.RightY) >= Math.Abs(stickState.RightX) * 0.75,
                "RStickDown" => stickState.RightY < -stickThreshold && Math.Abs(stickState.RightY) >= Math.Abs(stickState.RightX) * 0.75,
                "RStickLeft" => stickState.RightX < -stickThreshold && Math.Abs(stickState.RightX) >= Math.Abs(stickState.RightY) * 0.75,
                "RStickRight" => stickState.RightX > stickThreshold && Math.Abs(stickState.RightX) >= Math.Abs(stickState.RightY) * 0.75,
                _ => false
            };
        }
        return current.Contains(token) || current.Any(b => string.Equals(b, token, StringComparison.OrdinalIgnoreCase));
    }

    internal void ProcessButtons(HashSet<string> current, long nowMs, ProControllerState? stickState = null)
    {
        var mappings = _activeMappings;
        var combos = _activeCombos;
        var cfg = _config;

        // 1. Hardware emergency combo: L + R + Home -> toggle takeover & suppress all 3 keys immediately.
        bool comboNow = current.Contains("L") && current.Contains("R") && current.Contains("Home");
        bool comboPrev = _prevButtons.Contains("L") && _prevButtons.Contains("R") && _prevButtons.Contains("Home");
        if (comboNow && !comboPrev)
        {
            _suppressedButtons.Add("L");
            _suppressedButtons.Add("R");
            _suppressedButtons.Add("Home");
            _takeoverSuppressedButtons.Add("L");
            _takeoverSuppressedButtons.Add("R");
            _takeoverSuppressedButtons.Add("Home");
            _pendingModifierSinceMs.Remove("L");
            _pendingModifierSinceMs.Remove("R");
            _pendingModifierSinceMs.Remove("Home");
            if (nowMs - _lastToggleMs > 450)
            {
                _lastToggleMs = nowMs;
                ToggleTakeover();
            }
            SyncPrevButtons(current);
            return;
        }

        // 2. Single-button ToggleTakeover mapping (e.g., Capture) suppresses itself.
        foreach (var btn in current)
        {
            if (!_prevButtons.Contains(btn) &&
                mappings.TryGetValue(btn, out var action) &&
                action.Equals("ToggleTakeover", StringComparison.OrdinalIgnoreCase))
            {
                _suppressedButtons.Add(btn);
                _takeoverSuppressedButtons.Add(btn);
                if (nowMs - _lastToggleMs > 450)
                {
                    _lastToggleMs = nowMs;
                    ToggleTakeover();
                }
            }
        }

        // 3. Clean up key repeat timers & suppressed keys for released buttons.
        if (_keyRepeatNextMs.Count > 0)
        {
            _scratchRemove.Clear();
            foreach (var key in _keyRepeatNextMs.Keys)
                if (!current.Contains(key)) _scratchRemove.Add(key);
            for (int i = 0; i < _scratchRemove.Count; i++)
                _keyRepeatNextMs.Remove(_scratchRemove[i]);
        }

        if (_suppressedButtons.Count > 0)
        {
            _scratchRemove.Clear();
            foreach (var key in _suppressedButtons)
                if (!current.Contains(key) && !current.Any(b => string.Equals(b, key, StringComparison.OrdinalIgnoreCase)))
                    _scratchRemove.Add(key);
            for (int i = 0; i < _scratchRemove.Count; i++)
                _suppressedButtons.Remove(_scratchRemove[i]);
        }

        if (_takeoverSuppressedButtons.Count > 0)
        {
            _scratchRemove.Clear();
            foreach (var key in _takeoverSuppressedButtons)
                if (!current.Contains(key) && !current.Any(b => string.Equals(b, key, StringComparison.OrdinalIgnoreCase)))
                    _scratchRemove.Add(key);
            for (int i = 0; i < _scratchRemove.Count; i++)
                _takeoverSuppressedButtons.Remove(_scratchRemove[i]);
        }

        // 4. Evaluate user-configured controller button/stick chords (2..4 keys, longest-first).
        bool isGamePreset = string.Equals(_effectivePreset, "游戏模式", StringComparison.OrdinalIgnoreCase);
        _activeModifierKeys.Clear();
        _consumedComboKeys.Clear();

        if (cfg.EnableComboShortcuts && combos.Count > 0)
        {
            for (int i = 0; i < combos.Count; i++)
            {
                var (id, combo, keys) = combos[i];
                bool isToggleTakeover = combo.Action.Equals("ToggleTakeover", StringComparison.OrdinalIgnoreCase);
                bool isCyclePreset = combo.Action.Equals("CyclePreset", StringComparison.OrdinalIgnoreCase);
                bool eligible = isToggleTakeover || (_takeoverEnabled && (isCyclePreset || !isGamePreset));
                if (eligible)
                {
                    for (int k = 0; k < keys.Length - 1; k++)
                    {
                        if (!ComboShortcutRule.IsStickDirectionKey(keys[k]))
                            _activeModifierKeys.Add(keys[k]);
                    }
                }

                bool held = true;
                for (int k = 0; k < keys.Length; k++)
                {
                    if (!IsComboTokenActive(keys[k], current, stickState))
                    {
                        held = false;
                        break;
                    }
                }

                if (!held)
                {
                    if (_firedCombos.Count > 0) _firedCombos.Remove(id);
                    continue;
                }

                if (_firedCombos.Contains(id))
                {
                    for (int k = 0; k < keys.Length; k++) _consumedComboKeys.Add(keys[k]);
                    continue;
                }

                if (!eligible) continue;

                bool overlapped = false;
                for (int k = 0; k < keys.Length; k++)
                {
                    if (_consumedComboKeys.Contains(keys[k]) || _takeoverSuppressedButtons.Contains(keys[k])) { overlapped = true; break; }
                }
                if (overlapped) continue;

                _firedCombos.Add(id);
                for (int k = 0; k < keys.Length; k++)
                {
                    string keyToken = keys[k];
                    _consumedComboKeys.Add(keyToken);
                    if (ComboShortcutRule.IsLeftStickDirectionKey(keyToken))
                        _suppressLeftStickUntilMs = Math.Max(_suppressLeftStickUntilMs, nowMs + 220);
                    else if (ComboShortcutRule.IsRightStickDirectionKey(keyToken))
                        _suppressRightStickUntilMs = Math.Max(_suppressRightStickUntilMs, nowMs + 220);
                    else
                    {
                        _suppressedButtons.Add(keyToken);
                        _pendingModifierSinceMs.Remove(keyToken);
                    }
                }

                if (combo.Action.Equals("CyclePreset", StringComparison.OrdinalIgnoreCase))
                {
                    CycleNextPresetOnLoopThread();
                }
                else if (combo.Action.Equals("ToggleTakeover", StringComparison.OrdinalIgnoreCase))
                {
                    ToggleTakeover();
                }
                else if (combo.Action.Equals("MouseLeft", StringComparison.OrdinalIgnoreCase))
                {
                    EmitMouseButton(NativeMethods.MOUSEEVENTF_LEFTDOWN);
                    EmitMouseButton(NativeMethods.MOUSEEVENTF_LEFTUP);
                }
                else if (combo.Action.Equals("MouseRight", StringComparison.OrdinalIgnoreCase))
                {
                    EmitMouseButton(NativeMethods.MOUSEEVENTF_RIGHTDOWN);
                    EmitMouseButton(NativeMethods.MOUSEEVENTF_RIGHTUP);
                }
                else if (combo.Action.Equals("MouseMiddle", StringComparison.OrdinalIgnoreCase))
                {
                    EmitMouseButton(NativeMethods.MOUSEEVENTF_MIDDLEDOWN);
                    EmitMouseButton(NativeMethods.MOUSEEVENTF_MIDDLEUP);
                }
                else if (combo.Action.Equals("MouseWheelUp", StringComparison.OrdinalIgnoreCase))
                {
                    EmitWheelStep(120);
                }
                else if (combo.Action.Equals("MouseWheelDown", StringComparison.OrdinalIgnoreCase))
                {
                    EmitWheelStep(-120);
                }
                else if (TryEmitOneShotMouseAction(combo.Action))
                {
                }
                else if (TryEmitSpecialOrMacroAction(combo.Action))
                {
                }
                else if (combo.Action.StartsWith("Key:", StringComparison.OrdinalIgnoreCase))
                {
                    EmitKeyCombo(combo.Action[4..]);
                }
            }
        }

        // 5. Tap-Hold Modifier Delay: defer single-key actions for buttons that serve as combo modifiers
        // so pressing L+R or L+A never misfires L's single-key action first.
        if (_takeoverEnabled)
        {
            // Refresh latest mappings in case CycleNextPresetOnLoopThread swapped them
            mappings = _activeMappings;

            // (a) Check pending modifiers: released early -> fire single tap; held >= threshold -> promote to normal press.
            var promotedModifiers = _scratchRemove;
            promotedModifiers.Clear();
            if (_pendingModifierSinceMs.Count > 0)
            {
                List<string>? releasedEarly = null;
                foreach (var kv in _pendingModifierSinceMs)
                {
                    string modKey = kv.Key;
                    if (_suppressedButtons.Contains(modKey))
                    {
                        (releasedEarly ??= new List<string>(2)).Add(modKey);
                        continue;
                    }

                    if (!current.Contains(modKey))
                    {
                        (releasedEarly ??= new List<string>(2)).Add(modKey);
                        FireSingleTapAction(modKey, mappings);
                    }
                    else if (nowMs - kv.Value >= ModifierHoldThresholdMs && IsHoldableAction(mappings, modKey))
                    {
                        // Only holdable actions (mouse drag / repeatable keys) promote on hold timeout;
                        // one-shot shortcuts (e.g. Ctrl+Shift+Tab) wait cleanly until release so holding L for combos never misfires.
                        promotedModifiers.Add(modKey);
                    }
                }

                if (releasedEarly is not null)
                {
                    for (int i = 0; i < releasedEarly.Count; i++)
                        _pendingModifierSinceMs.Remove(releasedEarly[i]);
                }
                for (int i = 0; i < promotedModifiers.Count; i++)
                    _pendingModifierSinceMs.Remove(promotedModifiers[i]);
            }

            // (b) Newly pressed modifier keys enter pending state instead of firing immediately.
            if (_activeModifierKeys.Count > 0)
            {
                foreach (var modKey in _activeModifierKeys)
                {
                    if (current.Contains(modKey) && !_prevButtons.Contains(modKey) && !_suppressedButtons.Contains(modKey))
                    {
                        if (mappings.TryGetValue(modKey, out var act) && !string.IsNullOrEmpty(act) &&
                            !act.Equals("None", StringComparison.OrdinalIgnoreCase) &&
                            !act.Equals("PrecisionMode", StringComparison.OrdinalIgnoreCase) &&
                            !act.Equals("BoostMode", StringComparison.OrdinalIgnoreCase) &&
                            !act.Equals("ToggleTakeover", StringComparison.OrdinalIgnoreCase))
                        {
                            _pendingModifierSinceMs[modKey] = nowMs;
                        }
                    }
                }
            }

            foreach (var btn in current)
            {
                if (_suppressedButtons.Contains(btn) || _pendingModifierSinceMs.ContainsKey(btn)) continue;
                if (!mappings.TryGetValue(btn, out var action)) continue;
                bool isFreshPress = !_prevButtons.Contains(btn) || promotedModifiers.Contains(btn);
                if (isFreshPress && action.Equals("MouseLeftHoldToggle", StringComparison.OrdinalIgnoreCase))
                {
                    ToggleLeftDragLock();
                }
            }

            bool wantLeft = _leftDragLocked || HasActiveAction(current, mappings, "MouseLeft");
            bool wantRight = HasActiveAction(current, mappings, "MouseRight");
            bool wantMiddle = HasActiveAction(current, mappings, "MouseMiddle");

            if (wantLeft != _leftMouseHeld)
            {
                _leftMouseHeld = wantLeft;
                EmitMouseButton(wantLeft ? NativeMethods.MOUSEEVENTF_LEFTDOWN : NativeMethods.MOUSEEVENTF_LEFTUP);
            }
            if (wantRight != _rightMouseHeld)
            {
                _rightMouseHeld = wantRight;
                EmitMouseButton(wantRight ? NativeMethods.MOUSEEVENTF_RIGHTDOWN : NativeMethods.MOUSEEVENTF_RIGHTUP);
            }
            if (wantMiddle != _middleMouseHeld)
            {
                _middleMouseHeld = wantMiddle;
                EmitMouseButton(wantMiddle ? NativeMethods.MOUSEEVENTF_MIDDLEDOWN : NativeMethods.MOUSEEVENTF_MIDDLEUP);
            }

            foreach (var btn in current)
            {
                if (_suppressedButtons.Contains(btn) || _pendingModifierSinceMs.ContainsKey(btn)) continue;
                if (!mappings.TryGetValue(btn, out var action)) continue;

                bool isFreshPress = !_prevButtons.Contains(btn) || promotedModifiers.Contains(btn);
                if (isFreshPress && TryEmitOneShotMouseAction(action))
                    continue;

                if (isFreshPress && TryEmitSpecialOrMacroAction(action))
                    continue;

                if (action.Equals("MouseWheelUp", StringComparison.OrdinalIgnoreCase) ||
                    action.Equals("MouseWheelDown", StringComparison.OrdinalIgnoreCase))
                {
                    if (isFreshPress)
                    {
                        EmitWheelStep(action.Equals("MouseWheelUp", StringComparison.OrdinalIgnoreCase) ? 120 : -120);
                        _keyRepeatNextMs[btn] = nowMs + 280;
                    }
                    else if (_keyRepeatNextMs.TryGetValue(btn, out long nextMs) && nowMs >= nextMs)
                    {
                        EmitWheelStep(action.Equals("MouseWheelUp", StringComparison.OrdinalIgnoreCase) ? 120 : -120);
                        _keyRepeatNextMs[btn] = nowMs + 65;
                    }
                    continue;
                }

                if (action.StartsWith("Key:", StringComparison.OrdinalIgnoreCase))
                {
                    string spec = action[4..];
                    if (isFreshPress)
                    {
                        EmitKeyCombo(spec);
                        if (RepeatableKeySpecs.Contains(spec))
                            _keyRepeatNextMs[btn] = nowMs + 360;
                    }
                    else if (_keyRepeatNextMs.TryGetValue(btn, out long nextMs) && nowMs >= nextMs)
                    {
                        EmitKeyCombo(spec);
                        _keyRepeatNextMs[btn] = nowMs + 65;
                    }
                }
            }
        }
        else
        {
            ReleaseHeldMouseButtons();
            _keyRepeatNextMs.Clear();
            _pendingModifierSinceMs.Clear();
        }

        SyncPrevButtons(current);
    }

    private static bool IsHoldableAction(Dictionary<string, string> mappings, string btn)
    {
        if (!mappings.TryGetValue(btn, out var action) || string.IsNullOrEmpty(action))
            return false;
        if (action.Equals("MouseLeft", StringComparison.OrdinalIgnoreCase) ||
            action.Equals("MouseRight", StringComparison.OrdinalIgnoreCase) ||
            action.Equals("MouseMiddle", StringComparison.OrdinalIgnoreCase) ||
            action.Equals("MouseWheelUp", StringComparison.OrdinalIgnoreCase) ||
            action.Equals("MouseWheelDown", StringComparison.OrdinalIgnoreCase))
            return true;
        if (action.StartsWith("Key:", StringComparison.OrdinalIgnoreCase))
            return RepeatableKeySpecs.Contains(action[4..]);
        return false;
    }

    private void EmitKeyCombo(string spec)
    {
        if (KeyComboSink is not null) KeyComboSink(spec);
        else InputInjector.SendKeyCombo(spec);
    }

    private void EmitKeyDown(ushort vk)
    {
        if (KeyDownSink is not null) KeyDownSink(vk);
        else InputInjector.SendKeyDown(vk);
    }

    private void EmitKeyUp(ushort vk)
    {
        if (KeyUpSink is not null) KeyUpSink(vk);
        else InputInjector.SendKeyUp(vk);
    }

    private void EmitMoveMouse(int dx, int dy)
    {
        if (MoveMouseSink is not null) MoveMouseSink(dx, dy);
        else InputInjector.MoveMouse(dx, dy);
    }

    private void EmitMouseWheel(int delta, bool horizontal)
    {
        if (MouseWheelSink is not null) MouseWheelSink(delta, horizontal);
        else InputInjector.MouseWheel(delta, horizontal);
    }

    private void EmitMouseButton(uint flag)
    {
        if (MouseButtonSink is not null) MouseButtonSink(flag);
        else InputInjector.MouseButton(flag);
    }

    private void EmitDoubleClickLeft()
    {
        if (DoubleClickSink is not null) DoubleClickSink();
        else InputInjector.MouseDoubleClickLeft();
    }

    private void EmitWheelStep(int delta)
    {
        if (ExtraMouseActionSink is not null) ExtraMouseActionSink(delta > 0 ? "MouseWheelUp" : "MouseWheelDown");
        else EmitMouseWheel(delta, horizontal: false);
    }

    private bool TryEmitOneShotMouseAction(string action)
    {
        if (action.Equals("MouseDoubleClick", StringComparison.OrdinalIgnoreCase))
        {
            EmitDoubleClickLeft();
            return true;
        }
        if (action.Equals("MouseRightDoubleClick", StringComparison.OrdinalIgnoreCase))
        {
            if (ExtraMouseActionSink is not null) ExtraMouseActionSink("MouseRightDoubleClick");
            else InputInjector.MouseDoubleClickRight();
            return true;
        }
        if (action.Equals("MouseMiddleDoubleClick", StringComparison.OrdinalIgnoreCase))
        {
            if (ExtraMouseActionSink is not null) ExtraMouseActionSink("MouseMiddleDoubleClick");
            else InputInjector.MouseDoubleClickMiddle();
            return true;
        }
        if (action.Equals("MouseBack", StringComparison.OrdinalIgnoreCase))
        {
            if (ExtraMouseActionSink is not null) ExtraMouseActionSink("MouseBack");
            else
            {
                InputInjector.MouseButton(NativeMethods.MOUSEEVENTF_XDOWN, NativeMethods.XBUTTON1);
                InputInjector.MouseButton(NativeMethods.MOUSEEVENTF_XUP, NativeMethods.XBUTTON1);
            }
            return true;
        }
        if (action.Equals("MouseForward", StringComparison.OrdinalIgnoreCase))
        {
            if (ExtraMouseActionSink is not null) ExtraMouseActionSink("MouseForward");
            else
            {
                InputInjector.MouseButton(NativeMethods.MOUSEEVENTF_XDOWN, NativeMethods.XBUTTON2);
                InputInjector.MouseButton(NativeMethods.MOUSEEVENTF_XUP, NativeMethods.XBUTTON2);
            }
            return true;
        }
        if (action.StartsWith("MouseCombo:", StringComparison.OrdinalIgnoreCase))
        {
            string spec = action[11..];
            if (MouseComboSink is not null) MouseComboSink(spec);
            else InputInjector.SendMouseCombo(spec);
            return true;
        }
        return false;
    }

    private void FireSingleTapAction(string btn, Dictionary<string, string> mappings)
    {
        if (!mappings.TryGetValue(btn, out var action)) return;
        if (action.Equals("MouseLeft", StringComparison.OrdinalIgnoreCase))
        {
            EmitMouseButton(NativeMethods.MOUSEEVENTF_LEFTDOWN);
            EmitMouseButton(NativeMethods.MOUSEEVENTF_LEFTUP);
        }
        else if (action.Equals("MouseRight", StringComparison.OrdinalIgnoreCase))
        {
            EmitMouseButton(NativeMethods.MOUSEEVENTF_RIGHTDOWN);
            EmitMouseButton(NativeMethods.MOUSEEVENTF_RIGHTUP);
        }
        else if (action.Equals("MouseMiddle", StringComparison.OrdinalIgnoreCase))
        {
            EmitMouseButton(NativeMethods.MOUSEEVENTF_MIDDLEDOWN);
            EmitMouseButton(NativeMethods.MOUSEEVENTF_MIDDLEUP);
        }
        else if (action.Equals("MouseLeftHoldToggle", StringComparison.OrdinalIgnoreCase))
        {
            ToggleLeftDragLock();
            if (_leftDragLocked != _leftMouseHeld)
            {
                _leftMouseHeld = _leftDragLocked;
                EmitMouseButton(_leftDragLocked ? NativeMethods.MOUSEEVENTF_LEFTDOWN : NativeMethods.MOUSEEVENTF_LEFTUP);
            }
        }
        else if (action.Equals("MouseWheelUp", StringComparison.OrdinalIgnoreCase))
        {
            EmitWheelStep(120);
        }
        else if (action.Equals("MouseWheelDown", StringComparison.OrdinalIgnoreCase))
        {
            EmitWheelStep(-120);
        }
        else if (TryEmitOneShotMouseAction(action))
        {
            return;
        }
        else if (TryEmitSpecialOrMacroAction(action))
        {
            return;
        }
        else if (action.StartsWith("Key:", StringComparison.OrdinalIgnoreCase))
        {
            EmitKeyCombo(action[4..]);
        }
    }

    private void ToggleLeftDragLock()
    {
        _leftDragLocked = !_leftDragLocked;
        if (_config.EnableRumbleFeedback && _hub.IsConnected)
            _hub.SendRumblePulse(doublePulse: !_leftDragLocked);
        RaiseNotification(_leftDragLocked
            ? new OsdNotification("左键拖拽已锁定", "移动摇杆即可拖拽，再按一次释放", "green")
            : new OsdNotification("左键拖拽已释放", "已恢复常规光标操作", "slate"));
    }

    private bool TryEmitSpecialOrMacroAction(string action)
    {
        if (action.Equals("CyclePreset", StringComparison.OrdinalIgnoreCase))
        {
            CycleNextPresetOnLoopThread();
            return true;
        }
        if (action.Equals("SystemLockScreen", StringComparison.OrdinalIgnoreCase))
        {
            if (SystemActionSink is not null) SystemActionSink("SystemLockScreen");
            else NativeMethods.LockWorkStation();
            return true;
        }
        if (action.StartsWith("Macro:", StringComparison.OrdinalIgnoreCase))
        {
            TriggerMacro(action[6..].Trim());
            return true;
        }
        return false;
    }

    private void TriggerMacro(string macroId)
    {
        if (string.IsNullOrWhiteSpace(macroId)) return;
        if (!_activeMacros.TryGetValue(macroId, out var macro) || macro.Steps.Count == 0)
            return;

        if (RunMacrosSynchronouslyForTest)
        {
            ExecuteMacroStepsSync(macro, CancellationToken.None);
            return;
        }

        CancellationTokenSource cts;
        lock (_macroLock)
        {
            try { _macroCts?.Cancel(); } catch { }
            cts = new CancellationTokenSource();
            _macroCts = cts;
        }

        var token = cts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                for (int i = 0; i < macro.Steps.Count; i++)
                {
                    if (token.IsCancellationRequested || _disposed || !_takeoverEnabled || _pausedForGame || _selfCheckMode || _configCaptureMode)
                        break;
                    var step = macro.Steps[i];
                    if (step.Type.Equals("Delay", StringComparison.OrdinalIgnoreCase))
                    {
                        await Task.Delay(Math.Clamp(step.DelayMs, 10, 5000), token).ConfigureAwait(false);
                    }
                    else
                    {
                        var capturedStep = step;
                        EnqueueOrRun(() =>
                        {
                            if (!token.IsCancellationRequested && !_disposed && _takeoverEnabled && !_pausedForGame && !_selfCheckMode && !_configCaptureMode)
                                ExecuteSingleMacroActionStep(capturedStep);
                        });
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch { }
            finally
            {
                lock (_macroLock)
                {
                    if (ReferenceEquals(_macroCts, cts))
                        _macroCts = null;
                }
                try { cts.Dispose(); } catch { }
            }
        });
    }

    private void ExecuteMacroStepsSync(MacroDefinition macro, CancellationToken token)
    {
        for (int i = 0; i < macro.Steps.Count; i++)
        {
            if (token.IsCancellationRequested || _disposed || !_takeoverEnabled) break;
            var step = macro.Steps[i];
            if (!step.Type.Equals("Delay", StringComparison.OrdinalIgnoreCase))
                ExecuteSingleMacroActionStep(step);
        }
    }

    private void ExecuteSingleMacroActionStep(MacroStep step)
    {
        if (step.Type.Equals("Mouse", StringComparison.OrdinalIgnoreCase))
        {
            string act = step.Value;
            if (act.Equals("MouseLeft", StringComparison.OrdinalIgnoreCase))
            {
                EmitMouseButton(NativeMethods.MOUSEEVENTF_LEFTDOWN);
                EmitMouseButton(NativeMethods.MOUSEEVENTF_LEFTUP);
            }
            else if (act.Equals("MouseRight", StringComparison.OrdinalIgnoreCase))
            {
                EmitMouseButton(NativeMethods.MOUSEEVENTF_RIGHTDOWN);
                EmitMouseButton(NativeMethods.MOUSEEVENTF_RIGHTUP);
            }
            else if (act.Equals("MouseMiddle", StringComparison.OrdinalIgnoreCase))
            {
                EmitMouseButton(NativeMethods.MOUSEEVENTF_MIDDLEDOWN);
                EmitMouseButton(NativeMethods.MOUSEEVENTF_MIDDLEUP);
            }
            else if (act.Equals("MouseWheelUp", StringComparison.OrdinalIgnoreCase))
            {
                EmitWheelStep(120);
            }
            else if (act.Equals("MouseWheelDown", StringComparison.OrdinalIgnoreCase))
            {
                EmitWheelStep(-120);
            }
            else
            {
                TryEmitOneShotMouseAction(act);
            }
        }
        else if (!string.IsNullOrWhiteSpace(step.Value))
        {
            EmitKeyCombo(step.Value);
        }
    }

    private void SyncPrevButtons(HashSet<string> current)
    {
        _prevButtons.Clear();
        foreach (var b in current) _prevButtons.Add(b);
    }

    private bool HasActiveAction(HashSet<string> current, Dictionary<string, string> mappings, string targetAction)
    {
        foreach (var btn in current)
        {
            if (_suppressedButtons.Contains(btn) || _pendingModifierSinceMs.ContainsKey(btn)) continue;
            if (mappings.TryGetValue(btn, out var act) &&
                act.Equals(targetAction, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private void ReleaseHeldMouseButtons()
    {
        _leftDragLocked = false;
        if (_leftMouseHeld)
        {
            _leftMouseHeld = false;
            EmitMouseButton(NativeMethods.MOUSEEVENTF_LEFTUP);
        }
        if (_rightMouseHeld)
        {
            _rightMouseHeld = false;
            EmitMouseButton(NativeMethods.MOUSEEVENTF_RIGHTUP);
        }
        if (_middleMouseHeld)
        {
            _middleMouseHeld = false;
            EmitMouseButton(NativeMethods.MOUSEEVENTF_MIDDLEUP);
        }
        ReleaseHeldStickKeys();
    }

    private void ReleaseHeldStickKeys()
    {
        if (_heldStickVks.Count == 0) return;
        foreach (ushort vk in _heldStickVks)
            EmitKeyUp(vk);
        _heldStickVks.Clear();
    }

    public void Dispose()
    {
        _disposed = true;
        InputInjector.InputBlockedByUipi -= OnInputBlockedByUipi;
        CancelRunningMacro();
        try { _cts?.Cancel(); } catch { }
        try { _wakeEvent.Set(); } catch { }
        try { _loopThread?.Join(500); } catch { }
        ReleaseHeldMouseButtons();
        _hub.Dispose();
        _cts?.Dispose();
        _wakeEvent.Dispose();
    }
}
