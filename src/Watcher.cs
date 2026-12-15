using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Foundation;

namespace VibeRemote {
    // Lightweight, windowless, trayless background watcher.
    // Launches VibeRemote.exe ONLY when BOTH conditions hold:
    //   1) At least one configured target app (Antigravity / Codex) is running
    //   2) The paired Xiaomi Bluetooth voice remote is currently connected
    // Gracefully stops VibeRemote.exe when all target apps exit (including background)
    // or when the remote stays disconnected past the grace window.
    class WatcherProgram {
        const string WatcherMutexName = "Local\\VibeCodingHandheldRemote_WatcherInstance";
        const string WatcherStopEventName = "Local\\VibeCodingHandheldRemote_WatcherStopEvent";
        const string RemoteStopEventName = "Local\\VibeCodingHandheldRemote_StopEvent";
        const string RemoteManualExitEventName = "Local\\VibeCodingHandheldRemote_ManualExitEvent";

        static string baseDir;
        static string logPath;
        static readonly object logLock = new object();

        static int Main(string[] args) {
            baseDir = AppDomain.CurrentDomain.BaseDirectory;
            logPath = Path.Combine(baseDir, "VibeWatcher.log");

            bool stopWatcher = false;
            bool checkOnce = false;
            for (int i = 0; i < args.Length; i++) {
                string a = args[i].ToLowerInvariant();
                if (a == "--stop") stopWatcher = true;
                else if (a == "--check") checkOnce = true;
            }

            if (stopWatcher) {
                SignalStop(WatcherStopEventName);
                SignalStop(RemoteStopEventName);
                return 0;
            }

            string cfgPath = Path.Combine(baseDir, "config.json");
            AppConfig config = AppConfig.Load(cfgPath);

            if (checkOnce) {
                bool apps = AnyTargetAppRunning(config.watcher.targetProcesses);
                bool remote = IsRemoteConnectedAsync(config.device).GetAwaiter().GetResult();
                bool bridge = IsProcessRunning("VibeRemote");
                Log("[CHECK] appsRunning=" + apps + " | remoteConnected=" + remote + " | bridgeRunning=" + bridge);
                return 0;
            }

            bool createdNew;
            using (var mutex = new Mutex(true, WatcherMutexName, out createdNew)) {
                if (!createdNew) return 0; // already running

                using (var stopEv = new EventWaitHandle(false, EventResetMode.ManualReset, WatcherStopEventName))
                using (var manualExitEv = new EventWaitHandle(false, EventResetMode.ManualReset, RemoteManualExitEventName)) {
                    stopEv.Reset();
                    manualExitEv.Reset();

                    try { File.WriteAllText(logPath, "", System.Text.Encoding.UTF8); } catch { }
                    Log("=== VibeWatcher started (poll=" + config.watcher.pollIntervalMs + "ms, grace=" + config.watcher.disconnectGraceMs + "ms) ===");

                    int pollMs = config.watcher.pollIntervalMs >= 500 ? config.watcher.pollIntervalMs : 2000;
                    int graceMs = config.watcher.disconnectGraceMs >= 0 ? config.watcher.disconnectGraceMs : 15000;

                    DateTime? remoteLostSince = null;
                    bool manualExitSuppressed = false;
                    bool? lastApps = null;
                    bool? lastRemote = null;

                    while (!stopEv.WaitOne(0)) {
                        try {
                            // Reload config on demand is overkill; use current loaded config.
                            bool appsRunning = AnyTargetAppRunning(config.watcher.targetProcesses);
                            bool remoteConnected = IsRemoteConnectedAsync(config.device).GetAwaiter().GetResult();
                            bool bridgeRunning = IsProcessRunning("VibeRemote");

                            if (lastApps != appsRunning || lastRemote != remoteConnected) {
                                Log("[STATE] appsRunning=" + appsRunning + ", remoteConnected=" + remoteConnected + ", bridgeRunning=" + bridgeRunning);
                                lastApps = appsRunning;
                                lastRemote = remoteConnected;
                            }

                            // Check if user manually clicked Exit in tray menu
                            if (manualExitEv.WaitOne(0)) {
                                manualExitEv.Reset();
                                manualExitSuppressed = true;
                                Log("[WATCH] User manually exited VibeRemote; pausing auto-launch until conditions reset.");
                            }

                            if (!appsRunning || !remoteConnected) {
                                // Conditions no longer both met -> reset manual suppression for next session
                                if (manualExitSuppressed && !appsRunning) {
                                    manualExitSuppressed = false;
                                }
                            }

                            if (appsRunning && remoteConnected) {
                                remoteLostSince = null;
                                if (!bridgeRunning && !manualExitSuppressed) {
                                    Log("[WATCH] Both conditions met -> launching VibeRemote.exe");
                                    LaunchBridge();
                                }
                            } else if (!appsRunning) {
                                remoteLostSince = null;
                                if (bridgeRunning) {
                                    Log("[WATCH] All target apps exited -> stopping VibeRemote.exe");
                                    StopBridgeGracefully();
                                }
                            } else {
                                // appsRunning == true && remoteConnected == false
                                if (manualExitSuppressed) {
                                    // Remote disconnected after manual exit -> re-arm for next wake
                                    manualExitSuppressed = false;
                                }
                                if (bridgeRunning) {
                                    if (remoteLostSince == null) {
                                        remoteLostSince = DateTime.UtcNow;
                                        Log("[WATCH] Remote disconnected while bridge running; waiting " + graceMs + "ms grace...");
                                    } else if ((DateTime.UtcNow - remoteLostSince.Value).TotalMilliseconds >= graceMs) {
                                        Log("[WATCH] Remote disconnected past grace window -> stopping VibeRemote.exe");
                                        StopBridgeGracefully();
                                        remoteLostSince = null;
                                    }
                                }
                            }
                        } catch (Exception ex) {
                            Log("[ERR] Poll loop error: " + ex.Message);
                        }

                        if (stopEv.WaitOne(pollMs)) break;
                    }

                    Log("=== VibeWatcher stopping ===");
                }
            }
            return 0;
        }

        static bool AnyTargetAppRunning(string[] names) {
            if (names == null) return false;
            for (int i = 0; i < names.Length; i++) {
                string n = names[i];
                if (string.IsNullOrEmpty(n)) continue;
                if (IsProcessRunning(n)) return true;
            }
            return false;
        }

        static bool IsProcessRunning(string processName) {
            try {
                Process[] procs = Process.GetProcessesByName(processName);
                bool any = procs.Length > 0;
                for (int i = 0; i < procs.Length; i++) {
                    try { procs[i].Dispose(); } catch { }
                }
                return any;
            } catch {
                return false;
            }
        }

        static async Task<bool> IsRemoteConnectedAsync(DeviceConfig devCfg) {
            try {
                string aqs = BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
                var devs = await AsTask(DeviceInformation.FindAllAsync(aqs));
                if (devs == null || devs.Count == 0) return false;

                string mac = (devCfg != null && !string.IsNullOrEmpty(devCfg.macAddress))
                    ? devCfg.macAddress.Replace("-", ":").ToLowerInvariant()
                    : "";

                for (int i = 0; i < devs.Count; i++) {
                    var d = devs[i];
                    if (!string.IsNullOrEmpty(mac) && d.Id != null && d.Id.ToLowerInvariant().IndexOf(mac) >= 0) {
                        return true;
                    }
                    if (devCfg != null && devCfg.nameKeywords != null && d.Name != null) {
                        for (int k = 0; k < devCfg.nameKeywords.Length; k++) {
                            string kw = devCfg.nameKeywords[k];
                            if (!string.IsNullOrEmpty(kw) && d.Name.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) {
                                return true;
                            }
                        }
                    }
                }
                return false;
            } catch {
                return false;
            }
        }

        static void LaunchBridge() {
            try {
                string vbs = Path.Combine(baseDir, "start-tray.vbs");
                string exe = Path.Combine(baseDir, "VibeRemote.exe");
                if (File.Exists(vbs)) {
                    var psi = new ProcessStartInfo("wscript.exe", "\"" + vbs + "\"");
                    psi.WorkingDirectory = baseDir;
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    Process.Start(psi);
                } else if (File.Exists(exe)) {
                    var psi = new ProcessStartInfo(exe);
                    psi.WorkingDirectory = baseDir;
                    psi.UseShellExecute = true;
                    psi.WindowStyle = ProcessWindowStyle.Hidden;
                    Process.Start(psi);
                }
            } catch (Exception ex) {
                Log("[ERR] LaunchBridge failed: " + ex.Message);
            }
        }

        static void StopBridgeGracefully() {
            SignalStop(RemoteStopEventName);
            for (int i = 0; i < 15; i++) {
                if (!IsProcessRunning("VibeRemote")) return;
                Thread.Sleep(200);
            }
            // Fallback force kill if unresponsive + restore audio
            try {
                Process[] procs = Process.GetProcessesByName("VibeRemote");
                for (int i = 0; i < procs.Length; i++) {
                    try { procs[i].Kill(); } catch { }
                    try { procs[i].Dispose(); } catch { }
                }
                string exe = Path.Combine(baseDir, "VibeRemote.exe");
                if (File.Exists(exe)) {
                    var psi = new ProcessStartInfo(exe, "--restore-audio");
                    psi.WorkingDirectory = baseDir;
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    Process.Start(psi);
                }
            } catch { }
        }

        static void SignalStop(string eventName) {
            try {
                using (var ev = EventWaitHandle.OpenExisting(eventName)) {
                    ev.Set();
                }
            } catch { }
        }

        static void Log(string msg) {
            lock (logLock) {
                try {
                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + msg;
                    File.AppendAllText(logPath, line + Environment.NewLine, System.Text.Encoding.UTF8);
                } catch { }
            }
        }

        static Task<T> AsTask<T>(IAsyncOperation<T> op) {
            var tcs = new TaskCompletionSource<T>();
            op.Completed = (o, s) => {
                try {
                    if (s == AsyncStatus.Completed) tcs.TrySetResult(o.GetResults());
                    else if (s == AsyncStatus.Error) tcs.TrySetException(o.ErrorCode);
                    else tcs.TrySetCanceled();
                } catch (Exception ex) {
                    tcs.TrySetException(ex);
                }
            };
            return tcs.Task;
        }
    }
}
