using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace VibeRemote {
    class Program {
        delegate bool ConsoleCtrlDelegate(int ctrlType);
        [DllImport("kernel32.dll")]
        static extern bool SetConsoleCtrlHandler(ConsoleCtrlDelegate handler, bool add);
        [DllImport("user32.dll")]
        static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        enum WorkKind { VoiceStart, VoiceStop, MappedKey, RadialKeyEvent, RadialCycleWheel, RecordPreview, RecordCaptured, RecordCancelled, RecordAbortClose }
        class WorkItem {
            public WorkKind Kind;
            public ushort[] Combo;
            public bool IsDown;
            public RadialKey RKey;
            public string Text;
        }

        public const string StopEventName = "Local\\VibeCodingHandheldRemote_StopEvent";
        public const string ManualExitEventName = "Local\\VibeCodingHandheldRemote_ManualExitEvent";

        static AppConfig config;
        static string loadedConfigPath;
        static AudioDeviceSwitcher switcher;
        static WaveStreamer streamer;
        static RemoteKeyboardHook kbdHook;
        static BleAtvvClient bleClient;
        static TrayIconHost trayIcon;
        static RadialController radialController;
        static Mutex singleInstanceMutex;
        static EventWaitHandle stopEvent;
        static BlockingCollection<WorkItem> workQueue = new BlockingCollection<WorkItem>();
        static ConsoleCtrlDelegate ctrlHandlerRef;

        // Active voice action tracked from press to release
        static VoiceActionConfig activeVoiceAction;
        static ushort[] activeHeldCombo;
        static string activeProcessName;
        static bool micOnlyOverride;
        static bool exiting;
        static readonly object exitLock = new object();

        static int Main(string[] args) {
            EnablePerMonitorDpiAwareness();
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            Console.Title = "vibe-coding-handheld-remote";

            bool dumpWav = false;
            bool debugKeys = false;
            bool listAudio = false;
            bool restoreAudio = false;
            bool stopRunning = false;

            for (int i = 0; i < args.Length; i++) {
                string a = args[i].ToLowerInvariant();
                if (a == "--dump") dumpWav = true;
                else if (a == "--debug-keys") debugKeys = true;
                else if (a == "--list-audio") listAudio = true;
                else if (a == "--restore-speaker" || a == "--restore-audio") restoreAudio = true;
                else if (a == "--stop") stopRunning = true;
                else if (a == "--mic-only") micOnlyOverride = true;
            }

            if (stopRunning) {
                SignalStopRunningInstance();
                return 0;
            }

            if (listAudio) {
                PrintAudioEndpoints();
                return 0;
            }

            if (restoreAudio) {
                AudioDeviceSwitcher.EnsurePhysicalDefaultSpeaker();
                AudioDeviceSwitcher.EnsurePhysicalDefaultMic();
                PrintAudioEndpoints();
                return 0;
            }

            bool createdNew;
            singleInstanceMutex = new Mutex(true, "Local\\VibeCodingHandheldRemote_Instance", out createdNew);
            if (!createdNew) {
                Console.WriteLine("[INFO] VibeRemote is already running.");
                return 0;
            }

            // Set up graceful external stop signal (used by VibeWatcher and stop.bat)
            stopEvent = new EventWaitHandle(false, EventResetMode.ManualReset, StopEventName);
            stopEvent.Reset();
            var stopListener = new Thread(() => {
                stopEvent.WaitOne();
                Console.WriteLine("[IPC] Graceful stop signal received.");
                CleanupAndRestore();
                Environment.Exit(0);
            });
            stopListener.IsBackground = true;
            stopListener.Name = "ipc-stop-listener";
            stopListener.Start();

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            try {
                var logWriter = new StreamWriter(Path.Combine(baseDir, "VibeRemote.log"), false, System.Text.Encoding.UTF8);
                logWriter.AutoFlush = true;
                Console.SetOut(new TeeTextWriter(Console.Out, logWriter));
            } catch { }

            string cfgPath = Path.Combine(baseDir, "config.json");
            if (!File.Exists(cfgPath)) cfgPath = Path.GetFullPath("config.json");
            loadedConfigPath = cfgPath;
            config = AppConfig.Load(cfgPath);

            Console.WriteLine("===========================================================");
            Console.WriteLine("  vibe-coding-handheld-remote (Xiaomi RC001-MS -> PC Mic)");
            Console.WriteLine("===========================================================");
            if (dumpWav) Console.WriteLine("[OPT] --dump enabled (saving utterances to dump_*.wav)");
            if (debugKeys) Console.WriteLine("[OPT] --debug-keys enabled (logging physical HID keys)");
            if (micOnlyOverride) Console.WriteLine("[OPT] --mic-only enabled (no dictation hotkey injection)");

            // Handle Ctrl+C and console window close cleanly so default mic is always restored
            ctrlHandlerRef = OnConsoleCtrl;
            SetConsoleCtrlHandler(ctrlHandlerRef, true);

            // 1. Open VB-Cable Input for streaming decoded voice audio
            streamer = new WaveStreamer();
            if (!streamer.Start(config.audio.virtualSpeakerMatch, BleAtvvClient.SampleRate)) {
                Console.WriteLine("[ERR] Virtual audio playback endpoint '" + config.audio.virtualSpeakerMatch + "' not found!");
                Console.WriteLine("      Please install VB-Cable (https://vb-audio.com/Cable/) and retry.");
                return 1;
            }
            Console.WriteLine("[AUDIO] Streaming output ready: " + streamer.DeviceName);

            // 2. Locate CABLE Output capture device for automatic default-mic switching
            switcher = new AudioDeviceSwitcher();
            if (switcher.Init(config.audio.virtualMicMatch)) {
                Console.WriteLine("[AUDIO] Virtual mic ready: " + switcher.CableCaptureName +
                                  " (switch mode: " + config.audio.switchDefaultMic + ")");
                if (string.Equals(config.audio.switchDefaultMic, "always", StringComparison.OrdinalIgnoreCase)) {
                    switcher.SwitchCaptureToCable();
                }
            } else {
                Console.WriteLine("[WARN] Virtual mic '" + config.audio.virtualMicMatch + "' not found. " +
                                  "Default mic switching disabled.");
            }

            // 3. Start worker thread for hotkey injection + default-mic switching
            var workerThread = new Thread(WorkerLoop);
            workerThread.IsBackground = true;
            workerThread.Name = "action-worker";
            workerThread.Start();

            // 4. Start system tray icon + radial wheel controller
            trayIcon = new TrayIconHost(
                baseDir,
                () => {
                    SignalManualExit();
                    CleanupAndRestore();
                    Environment.Exit(0);
                },
                () => workQueue.Add(new WorkItem { Kind = WorkKind.RadialKeyEvent, RKey = RadialKey.Escape, IsDown = true }),
                (dir, isDown) => {
                    RadialKey rk = RadialKey.Up;
                    if (dir == RadialDir.Right) rk = RadialKey.Right;
                    else if (dir == RadialDir.Down) rk = RadialKey.Down;
                    else if (dir == RadialDir.Left) rk = RadialKey.Left;
                    workQueue.Add(new WorkItem { Kind = WorkKind.RadialKeyEvent, RKey = rk, IsDown = isDown });
                },
                () => workQueue.Add(new WorkItem { Kind = WorkKind.RadialCycleWheel })
            );
            trayIcon.Start();

            radialController = new RadialController(
                config,
                loadedConfigPath,
                trayIcon,
                actionStr => {
                    bool isMouse = InputBridge.IsMouseAction(actionStr);
                    if (isMouse && trayIcon != null) {
                        trayIcon.SetRadialClickThrough(true);
                        Thread.Sleep(12);
                    }
                    try {
                        InputBridge.SendActionTap(actionStr);
                        if (isMouse) Thread.Sleep(24);
                    } finally {
                        if (isMouse && trayIcon != null) trayIcon.SetRadialClickThrough(false);
                    }
                },
                isRecording => { if (kbdHook != null) kbdHook.SetMouseRecordingActive(isRecording); }
            );

            // 5. Start keyboard hook (swallow voice key stray HID key + radial menu + keymap)
            Func<bool> swallowPredicate = null;
            if (config.voice.swallowOnlyInConfiguredApps) {
                swallowPredicate = () => {
                    string fg = InputBridge.GetForegroundProcessName();
                    return config.IsConfiguredVoiceApp(fg);
                };
            }
            kbdHook = new RemoteKeyboardHook(
                config.voice.swallowVoiceHidVk,
                swallowPredicate,
                config.voice.swallowPowerKey,
                config.voice.swallowPowerScanCode,
                config.keymap,
                config.radialMenu,
                () => radialController != null && radialController.IsOpen,
                () => radialController != null && radialController.IsRecordingSlot,
                (rkey, isDown) => workQueue.Add(new WorkItem { Kind = WorkKind.RadialKeyEvent, RKey = rkey, IsDown = isDown }),
                preview => workQueue.Add(new WorkItem { Kind = WorkKind.RecordPreview, Text = preview }),
                captured => workQueue.Add(new WorkItem { Kind = WorkKind.RecordCaptured, Text = captured }),
                () => workQueue.Add(new WorkItem { Kind = WorkKind.RecordCancelled }),
                () => workQueue.Add(new WorkItem { Kind = WorkKind.RecordAbortClose }),
                debugKeys,
                (combo, isDown) => workQueue.Add(new WorkItem { Kind = WorkKind.MappedKey, Combo = combo, IsDown = isDown })
            );
            kbdHook.Start();

            // 6. Start BLE ATVV client
            bleClient = new BleAtvvClient(config.device, config.audio, dumpWav);
            bleClient.OnConnectionChanged += (connected, detail) => {
                if (trayIcon != null) {
                    trayIcon.SetStatus(connected ? TrayStatus.Ready : TrayStatus.Connecting, detail);
                }
            };
            bleClient.OnVoiceStart += () => workQueue.Add(new WorkItem { Kind = WorkKind.VoiceStart });
            bleClient.OnVoiceStop += (frames, secs) => {
                Console.WriteLine("[VOICE] Released (" + frames + " frames, " + secs.ToString("0.0") + "s)");
                workQueue.Add(new WorkItem { Kind = WorkKind.VoiceStop });
            };
            bleClient.OnAudioFrame += samples => streamer.Enqueue(samples);

            Console.WriteLine("");
            Console.WriteLine(">> Hold the remote VOICE button to dictate directly in Antigravity / Codex.");
            Console.WriteLine(">> Release to stop. Press Ctrl+C (or close window) to exit and restore default mic.");
            Console.WriteLine("");

            try {
                bleClient.RunLoopAsync().GetAwaiter().GetResult();
            } catch (Exception ex) {
                Console.WriteLine("[FATAL] " + ex);
            } finally {
                CleanupAndRestore();
            }
            return 0;
        }

        static void WorkerLoop() {
            foreach (var item in workQueue.GetConsumingEnumerable()) {
                try {
                    if (item.Kind == WorkKind.VoiceStart) {
                        HandleVoiceStart();
                    } else if (item.Kind == WorkKind.VoiceStop) {
                        HandleVoiceStop();
                    } else if (item.Kind == WorkKind.RadialKeyEvent) {
                        if (radialController != null) radialController.HandleRadialKey(item.RKey, item.IsDown);
                    } else if (item.Kind == WorkKind.RadialCycleWheel) {
                        if (radialController != null) radialController.CycleWheel();
                    } else if (item.Kind == WorkKind.RecordPreview) {
                        if (radialController != null) radialController.HandleRecordPreview(item.Text);
                    } else if (item.Kind == WorkKind.RecordCaptured) {
                        if (radialController != null) radialController.HandleRecordCaptured(item.Text);
                    } else if (item.Kind == WorkKind.RecordCancelled) {
                        if (radialController != null) radialController.HandleRecordCancelled();
                    } else if (item.Kind == WorkKind.RecordAbortClose) {
                        if (radialController != null) radialController.HandleRecordAbortClose();
                    } else if (item.Kind == WorkKind.MappedKey && item.Combo != null && item.Combo.Length > 0) {
                        if (item.Combo.Length == 1) {
                            // Forward single-key down/up 1:1 so hold-to-repeat (e.g. Backspace) stops instantly on release
                            InputBridge.SendSingleKey(item.Combo[0], !item.IsDown);
                        } else if (item.IsDown) {
                            InputBridge.SendComboTap(item.Combo);
                        }
                    }
                } catch (Exception ex) {
                    Console.WriteLine("[WORKER] Error: " + ex.Message);
                }
            }
        }

        static void HandleVoiceStart() {
            if (radialController != null && radialController.IsOpen) radialController.Close();

            activeProcessName = InputBridge.GetForegroundProcessName();
            activeVoiceAction = micOnlyOverride
                ? new VoiceActionConfig { mode = "mic_only", hotkey = "" }
                : config.ResolveVoiceAction(activeProcessName);
            activeHeldCombo = null;

            Console.WriteLine("[VOICE] Pressed | app=" + (string.IsNullOrEmpty(activeProcessName) ? "(unknown)" : activeProcessName) +
                              " | mode=" + activeVoiceAction.mode +
                              (string.IsNullOrEmpty(activeVoiceAction.hotkey) ? "" : " | hotkey=" + activeVoiceAction.hotkey));
            if (trayIcon != null) trayIcon.SetStatus(TrayStatus.Talking, activeProcessName);

            bool perUtteranceSwitch = string.Equals(config.audio.switchDefaultMic, "while_talking", StringComparison.OrdinalIgnoreCase);
            if (perUtteranceSwitch && switcher.HasCableCapture) {
                switcher.SwitchCaptureToCable();
                if (config.audio.switchDelayMs > 0) Thread.Sleep(config.audio.switchDelayMs);
            }

            if (string.Equals(activeVoiceAction.mode, "toggle", StringComparison.OrdinalIgnoreCase)) {
                ushort[] combo = InputBridge.ParseCombo(activeVoiceAction.hotkey);
                if (combo.Length > 0) InputBridge.SendComboTap(combo);
            } else if (string.Equals(activeVoiceAction.mode, "hold", StringComparison.OrdinalIgnoreCase)) {
                ushort[] combo = InputBridge.ParseCombo(activeVoiceAction.hotkey);
                if (combo.Length > 0) {
                    activeHeldCombo = combo;
                    InputBridge.SendComboDown(combo);
                }
            }
        }

        static void HandleVoiceStop() {
            if (config.audio.releaseTailMs > 0) {
                Thread.Sleep(config.audio.releaseTailMs);
            }

            if (activeVoiceAction != null) {
                if (string.Equals(activeVoiceAction.mode, "toggle", StringComparison.OrdinalIgnoreCase)) {
                    string stopKey = string.IsNullOrEmpty(activeVoiceAction.stopHotkey)
                        ? activeVoiceAction.hotkey
                        : activeVoiceAction.stopHotkey;
                    ushort[] combo = InputBridge.ParseCombo(stopKey);
                    if (combo.Length > 0) InputBridge.SendComboTap(combo);
                } else if (string.Equals(activeVoiceAction.mode, "hold", StringComparison.OrdinalIgnoreCase)) {
                    if (activeHeldCombo != null) {
                        InputBridge.SendComboUp(activeHeldCombo);
                        activeHeldCombo = null;
                    }
                }
            }

            bool perUtteranceSwitch = string.Equals(config.audio.switchDefaultMic, "while_talking", StringComparison.OrdinalIgnoreCase);
            if (perUtteranceSwitch && switcher.HasCableCapture) {
                Thread.Sleep(150);
                switcher.RestoreCapture();
            }
            if (trayIcon != null) trayIcon.SetStatus(TrayStatus.Ready, "已就绪（按住语音键说话）");
        }

        static void EnablePerMonitorDpiAwareness() {
            try {
                // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = (IntPtr)(-4)
                if (!SetProcessDpiAwarenessContext(new IntPtr(-4))) {
                    SetProcessDPIAware();
                }
            } catch {
                try { SetProcessDPIAware(); } catch { }
            }
        }

        static bool OnConsoleCtrl(int ctrlType) {
            CleanupAndRestore();
            Environment.Exit(0);
            return true;
        }

        static void CleanupAndRestore() {
            lock (exitLock) {
                if (exiting) return;
                exiting = true;
            }
            Console.WriteLine("\n[EXIT] Cleaning up...");
            try {
                if (activeHeldCombo != null) {
                    InputBridge.SendComboUp(activeHeldCombo);
                    activeHeldCombo = null;
                }
            } catch { }
            try { if (bleClient != null) bleClient.RequestStop(); } catch { }
            try { if (kbdHook != null) kbdHook.Stop(); } catch { }
            try { if (streamer != null) streamer.Stop(); } catch { }
            try { if (switcher != null) switcher.RestoreCapture(); } catch { }
            try { if (radialController != null) { radialController.Close(); radialController.Dispose(); } } catch { }
            try { if (trayIcon != null) trayIcon.Stop(); } catch { }
            try { if (stopEvent != null) stopEvent.Dispose(); } catch { }
            try { if (singleInstanceMutex != null) { singleInstanceMutex.ReleaseMutex(); singleInstanceMutex.Dispose(); } } catch { }
        }

        static void SignalManualExit() {
            try {
                using (var ev = new EventWaitHandle(false, EventResetMode.ManualReset, ManualExitEventName)) {
                    ev.Set();
                }
            } catch { }
        }

        static void SignalStopRunningInstance() {
            try {
                using (var ev = EventWaitHandle.OpenExisting(StopEventName)) {
                    ev.Set();
                    Console.WriteLine("[IPC] Sent stop signal to VibeRemote.");
                }
            } catch (WaitHandleCannotBeOpenedException) {
                Console.WriteLine("[IPC] No running VibeRemote instance found.");
            } catch (Exception ex) {
                Console.WriteLine("[IPC] Stop signal failed: " + ex.Message);
            }
        }

        static void PrintAudioEndpoints() {
            Console.WriteLine("=== Playback (Render) Devices ===");
            var renders = AudioDeviceSwitcher.ListEndpoints(AudioDeviceSwitcher.EDataFlow.eRender);
            for (int i = 0; i < renders.Count; i++) {
                Console.WriteLine((renders[i].IsDefault ? " * " : "   ") + renders[i].Name);
            }
            Console.WriteLine("=== Recording (Capture) Devices ===");
            var captures = AudioDeviceSwitcher.ListEndpoints(AudioDeviceSwitcher.EDataFlow.eCapture);
            for (int i = 0; i < captures.Count; i++) {
                Console.WriteLine((captures[i].IsDefault ? " * " : "   ") + captures[i].Name);
            }
        }
    }

    class TeeTextWriter : TextWriter {
        private readonly TextWriter consoleOut;
        private readonly TextWriter fileOut;
        private readonly object sync = new object();
        public TeeTextWriter(TextWriter c, TextWriter f) { consoleOut = c; fileOut = f; }
        public override System.Text.Encoding Encoding { get { return consoleOut.Encoding; } }
        public override void Write(char value) {
            lock (sync) {
                consoleOut.Write(value);
                try { fileOut.Write(value); } catch { }
            }
        }
        public override void Write(string value) {
            lock (sync) {
                consoleOut.Write(value);
                try { fileOut.Write(value); } catch { }
            }
        }
        public override void WriteLine(string value) {
            lock (sync) {
                consoleOut.WriteLine(value);
                try { fileOut.WriteLine(value); } catch { }
            }
        }
    }
}
