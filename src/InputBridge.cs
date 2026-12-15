using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace VibeRemote {
    public enum RadialKey {
        Menu = 1,
        Home = 2,
        Up = 4,
        Right = 8,
        Down = 16,
        Left = 32,
        Escape = 64
    }

    public static class InputBridge {
        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")]
        static extern uint MapVirtualKey(uint uCode, uint uMapType);
        [DllImport("user32.dll", SetLastError = true)]
        static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        const uint INPUT_KEYBOARD = 1;
        const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        const uint KEYEVENTF_KEYUP = 0x0002;

        [StructLayout(LayoutKind.Sequential)]
        struct INPUT {
            public uint type;
            public InputUnion U;
        }

        [StructLayout(LayoutKind.Explicit)]
        struct InputUnion {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MOUSEINPUT {
            public int dx, dy;
            public uint mouseData, dwFlags, time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct HARDWAREINPUT {
            public uint uMsg;
            public ushort wParamL, wParamH;
        }

        public static string GetForegroundProcessName() {
            try {
                IntPtr hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return "";
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0) return "";
                using (var proc = Process.GetProcessById((int)pid)) {
                    return proc.ProcessName ?? "";
                }
            } catch {
                return "";
            }
        }

        public static bool IsModifierVk(ushort vk) {
            return vk == 0xA0 || vk == 0xA1 || vk == 0x10 || // Shift
                   vk == 0xA2 || vk == 0xA3 || vk == 0x11 || // Ctrl
                   vk == 0xA4 || vk == 0xA5 || vk == 0x12 || // Alt
                   vk == 0x5B || vk == 0x5C;                 // Win
        }

        public static string VkToConfigToken(ushort vk) {
            switch (vk) {
                case 0xA2: case 0x11: return "LCTRL";
                case 0xA3: return "RCTRL";
                case 0xA0: case 0x10: return "LSHIFT";
                case 0xA1: return "RSHIFT";
                case 0xA4: case 0x12: return "LALT";
                case 0xA5: return "RALT";
                case 0x5B: return "LWIN";
                case 0x5C: return "RWIN";
                case 0x0D: return "ENTER";
                case 0x1B: return "ESC";
                case 0x20: return "SPACE";
                case 0x09: return "TAB";
                case 0x08: return "BACKSPACE";
                case 0x2E: return "DELETE";
                case 0x2D: return "INSERT";
                case 0x24: return "HOME";
                case 0x23: return "END";
                case 0x21: return "PGUP";
                case 0x22: return "PGDN";
                case 0x2C: return "PRINTSCREEN";
                case 0x13: return "PAUSE";
                case 0x14: return "CAPSLOCK";
                case 0x26: return "UP";
                case 0x28: return "DOWN";
                case 0x25: return "LEFT";
                case 0x27: return "RIGHT";
                case 0xBC: return "COMMA";
                case 0xBE: return "PERIOD";
                case 0xBD: return "MINUS";
                case 0xBB: return "EQUALS";
                case 0xDB: return "LBRACKET";
                case 0xDD: return "RBRACKET";
                case 0xDC: return "BACKSLASH";
                case 0xBA: return "SEMICOLON";
                case 0xDE: return "QUOTE";
                case 0xBF: return "SLASH";
                case 0xC0: return "GRAVE";
                case 0x6A: return "NUMMUL";
                case 0x6B: return "NUMADD";
                case 0x6D: return "NUMSUB";
                case 0x6E: return "NUMDEC";
                case 0x6F: return "NUMDIV";
            }
            if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
            if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F);
            if (vk >= 0x60 && vk <= 0x69) return "NUM" + (vk - 0x60);
            return "0x" + vk.ToString("X2");
        }

        public static string FormatTokenForDisplay(string token) {
            if (string.IsNullOrEmpty(token)) return "";
            string k = token.Trim().ToUpperInvariant();
            if (k == "LCTRL" || k == "RCTRL" || k == "CTRL") return "Ctrl";
            if (k == "LSHIFT" || k == "RSHIFT" || k == "SHIFT") return "Shift";
            if (k == "LALT" || k == "RALT" || k == "ALT") return "Alt";
            if (k == "LWIN" || k == "RWIN" || k == "WIN") return "Win";
            if (k == "ENTER" || k == "RETURN") return "Enter";
            if (k == "ESC" || k == "ESCAPE") return "Esc";
            if (k == "SPACE") return "Space";
            if (k == "TAB") return "Tab";
            if (k == "BACKSPACE") return "Bksp";
            if (k == "DELETE" || k == "DEL") return "Del";
            if (k == "INSERT") return "Ins";
            if (k == "HOME") return "Home";
            if (k == "END") return "End";
            if (k == "PGUP") return "PgUp";
            if (k == "PGDN") return "PgDn";
            if (k == "PRINTSCREEN") return "PrtSc";
            if (k == "PAUSE") return "Pause";
            if (k == "CAPSLOCK") return "Caps";
            if (k == "UP") return "↑";
            if (k == "DOWN") return "↓";
            if (k == "LEFT") return "←";
            if (k == "RIGHT") return "→";
            if (k == "COMMA") return ",";
            if (k == "PERIOD") return ".";
            if (k == "MINUS") return "-";
            if (k == "EQUALS") return "=";
            if (k == "LBRACKET") return "[";
            if (k == "RBRACKET") return "]";
            if (k == "BACKSLASH") return "\\";
            if (k == "SEMICOLON") return ";";
            if (k == "QUOTE") return "'";
            if (k == "SLASH") return "/";
            if (k == "GRAVE") return "`";
            if (k == "NUMMUL") return "Num*";
            if (k == "NUMADD") return "Num+";
            if (k == "NUMSUB") return "Num-";
            if (k == "NUMDEC") return "Num.";
            if (k == "NUMDIV") return "Num/";
            return token.Trim();
        }

        public static string FormatComboForDisplay(string combo) {
            if (string.IsNullOrEmpty(combo)) return "";
            string[] parts = combo.Split(new char[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++) {
                parts[i] = FormatTokenForDisplay(parts[i]);
            }
            return string.Join(" + ", parts);
        }

        public static string BuildComboFromModifiersAndKey(ICollection<ushort> modifiers, ushort mainVk) {
            var tokens = new List<string>();
            // Canonical modifier order: Ctrl -> Shift -> Alt -> Win
            AddIfPresent(tokens, modifiers, 0xA2, 0xA3);
            AddIfPresent(tokens, modifiers, 0xA0, 0xA1);
            AddIfPresent(tokens, modifiers, 0xA4, 0xA5);
            AddIfPresent(tokens, modifiers, 0x5B, 0x5C);
            if (mainVk != 0) {
                string mainTok = VkToConfigToken(mainVk);
                if (!tokens.Contains(mainTok)) tokens.Add(mainTok);
            }
            return string.Join("+", tokens.ToArray());
        }

        private static void AddIfPresent(List<string> tokens, ICollection<ushort> mods, ushort leftVk, ushort rightVk) {
            if (mods == null) return;
            if (mods.Contains(leftVk)) tokens.Add(VkToConfigToken(leftVk));
            else if (mods.Contains(rightVk)) tokens.Add(VkToConfigToken(rightVk));
        }

        public static ushort[] ParseCombo(string combo) {
            if (string.IsNullOrEmpty(combo)) return new ushort[0];
            string[] parts = combo.Split(new char[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            var list = new List<ushort>();
            for (int i = 0; i < parts.Length; i++) {
                ushort vk = ParseSingleKey(parts[i].Trim());
                if (vk != 0) list.Add(vk);
            }
            return list.ToArray();
        }

        static ushort ParseSingleKey(string token) {
            string k = token.ToUpperInvariant();
            if (k == "CTRL" || k == "LCTRL") return 0xA2;
            if (k == "RCTRL") return 0xA3;
            if (k == "SHIFT" || k == "LSHIFT") return 0xA0;
            if (k == "RSHIFT") return 0xA1;
            if (k == "ALT" || k == "LALT") return 0xA4;
            if (k == "RALT") return 0xA5;
            if (k == "WIN" || k == "LWIN") return 0x5B;
            if (k == "RWIN") return 0x5C;
            if (k == "ENTER" || k == "RETURN") return 0x0D;
            if (k == "ESC" || k == "ESCAPE") return 0x1B;
            if (k == "SPACE") return 0x20;
            if (k == "TAB") return 0x09;
            if (k == "BACKSPACE" || k == "BKSP") return 0x08;
            if (k == "DELETE" || k == "DEL") return 0x2E;
            if (k == "INSERT" || k == "INS") return 0x2D;
            if (k == "HOME") return 0x24;
            if (k == "END") return 0x23;
            if (k == "PGUP") return 0x21;
            if (k == "PGDN") return 0x22;
            if (k == "PRINTSCREEN" || k == "PRTSC") return 0x2C;
            if (k == "PAUSE") return 0x13;
            if (k == "CAPSLOCK" || k == "CAPS") return 0x14;
            if (k == "COMMA" || k == ",") return 0xBC;
            if (k == "PERIOD" || k == ".") return 0xBE;
            if (k == "MINUS" || k == "-") return 0xBD;
            if (k == "EQUALS" || k == "=") return 0xBB;
            if (k == "LBRACKET" || k == "[") return 0xDB;
            if (k == "RBRACKET" || k == "]") return 0xDD;
            if (k == "BACKSLASH" || k == "\\") return 0xDC;
            if (k == "SEMICOLON" || k == ";") return 0xBA;
            if (k == "QUOTE" || k == "'") return 0xDE;
            if (k == "SLASH" || k == "/") return 0xBF;
            if (k == "GRAVE" || k == "`") return 0xC0;
            if (k == "NUMMUL") return 0x6A;
            if (k == "NUMADD") return 0x6B;
            if (k == "NUMSUB") return 0x6D;
            if (k == "NUMDEC") return 0x6E;
            if (k == "NUMDIV") return 0x6F;
            if (k == "UP") return 0x26;
            if (k == "DOWN") return 0x28;
            if (k == "LEFT") return 0x25;
            if (k == "RIGHT") return 0x27;
            if (k.Length == 1 && k[0] >= 'A' && k[0] <= 'Z') return (ushort)k[0];
            if (k.Length == 1 && k[0] >= '0' && k[0] <= '9') return (ushort)k[0];
            if (k.StartsWith("NUM") && k.Length == 4 && k[3] >= '0' && k[3] <= '9') {
                return (ushort)(0x60 + (k[3] - '0'));
            }
            if (k.StartsWith("F")) {
                int fn;
                if (int.TryParse(k.Substring(1), out fn) && fn >= 1 && fn <= 24) {
                    return (ushort)(0x6F + fn);
                }
            }
            if (k.StartsWith("0X")) {
                ushort hex;
                if (ushort.TryParse(k.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out hex)) {
                    return hex;
                }
            }
            Console.WriteLine("[INPUT] Unknown key token: " + token);
            return 0;
        }

        static bool IsExtendedKey(ushort vk) {
            return vk == 0xA3 || vk == 0xA5 || vk == 0x5B || vk == 0x5C ||
                   vk == 0x6F || (vk >= 0x21 && vk <= 0x2E);
        }

        static void SendKeyEvent(ushort vk, bool keyUp) {
            var input = new INPUT();
            input.type = INPUT_KEYBOARD;
            input.U.ki.wVk = vk;
            input.U.ki.wScan = (ushort)MapVirtualKey(vk, 0);
            uint flags = keyUp ? KEYEVENTF_KEYUP : 0;
            if (IsExtendedKey(vk)) flags |= KEYEVENTF_EXTENDEDKEY;
            input.U.ki.dwFlags = flags;
            input.U.ki.dwExtraInfo = UIntPtr.Zero;
            uint sent = SendInput(1, new INPUT[] { input }, Marshal.SizeOf(typeof(INPUT)));
            if (sent == 0) {
                Console.WriteLine("[INPUT] SendInput failed err=" + Marshal.GetLastWin32Error());
            }
        }

        public static void SendSingleKey(ushort vk, bool keyUp) {
            SendKeyEvent(vk, keyUp);
        }

        public static void SendComboDown(ushort[] vks) {
            if (vks == null || vks.Length == 0) return;
            for (int i = 0; i < vks.Length; i++) {
                SendKeyEvent(vks[i], false);
                Thread.Sleep(12);
            }
        }

        public static void SendComboUp(ushort[] vks) {
            if (vks == null || vks.Length == 0) return;
            for (int i = vks.Length - 1; i >= 0; i--) {
                SendKeyEvent(vks[i], true);
                Thread.Sleep(12);
            }
        }

        public static void SendComboTap(ushort[] vks) {
            if (vks == null || vks.Length == 0) return;
            SendComboDown(vks);
            Thread.Sleep(25);
            SendComboUp(vks);
        }
    }

    // Low-level keyboard hook handling:
    //  1) Slot hotkey recording (single keys + modifier combos, arrow cancels)
    //  2) Radial wheel Menu/Home/Arrow/Esc key routing with de-repeated down/up transitions
    //  3) Custom keymap bindings (e.g. Power -> Backspace)
    //  4) Foreground-scoped voice F5 suppression
    public class RemoteKeyboardHook {
        delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll")]
        static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")]
        static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
        [DllImport("user32.dll")]
        static extern bool TranslateMessage(ref MSG lpMsg);
        [DllImport("user32.dll")]
        static extern IntPtr DispatchMessage(ref MSG lpMsg);
        [DllImport("user32.dll")]
        static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")]
        static extern IntPtr GetModuleHandle(string lpModuleName);
        [DllImport("kernel32.dll")]
        static extern uint GetCurrentThreadId();

        [StructLayout(LayoutKind.Sequential)]
        struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam; public IntPtr lParam; public uint time; public int ptX; public int ptY; }

        [StructLayout(LayoutKind.Sequential)]
        struct KBDLLHOOKSTRUCT {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        class CompiledBinding {
            public int Vk;
            public int ScanCode;
            public ushort[] Combo;
        }

        const int WH_KEYBOARD_LL = 13;
        const int WM_KEYDOWN = 0x0100;
        const int WM_KEYUP = 0x0101;
        const int WM_SYSKEYDOWN = 0x0104;
        const int WM_SYSKEYUP = 0x0105;
        const uint WM_QUIT = 0x0012;
        const uint LLKHF_INJECTED = 0x10;
        const uint LLKHF_LOWER_IL_INJECTED = 0x02;

        private readonly int swallowVk;
        private readonly Func<bool> shouldSwallowVoiceKey;
        private readonly bool swallowPowerKey;
        private readonly int swallowPowerScanCode;
        private readonly RadialMenuConfig radialCfg;
        private readonly Func<bool> isRadialOpen;
        private readonly Func<bool> isRecordingSlot;
        private readonly Action<RadialKey, bool> onRadialKey;
        private readonly Action<string> onRecordPreview;
        private readonly Action<string> onRecordCaptured;
        private readonly Action onRecordCancelled;
        private readonly Action onRecordAbortClose;
        private readonly bool debugKeys;
        private readonly List<CompiledBinding> keyBindings = new List<CompiledBinding>();
        private readonly Action<ushort[], bool> onMappedKey;

        // Hook-thread-only state (no locking needed inside HookCallback)
        private int heldRadialMask;
        private bool wasRecordingNow;
        private readonly HashSet<ushort> recHeldMods = new HashSet<ushort>();
        private readonly HashSet<ushort> swallowedUntilUp = new HashSet<ushort>();
        private ushort recLastStandaloneMod;
        private bool recCapturedInChord;

        private HookProc procDelegate;
        private volatile IntPtr hookHandle = IntPtr.Zero;
        private uint pumpThreadId;
        private Thread pumpThread;

        public RemoteKeyboardHook(
            int swallowVoiceHidVk,
            Func<bool> swallowPredicate,
            bool blockPowerKey,
            int powerScanCode,
            KeyMapConfig keymap,
            RadialMenuConfig radialConfig,
            Func<bool> radialOpenCheck,
            Func<bool> recordingSlotCheck,
            Action<RadialKey, bool> radialKeyCallback,
            Action<string> recordPreviewCallback,
            Action<string> recordCapturedCallback,
            Action recordCancelledCallback,
            Action recordAbortCloseCallback,
            bool debugKeysMode,
            Action<ushort[], bool> mappedKeyCallback) {
            swallowVk = swallowVoiceHidVk;
            shouldSwallowVoiceKey = swallowPredicate;
            swallowPowerKey = blockPowerKey;
            swallowPowerScanCode = powerScanCode;
            radialCfg = radialConfig;
            isRadialOpen = radialOpenCheck;
            isRecordingSlot = recordingSlotCheck;
            onRadialKey = radialKeyCallback;
            onRecordPreview = recordPreviewCallback;
            onRecordCaptured = recordCapturedCallback;
            onRecordCancelled = recordCancelledCallback;
            onRecordAbortClose = recordAbortCloseCallback;
            debugKeys = debugKeysMode;
            onMappedKey = mappedKeyCallback;

            if (keymap != null && keymap.enabled && keymap.bindings != null) {
                for (int i = 0; i < keymap.bindings.Length; i++) {
                    var b = keymap.bindings[i];
                    if (b != null && b.vk > 0 && !string.IsNullOrEmpty(b.hotkey)) {
                        ushort[] combo = InputBridge.ParseCombo(b.hotkey);
                        if (combo.Length > 0) {
                            keyBindings.Add(new CompiledBinding {
                                Vk = b.vk,
                                ScanCode = b.scanCode,
                                Combo = combo
                            });
                        }
                    }
                }
            }
        }

        public void Start() {
            procDelegate = HookCallback;
            pumpThread = new Thread(() => {
                pumpThreadId = GetCurrentThreadId();
                hookHandle = SetWindowsHookEx(WH_KEYBOARD_LL, procDelegate, GetModuleHandle(null), 0);
                if (hookHandle == IntPtr.Zero) {
                    Console.WriteLine("[HOOK] SetWindowsHookEx failed err=" + Marshal.GetLastWin32Error());
                    return;
                }
                Console.WriteLine("[HOOK] Keyboard hook active (swallow VK=" + swallowVk +
                                  (swallowPowerKey ? ", blockPower=true(scan=0x" + swallowPowerScanCode.ToString("X2") + ")" : "") +
                                  (radialCfg != null && radialCfg.enabled && radialCfg.wheels != null
                                      ? ", radialWheels=" + radialCfg.wheels.Length : "") +
                                  (keyBindings.Count > 0 ? ", keymap bindings=" + keyBindings.Count : "") + ")");
                MSG msg;
                while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) {
                    TranslateMessage(ref msg);
                    DispatchMessage(ref msg);
                }
                if (hookHandle != IntPtr.Zero) {
                    UnhookWindowsHookEx(hookHandle);
                    hookHandle = IntPtr.Zero;
                }
            });
            pumpThread.IsBackground = true;
            pumpThread.Name = "kbd-hook";
            pumpThread.Start();
        }

        public void Stop() {
            if (hookHandle != IntPtr.Zero) {
                UnhookWindowsHookEx(hookHandle);
                hookHandle = IntPtr.Zero;
            }
            if (pumpThreadId != 0) {
                PostThreadMessage(pumpThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam) {
            if (nCode >= 0) {
                var k = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                bool injected = (k.flags & (LLKHF_INJECTED | LLKHF_LOWER_IL_INJECTED)) != 0;
                if (!injected) {
                    int msg = wParam.ToInt32();
                    bool isDown = (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN);
                    bool isUp = (msg == WM_KEYUP || msg == WM_SYSKEYUP);
                    ushort vk = (ushort)k.vkCode;

                    if (debugKeys && (isDown || isUp)) {
                        Console.WriteLine("[KEY] " + (isDown ? "DOWN" : "UP  ") +
                                          " vk=0x" + k.vkCode.ToString("X2") + " (" + k.vkCode + ")" +
                                          " scan=0x" + k.scanCode.ToString("X2") +
                                          " flags=0x" + k.flags.ToString("X2"));
                    }

                    // Swallow trailing KeyUps of keys that were consumed during slot recording
                    if (isUp && swallowedUntilUp.Remove(vk)) {
                        recHeldMods.Remove(vk);
                        return (IntPtr)1;
                    }

                    // 1. Slot Hotkey Recording Mode (captures keyboard single keys & combos)
                    bool recordingNow = (isRecordingSlot != null && isRecordingSlot());
                    if (recordingNow && !wasRecordingNow) {
                        recHeldMods.Clear();
                        recLastStandaloneMod = 0;
                        recCapturedInChord = false;
                    }
                    wasRecordingNow = recordingNow;
                    if (recordingNow && (isDown || isUp)) {
                        return HandleRecordingKey(vk, (int)k.scanCode, isDown, isUp);
                    }

                    // 2. Radial Wheel controls (global while VibeRemote runs)
                    bool radialEnabled = (radialCfg != null && radialCfg.enabled);
                    if (radialEnabled && (isDown || isUp)) {
                        int vkInt = (int)vk;
                        bool openNow = (isRadialOpen != null && isRadialOpen());

                        // Menu key (toggle open / close / long-press add wheel)
                        if (radialCfg.toggleVk > 0 && vkInt == radialCfg.toggleVk) {
                            return HandleRadialKeyEdge(RadialKey.Menu, isDown, isUp);
                        }

                        // Home key (when open: short=next wheel, long 3s=toggle edit mode; when closed: swallow)
                        if (radialCfg.nextWheelVk > 0 && vkInt == radialCfg.nextWheelVk) {
                            if (openNow || radialCfg.swallowNextWheelWhenClosed || (heldRadialMask & (int)RadialKey.Home) != 0) {
                                if (openNow || (heldRadialMask & (int)RadialKey.Home) != 0) {
                                    return HandleRadialKeyEdge(RadialKey.Home, isDown, isUp);
                                }
                                return (IntPtr)1;
                            }
                        }

                        // Arrow keys (only intercepted while radial wheel is open, or finishing release)
                        RadialKey arrowKey = 0;
                        if (vkInt == 0x26) arrowKey = RadialKey.Up;
                        else if (vkInt == 0x27) arrowKey = RadialKey.Right;
                        else if (vkInt == 0x28) arrowKey = RadialKey.Down;
                        else if (vkInt == 0x25) arrowKey = RadialKey.Left;

                        if (arrowKey != 0) {
                            bool wasHeld = (heldRadialMask & (int)arrowKey) != 0;
                            if (openNow || wasHeld) {
                                return HandleRadialKeyEdge(arrowKey, isDown, isUp);
                            }
                        }

                        // Esc closes radial wheel when open (not recording)
                        if (vkInt == 0x1B && (openNow || (heldRadialMask & (int)RadialKey.Escape) != 0)) {
                            return HandleRadialKeyEdge(RadialKey.Escape, isDown, isUp);
                        }
                    }

                    // 3. Explicit keymap bindings (e.g. Power -> Backspace)
                    if (isDown || isUp) {
                        for (int i = 0; i < keyBindings.Count; i++) {
                            var kb = keyBindings[i];
                            if ((int)vk == kb.Vk && (kb.ScanCode <= 0 || (int)k.scanCode == kb.ScanCode)) {
                                if (onMappedKey != null) onMappedKey(kb.Combo, isDown);
                                return (IntPtr)1;
                            }
                        }
                    }

                    // 4. Fallback remote power key block (if keymap disabled)
                    if (swallowPowerKey && vk == 0xFF) {
                        bool scanMatch = (swallowPowerScanCode <= 0) || ((int)k.scanCode == swallowPowerScanCode);
                        if (scanMatch) {
                            if (isDown) Console.WriteLine("[HOOK] Blocked remote power key (vk=0xFF, scan=0x" + k.scanCode.ToString("X2") + ")");
                            return (IntPtr)1;
                        }
                    }

                    // 5. Voice button stray HID F5 suppression (scoped to configured apps)
                    if (swallowVk > 0 && (int)vk == swallowVk) {
                        bool shouldSwallow = (shouldSwallowVoiceKey == null) || shouldSwallowVoiceKey();
                        if (shouldSwallow) {
                            if (debugKeys && isDown) Console.WriteLine("[HOOK] Swallowed voice HID key VK=0x" + k.vkCode.ToString("X2"));
                            return (IntPtr)1;
                        }
                    }
                }
            }
            return CallNextHookEx(hookHandle, nCode, wParam, lParam);
        }

        private IntPtr HandleRadialKeyEdge(RadialKey key, bool isDown, bool isUp) {
            int bit = (int)key;
            if (isDown) {
                if ((heldRadialMask & bit) == 0) {
                    heldRadialMask |= bit;
                    if (onRadialKey != null) onRadialKey(key, true);
                }
            } else if (isUp) {
                if ((heldRadialMask & bit) != 0) {
                    heldRadialMask &= ~bit;
                    if (onRadialKey != null) onRadialKey(key, false);
                }
            }
            return (IntPtr)1;
        }

        private IntPtr HandleRecordingKey(ushort vk, int scanCode, bool isDown, bool isUp) {
            // Ignore remote Power key during recording so accidental bumps don't bind 0xFF
            if (vk == 0xFF && (swallowPowerScanCode <= 0 || scanCode == swallowPowerScanCode)) {
                return (IntPtr)1;
            }

            // Already captured or cancelled; ignore any trailing events until worker flips recording state off
            if (recCapturedInChord) {
                if (isDown) swallowedUntilUp.Add(vk);
                return (IntPtr)1;
            }

            // Remote Menu key aborts recording and closes the wheel
            if (radialCfg != null && radialCfg.toggleVk > 0 && vk == (ushort)radialCfg.toggleVk) {
                if (isDown) {
                    swallowedUntilUp.Add(vk);
                    recHeldMods.Clear();
                    recLastStandaloneMod = 0;
                    recCapturedInChord = true;
                    if (onRecordAbortClose != null) onRecordAbortClose();
                }
                return (IntPtr)1;
            }

            // Bare arrow keys (no modifiers held) cancel slot editing and stay in Edit Mode
            bool isArrow = (vk == 0x25 || vk == 0x26 || vk == 0x27 || vk == 0x28);
            if (isArrow && recHeldMods.Count == 0) {
                if (isDown) {
                    swallowedUntilUp.Add(vk);
                    recLastStandaloneMod = 0;
                    recCapturedInChord = true;
                    if (onRecordCancelled != null) onRecordCancelled();
                }
                return (IntPtr)1;
            }

            // Modifier keys (Ctrl / Shift / Alt / Win)
            if (InputBridge.IsModifierVk(vk)) {
                if (isDown) {
                    swallowedUntilUp.Add(vk);
                    if (recHeldMods.Add(vk)) {
                        recLastStandaloneMod = vk;
                        recCapturedInChord = false;
                        string preview = InputBridge.BuildComboFromModifiersAndKey(recHeldMods, 0);
                        if (onRecordPreview != null) onRecordPreview(InputBridge.FormatComboForDisplay(preview) + " + ...");
                    }
                } else if (isUp) {
                    bool hadMod = recHeldMods.Remove(vk);
                    if (hadMod && recHeldMods.Count == 0 && !recCapturedInChord && recLastStandaloneMod != 0) {
                        // User tapped a modifier key alone (e.g. Win) and released it
                        string singleMod = InputBridge.VkToConfigToken(recLastStandaloneMod);
                        recLastStandaloneMod = 0;
                        if (onRecordCaptured != null) onRecordCaptured(singleMod);
                    } else if (recHeldMods.Count > 0 && !recCapturedInChord) {
                        string preview = InputBridge.BuildComboFromModifiersAndKey(recHeldMods, 0);
                        if (onRecordPreview != null) onRecordPreview(InputBridge.FormatComboForDisplay(preview) + " + ...");
                    }
                }
                return (IntPtr)1;
            }

            // Regular key (single key or combined with held modifiers)
            if (isDown) {
                swallowedUntilUp.Add(vk);
                foreach (ushort m in recHeldMods) swallowedUntilUp.Add(m);
                string combo = InputBridge.BuildComboFromModifiersAndKey(recHeldMods, vk);
                recCapturedInChord = true;
                recLastStandaloneMod = 0;
                recHeldMods.Clear();
                if (onRecordCaptured != null) onRecordCaptured(combo);
            }
            return (IntPtr)1;
        }
    }
}
