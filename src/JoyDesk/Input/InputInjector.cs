using System.Runtime.InteropServices;

namespace JoyDesk.Core;

internal static class InputInjector
{
    private static long _lastUipiNotifyTickMs;

    /// <summary>
    /// Raised (throttled to once every 15s) when Win32 SendInput returns 0,
    /// typically because the foreground window is elevated (UIPI isolation).
    /// </summary>
    public static event Action? InputBlockedByUipi;

    private static uint SendInputsChecked(NativeMethods.INPUT[] inputs)
    {
        if (inputs.Length == 0) return 0;
        uint sent = NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
        if (sent == 0)
        {
            long now = Environment.TickCount64;
            long prev = Interlocked.Read(ref _lastUipiNotifyTickMs);
            if (now - prev >= 15_000 && Interlocked.CompareExchange(ref _lastUipiNotifyTickMs, now, prev) == prev)
            {
                InputBlockedByUipi?.Invoke();
            }
        }
        return sent;
    }

    public static void MoveMouse(int dx, int dy)
    {
        if (dx == 0 && dy == 0) return;
        var input = new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_MOUSE,
            U = new NativeMethods.InputUnion
            {
                mi = new NativeMethods.MOUSEINPUT
                {
                    dx = dx,
                    dy = dy,
                    dwFlags = NativeMethods.MOUSEEVENTF_MOVE
                }
            }
        };
        SendInputsChecked([input]);
    }

    public static void MouseButton(uint flag, uint mouseData = 0)
    {
        var input = new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_MOUSE,
            U = new NativeMethods.InputUnion
            {
                mi = new NativeMethods.MOUSEINPUT { dwFlags = flag, mouseData = mouseData }
            }
        };
        SendInputsChecked([input]);
    }

    public static void MouseDoubleClickLeft() => SendMouseDoubleClick(NativeMethods.MOUSEEVENTF_LEFTDOWN, NativeMethods.MOUSEEVENTF_LEFTUP);
    public static void MouseDoubleClickRight() => SendMouseDoubleClick(NativeMethods.MOUSEEVENTF_RIGHTDOWN, NativeMethods.MOUSEEVENTF_RIGHTUP);
    public static void MouseDoubleClickMiddle() => SendMouseDoubleClick(NativeMethods.MOUSEEVENTF_MIDDLEDOWN, NativeMethods.MOUSEEVENTF_MIDDLEUP);

    private static void SendMouseDoubleClick(uint downFlag, uint upFlag)
    {
        NativeMethods.INPUT Make(uint flag) => new()
        {
            type = NativeMethods.INPUT_MOUSE,
            U = new NativeMethods.InputUnion
            {
                mi = new NativeMethods.MOUSEINPUT { dwFlags = flag }
            }
        };

        SendInputsChecked([Make(downFlag), Make(upFlag)]);
        Thread.Sleep(12);
        SendInputsChecked([Make(downFlag), Make(upFlag)]);
    }

    public static void MouseWheel(int delta, bool horizontal = false)
    {
        if (delta == 0) return;
        var input = new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_MOUSE,
            U = new NativeMethods.InputUnion
            {
                mi = new NativeMethods.MOUSEINPUT
                {
                    mouseData = unchecked((uint)delta),
                    dwFlags = horizontal ? NativeMethods.MOUSEEVENTF_HWHEEL : NativeMethods.MOUSEEVENTF_WHEEL
                }
            }
        };
        SendInputsChecked([input]);
    }

    public static void SendKeyDown(ushort vk)
    {
        if (vk == 0) return;
        var input = new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_KEYBOARD,
            U = new NativeMethods.InputUnion
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wVk = vk,
                    wScan = (ushort)NativeMethods.MapVirtualKey(vk, 0),
                    dwFlags = IsExtendedKey(vk) ? NativeMethods.KEYEVENTF_EXTENDEDKEY : 0
                }
            }
        };
        SendInputsChecked([input]);
    }

    public static void SendKeyUp(ushort vk)
    {
        if (vk == 0) return;
        var input = new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_KEYBOARD,
            U = new NativeMethods.InputUnion
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wVk = vk,
                    wScan = (ushort)NativeMethods.MapVirtualKey(vk, 0),
                    dwFlags = NativeMethods.KEYEVENTF_KEYUP | (IsExtendedKey(vk) ? NativeMethods.KEYEVENTF_EXTENDEDKEY : 0)
                }
            }
        };
        SendInputsChecked([input]);
    }

    /// <summary>
    /// Splits a shortcut string such as "Ctrl+Shift+T", "Ctrl++", or "+" into individual key tokens
    /// without dropping a literal trailing '+' key.
    /// </summary>
    public static List<string> SplitComboTokens(string spec)
    {
        var tokens = new List<string>();
        if (string.IsNullOrWhiteSpace(spec)) return tokens;

        string trimmed = spec.Trim();
        if (trimmed == "+")
        {
            tokens.Add("+");
            return tokens;
        }

        int i = 0;
        while (i < trimmed.Length)
        {
            while (i < trimmed.Length && char.IsWhiteSpace(trimmed[i])) i++;
            if (i >= trimmed.Length) break;

            if (trimmed[i] == '+')
            {
                // Literal '+' key is only valid as the final token after a modifier (e.g., "Ctrl++"), never "++" or "+++".
                if (tokens.Count == 0 || i != trimmed.Length - 1)
                {
                    tokens.Clear();
                    return tokens;
                }
                tokens.Add("+");
                break;
            }

            int start = i;
            while (i < trimmed.Length && trimmed[i] != '+') i++;
            string tok = trimmed[start..i].Trim();
            if (tok.Length == 0)
            {
                tokens.Clear();
                return tokens;
            }
            tokens.Add(tok);

            if (i < trimmed.Length && trimmed[i] == '+')
            {
                i++; // consume delimiter '+'
                while (i < trimmed.Length && char.IsWhiteSpace(trimmed[i])) i++;
                if (i >= trimmed.Length)
                {
                    // Trailing dangling '+' (e.g. "Ctrl+")
                    tokens.Clear();
                    return tokens;
                }
            }
        }

        return tokens;
    }

    public static bool IsValidMouseActionToken(string token)
    {
        return token.ToUpperInvariant() switch
        {
            "MOUSELEFT" or "LEFT" or "LMB" or
            "MOUSEDOUBLECLICK" or "MOUSELEFTDOUBLECLICK" or "LEFTDOUBLE" or
            "MOUSERIGHT" or "RIGHT" or "RMB" or
            "MOUSERIGHTDOUBLECLICK" or "RIGHTDOUBLE" or
            "MOUSEMIDDLE" or "MIDDLE" or "MMB" or
            "MOUSEMIDDLEDOUBLECLICK" or "MIDDLEDOUBLE" or
            "MOUSEBACK" or "X1" or
            "MOUSEFORWARD" or "X2" or
            "MOUSEWHEELUP" or "WHEELUP" or
            "MOUSEWHEELDOWN" or "WHEELDOWN" => true,
            _ => false
        };
    }

    public static bool IsValidMouseCombo(string spec)
    {
        var parts = SplitComboTokens(spec);
        if (parts.Count == 0) return false;
        if (!IsValidMouseActionToken(parts[^1])) return false;
        for (int i = 0; i < parts.Count - 1; i++)
        {
            if (!TryMapKey(parts[i], out _))
                return false;
        }
        return true;
    }

    public static void SendMouseCombo(string spec)
    {
        var parts = SplitComboTokens(spec);
        if (parts.Count == 0) return;

        string mouseToken = parts[^1].ToUpperInvariant();
        if (!IsValidMouseActionToken(mouseToken)) return;

        var modVks = new List<ushort>(Math.Max(0, parts.Count - 1));
        for (int i = 0; i < parts.Count - 1; i++)
        {
            if (!TryMapKey(parts[i], out ushort vk))
                return;
            modVks.Add(vk);
        }

        var downInputs = new List<NativeMethods.INPUT>(modVks.Count + 2);
        for (int i = 0; i < modVks.Count; i++)
        {
            ushort vk = modVks[i];
            downInputs.Add(new NativeMethods.INPUT
            {
                type = NativeMethods.INPUT_KEYBOARD,
                U = new NativeMethods.InputUnion
                {
                    ki = new NativeMethods.KEYBDINPUT
                    {
                        wVk = vk,
                        wScan = (ushort)NativeMethods.MapVirtualKey(vk, 0),
                        dwFlags = IsExtendedKey(vk) ? NativeMethods.KEYEVENTF_EXTENDEDKEY : 0
                    }
                }
            });
        }

        static NativeMethods.INPUT MakeMouse(uint flags, uint data = 0) => new()
        {
            type = NativeMethods.INPUT_MOUSE,
            U = new NativeMethods.InputUnion
            {
                mi = new NativeMethods.MOUSEINPUT { dwFlags = flags, mouseData = data }
            }
        };

        if (downInputs.Count > 0)
            SendInputsChecked(downInputs.ToArray());

        switch (mouseToken)
        {
            case "MOUSELEFT" or "LEFT" or "LMB":
                SendInputsChecked([MakeMouse(NativeMethods.MOUSEEVENTF_LEFTDOWN), MakeMouse(NativeMethods.MOUSEEVENTF_LEFTUP)]);
                break;
            case "MOUSEDOUBLECLICK" or "MOUSELEFTDOUBLECLICK" or "LEFTDOUBLE":
                SendMouseDoubleClick(NativeMethods.MOUSEEVENTF_LEFTDOWN, NativeMethods.MOUSEEVENTF_LEFTUP);
                break;
            case "MOUSERIGHT" or "RIGHT" or "RMB":
                SendInputsChecked([MakeMouse(NativeMethods.MOUSEEVENTF_RIGHTDOWN), MakeMouse(NativeMethods.MOUSEEVENTF_RIGHTUP)]);
                break;
            case "MOUSERIGHTDOUBLECLICK" or "RIGHTDOUBLE":
                SendMouseDoubleClick(NativeMethods.MOUSEEVENTF_RIGHTDOWN, NativeMethods.MOUSEEVENTF_RIGHTUP);
                break;
            case "MOUSEMIDDLE" or "MIDDLE" or "MMB":
                SendInputsChecked([MakeMouse(NativeMethods.MOUSEEVENTF_MIDDLEDOWN), MakeMouse(NativeMethods.MOUSEEVENTF_MIDDLEUP)]);
                break;
            case "MOUSEMIDDLEDOUBLECLICK" or "MIDDLEDOUBLE":
                SendMouseDoubleClick(NativeMethods.MOUSEEVENTF_MIDDLEDOWN, NativeMethods.MOUSEEVENTF_MIDDLEUP);
                break;
            case "MOUSEBACK" or "X1":
                SendInputsChecked([MakeMouse(NativeMethods.MOUSEEVENTF_XDOWN, NativeMethods.XBUTTON1), MakeMouse(NativeMethods.MOUSEEVENTF_XUP, NativeMethods.XBUTTON1)]);
                break;
            case "MOUSEFORWARD" or "X2":
                SendInputsChecked([MakeMouse(NativeMethods.MOUSEEVENTF_XDOWN, NativeMethods.XBUTTON2), MakeMouse(NativeMethods.MOUSEEVENTF_XUP, NativeMethods.XBUTTON2)]);
                break;
            case "MOUSEWHEELUP" or "WHEELUP":
                SendInputsChecked([MakeMouse(NativeMethods.MOUSEEVENTF_WHEEL, 120)]);
                break;
            case "MOUSEWHEELDOWN" or "WHEELDOWN":
                SendInputsChecked([MakeMouse(NativeMethods.MOUSEEVENTF_WHEEL, unchecked((uint)-120))]);
                break;
        }

        if (modVks.Count > 0)
        {
            var upInputs = new NativeMethods.INPUT[modVks.Count];
            for (int i = modVks.Count - 1, j = 0; i >= 0; i--, j++)
            {
                ushort vk = modVks[i];
                upInputs[j] = new NativeMethods.INPUT
                {
                    type = NativeMethods.INPUT_KEYBOARD,
                    U = new NativeMethods.InputUnion
                    {
                        ki = new NativeMethods.KEYBDINPUT
                        {
                            wVk = vk,
                            wScan = (ushort)NativeMethods.MapVirtualKey(vk, 0),
                            dwFlags = NativeMethods.KEYEVENTF_KEYUP | (IsExtendedKey(vk) ? NativeMethods.KEYEVENTF_EXTENDEDKEY : 0)
                        }
                    }
                };
            }
            SendInputsChecked(upInputs);
        }
    }

    public static bool IsValidKeyCombo(string spec)
    {
        var parts = SplitComboTokens(spec);
        if (parts.Count == 0) return false;
        foreach (var part in parts)
        {
            if (!TryMapKey(part, out _))
                return false;
        }
        return true;
    }

    public static void SendKeyCombo(string spec)
    {
        var parts = SplitComboTokens(spec);
        if (parts.Count == 0) return;

        var vks = new List<ushort>(parts.Count);
        foreach (var part in parts)
        {
            // Abort entire combo if any segment is invalid (never emit orphaned modifier keys)
            if (!TryMapKey(part, out ushort vk))
                return;
            vks.Add(vk);
        }
        if (vks.Count == 0) return;

        var downInputs = new NativeMethods.INPUT[vks.Count];
        var upInputs = new NativeMethods.INPUT[vks.Count];
        for (int i = 0; i < vks.Count; i++)
        {
            ushort vk = vks[i];
            ushort scan = (ushort)NativeMethods.MapVirtualKey(vk, 0);
            uint ext = IsExtendedKey(vk) ? NativeMethods.KEYEVENTF_EXTENDEDKEY : 0;
            downInputs[i] = new NativeMethods.INPUT
            {
                type = NativeMethods.INPUT_KEYBOARD,
                U = new NativeMethods.InputUnion
                {
                    ki = new NativeMethods.KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = ext }
                }
            };
            upInputs[vks.Count - 1 - i] = new NativeMethods.INPUT
            {
                type = NativeMethods.INPUT_KEYBOARD,
                U = new NativeMethods.InputUnion
                {
                    ki = new NativeMethods.KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = NativeMethods.KEYEVENTF_KEYUP | ext }
                }
            };
        }

        // Two-phase down -> 6ms settle -> up prevents Electron/RDP/system hotkeys from dropping 0ms batched events
        SendInputsChecked(downInputs);
        if (vks.Count > 1) Thread.Sleep(6);
        SendInputsChecked(upInputs);
    }

    private static bool IsExtendedKey(ushort vk) => vk is
        0x21 or 0x22 or 0x23 or 0x24 or // PageUp, PageDown, End, Home
        0x25 or 0x26 or 0x27 or 0x28 or // Left, Up, Right, Down
        0x2C or 0x2D or 0x2E or 0x5B or 0x5C or 0x5D or // PrintScreen, Insert, Delete, LWin, RWin, Apps
        0x6F or // NumPad Divide
        0xA6 or 0xA7 or 0xAD or 0xAE or 0xAF or // Browser & Volume keys
        0xB0 or 0xB1 or 0xB2 or 0xB3;   // Media Next, Prev, Stop, Play/Pause

    public static bool TryMapKey(string name, out ushort vk)
    {
        vk = name.ToUpperInvariant() switch
        {
            "CTRL" or "CONTROL" => 0x11,
            "ALT" => 0x12,
            "SHIFT" => 0x10,
            "WIN" or "LWIN" => 0x5B,
            "RWIN" => 0x5C,
            "APPS" or "MENU" => 0x5D,
            "ENTER" or "RETURN" => 0x0D,
            "ESC" or "ESCAPE" => 0x1B,
            "TAB" => 0x09,
            "SPACE" => 0x20,
            "BACKSPACE" or "BACK" => 0x08,
            "DELETE" or "DEL" => 0x2E,
            "INSERT" or "INS" => 0x2D,
            "PRINTSCREEN" or "PRTSC" => 0x2C,
            "CAPSLOCK" or "CAPITAL" => 0x14,
            "LCTRL" or "LEFTCTRL" or "LCONTROL" or "LEFTCONTROL" => 0xA2,
            "RCTRL" or "RIGHTCTRL" or "RCONTROL" or "RIGHTCONTROL" => 0xA3,
            "LSHIFT" or "LEFTSHIFT" => 0xA0,
            "RSHIFT" or "RIGHTSHIFT" => 0xA1,
            "LALT" or "LEFTALT" or "LMENU" or "LEFTMENU" => 0xA4,
            "RALT" or "RIGHTALT" or "RMENU" or "RIGHTMENU" => 0xA5,
            "NUMLOCK" => 0x90,
            "SCROLLLOCK" or "SCROLL" => 0x91,
            "PAUSE" => 0x13,
            "UP" => 0x26,
            "DOWN" => 0x28,
            "LEFT" => 0x25,
            "RIGHT" => 0x27,
            "PGUP" or "PAGEUP" => 0x21,
            "PGDN" or "PAGEDOWN" => 0x22,
            "HOME" => 0x24,
            "END" => 0x23,
            "BROWSERBACK" => 0xA6,
            "BROWSERFORWARD" => 0xA7,
            "VOLUMEUP" => 0xAF,
            "VOLUMEDOWN" => 0xAE,
            "VOLUMEMUTE" => 0xAD,
            "MEDIANEXTTRACK" or "MEDIANEXT" => 0xB0,
            "MEDIAPREVTRACK" or "MEDIAPREV" => 0xB1,
            "MEDIASTOP" => 0xB2,
            "MEDIAPLAYPAUSE" => 0xB3,
            "OEMPLUS" or "PLUS" or "=" or "+" => 0xBB,
            "OEMMINUS" or "MINUS" or "-" => 0xBD,
            "OEMPERIOD" or "PERIOD" or "." => 0xBE,
            "OEMCOMMA" or "COMMA" or "," => 0xBC,
            "OEM2" or "SLASH" or "/" => 0xBF,
            "OEM1" or "SEMICOLON" or ";" => 0xBA,
            "OEM4" or "[" => 0xDB,
            "OEM5" or "BACKSLASH" or "\\" => 0xDC,
            "OEM6" or "]" => 0xDD,
            "OEM7" or "QUOTE" or "'" => 0xDE,
            "OEM3" or "`" => 0xC0,
            "NUMPAD0" => 0x60, "NUMPAD1" => 0x61, "NUMPAD2" => 0x62, "NUMPAD3" => 0x63, "NUMPAD4" => 0x64,
            "NUMPAD5" => 0x65, "NUMPAD6" => 0x66, "NUMPAD7" => 0x67, "NUMPAD8" => 0x68, "NUMPAD9" => 0x69,
            "MULTIPLY" or "NUMPADMULTIPLY" => 0x6A,
            "ADD" or "NUMPADADD" => 0x6B,
            "SUBTRACT" or "NUMPADSUBTRACT" => 0x6D,
            "DECIMAL" or "NUMPADDECIMAL" => 0x6E,
            "DIVIDE" or "NUMPADDIVIDE" => 0x6F,
            "F1" => 0x70, "F2" => 0x71, "F3" => 0x72, "F4" => 0x73,
            "F5" => 0x74, "F6" => 0x75, "F7" => 0x76, "F8" => 0x77,
            "F9" => 0x78, "F10" => 0x79, "F11" => 0x7A, "F12" => 0x7B,
            "F13" => 0x7C, "F14" => 0x7D, "F15" => 0x7E, "F16" => 0x7F,
            "F17" => 0x80, "F18" => 0x81, "F19" => 0x82, "F20" => 0x83,
            "F21" => 0x84, "F22" => 0x85, "F23" => 0x86, "F24" => 0x87,
            _ => name.Length == 1 && char.IsLetterOrDigit(name[0]) ? (ushort)char.ToUpperInvariant(name[0]) : (ushort)0
        };
        return vk != 0;
    }
}
