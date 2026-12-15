using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace VibeRemote {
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
            if (k == "BACKSPACE") return 0x08;
            if (k == "DELETE" || k == "DEL") return 0x2E;
            if (k == "COMMA" || k == ",") return 0xBC;
            if (k == "PERIOD" || k == ".") return 0xBE;
            if (k == "UP") return 0x26;
            if (k == "DOWN") return 0x28;
            if (k == "LEFT") return 0x25;
            if (k == "RIGHT") return 0x27;
            if (k.Length == 1 && k[0] >= 'A' && k[0] <= 'Z') return (ushort)k[0];
            if (k.Length == 1 && k[0] >= '0' && k[0] <= '9') return (ushort)k[0];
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
                   (vk >= 0x21 && vk <= 0x2E);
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

    // Low-level keyboard hook: swallows the remote voice button's stray HID key
    // and provides an extensible hook point for future keymap bindings.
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
        private readonly bool debugKeys;
        private readonly Dictionary<int, ushort[]> keyBindings = new Dictionary<int, ushort[]>();
        private readonly Action<ushort[]> onMappedKey;

        private HookProc procDelegate;
        private volatile IntPtr hookHandle = IntPtr.Zero;
        private uint pumpThreadId;
        private Thread pumpThread;

        public RemoteKeyboardHook(int swallowVoiceHidVk, Func<bool> swallowPredicate, bool blockPowerKey, int powerScanCode, KeyMapConfig keymap, bool debugKeysMode, Action<ushort[]> mappedKeyCallback) {
            swallowVk = swallowVoiceHidVk;
            shouldSwallowVoiceKey = swallowPredicate;
            swallowPowerKey = blockPowerKey;
            swallowPowerScanCode = powerScanCode;
            debugKeys = debugKeysMode;
            onMappedKey = mappedKeyCallback;

            if (keymap != null && keymap.enabled && keymap.bindings != null) {
                for (int i = 0; i < keymap.bindings.Length; i++) {
                    var b = keymap.bindings[i];
                    if (b != null && b.vk > 0 && !string.IsNullOrEmpty(b.hotkey)) {
                        ushort[] combo = InputBridge.ParseCombo(b.hotkey);
                        if (combo.Length > 0) keyBindings[b.vk] = combo;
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

                    if (debugKeys && (isDown || isUp)) {
                        Console.WriteLine("[KEY] " + (isDown ? "DOWN" : "UP  ") +
                                          " vk=0x" + k.vkCode.ToString("X2") + " (" + k.vkCode + ")" +
                                          " scan=0x" + k.scanCode.ToString("X2") +
                                          " flags=0x" + k.flags.ToString("X2"));
                    }

                    if (swallowPowerKey && k.vkCode == 0xFF) {
                        bool scanMatch = (swallowPowerScanCode <= 0) || ((int)k.scanCode == swallowPowerScanCode);
                        if (scanMatch) {
                            if (isDown) Console.WriteLine("[HOOK] Blocked remote power key (vk=0xFF, scan=0x" + k.scanCode.ToString("X2") + ", flags=0x" + k.flags.ToString("X2") + ")");
                            return (IntPtr)1;
                        } else if (isDown) {
                            Console.WriteLine("[HOOK] Observed non-matching VK=0xFF (scan=0x" + k.scanCode.ToString("X2") + ", flags=0x" + k.flags.ToString("X2") + ")");
                        }
                    }

                    if (swallowVk > 0 && (int)k.vkCode == swallowVk) {
                        bool shouldSwallow = (shouldSwallowVoiceKey == null) || shouldSwallowVoiceKey();
                        if (shouldSwallow) {
                            if (debugKeys && isDown) Console.WriteLine("[HOOK] Swallowed voice HID key VK=0x" + k.vkCode.ToString("X2"));
                            return (IntPtr)1; // swallow remote voice key stray HID key
                        }
                    }

                    ushort[] mappedCombo;
                    if (keyBindings.TryGetValue((int)k.vkCode, out mappedCombo)) {
                        if (isDown && onMappedKey != null) onMappedKey(mappedCombo);
                        return (IntPtr)1;
                    }
                }
            }
            return CallNextHookEx(hookHandle, nCode, wParam, lParam);
        }
    }
}
