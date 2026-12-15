using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace VibeRemote {
    public enum TrayStatus {
        Connecting,
        Ready,
        Talking
    }

    // Minimal WinForms system tray icon running on its own STA message loop.
    public class TrayIconHost {
        private Thread uiThread;
        private ApplicationContext appContext;
        private NotifyIcon notifyIcon;
        private ToolStripMenuItem statusItem;
        private Control invoker;
        private RadialMenuOverlay radialOverlay;
        private Icon iconConnecting;
        private Icon iconReady;
        private Icon iconTalking;

        private readonly string baseDir;
        private readonly Action onExitRequested;
        private readonly Action onRadialCloseRequested;
        private readonly Action<RadialDir, bool> onRadialSectorMouseEvent;
        private readonly Action onRadialCycleWheelRequested;
        private readonly ManualResetEventSlim readySignal = new ManualResetEventSlim(false);
        private volatile bool stopped;

        public TrayIconHost(
            string appBaseDir,
            Action exitCallback,
            Action radialCloseCallback,
            Action<RadialDir, bool> radialSectorMouseCallback,
            Action radialCycleWheelCallback) {
            baseDir = appBaseDir;
            onExitRequested = exitCallback;
            onRadialCloseRequested = radialCloseCallback;
            onRadialSectorMouseEvent = radialSectorMouseCallback;
            onRadialCycleWheelRequested = radialCycleWheelCallback;
        }

        public void Start() {
            uiThread = new Thread(RunUi);
            uiThread.IsBackground = true;
            uiThread.Name = "tray-ui";
            uiThread.SetApartmentState(ApartmentState.STA);
            uiThread.Start();
            readySignal.Wait(2000);
        }

        private void RunUi() {
            try {
                Application.EnableVisualStyles();
                invoker = new Control();
                invoker.CreateControl();
                radialOverlay = new RadialMenuOverlay(
                    () => { if (onRadialCloseRequested != null) onRadialCloseRequested(); },
                    (dir, isDown) => { if (onRadialSectorMouseEvent != null) onRadialSectorMouseEvent(dir, isDown); },
                    () => { if (onRadialCycleWheelRequested != null) onRadialCycleWheelRequested(); }
                );

                iconConnecting = CreateBadgeIcon(Color.FromArgb(148, 163, 184)); // gray
                iconReady = CreateBadgeIcon(Color.FromArgb(34, 197, 94));       // green
                iconTalking = CreateBadgeIcon(Color.FromArgb(239, 68, 68));     // red

                var menu = new ContextMenuStrip();
                statusItem = new ToolStripMenuItem("状态：正在连接遥控器...");
                statusItem.Enabled = false;
                menu.Items.Add(statusItem);
                menu.Items.Add(new ToolStripSeparator());

                var openCfg = new ToolStripMenuItem("打开配置文件 (config.json)");
                openCfg.Click += (s, e) => OpenFile(Path.Combine(baseDir, "config.json"));
                menu.Items.Add(openCfg);

                var openLog = new ToolStripMenuItem("查看运行日志 (VibeRemote.log)");
                openLog.Click += (s, e) => OpenFile(Path.Combine(baseDir, "VibeRemote.log"));
                menu.Items.Add(openLog);

                menu.Items.Add(new ToolStripSeparator());

                var exitItem = new ToolStripMenuItem("退出（恢复默认麦克风）");
                exitItem.Click += (s, e) => {
                    if (onExitRequested != null) onExitRequested();
                };
                menu.Items.Add(exitItem);

                notifyIcon = new NotifyIcon();
                notifyIcon.Icon = iconConnecting;
                notifyIcon.Text = "VibeRemote - 正在连接遥控器...";
                notifyIcon.ContextMenuStrip = menu;
                notifyIcon.Visible = true;

                appContext = new ApplicationContext();
                readySignal.Set();
                Application.Run(appContext);
            } catch (Exception ex) {
                Console.WriteLine("[TRAY] UI error: " + ex.Message);
                readySignal.Set();
            } finally {
                DisposeIcons();
            }
        }

        public void SetStatus(TrayStatus status, string detail) {
            if (stopped || invoker == null || !invoker.IsHandleCreated) return;
            try {
                invoker.BeginInvoke((Action)(() => {
                    if (notifyIcon == null || statusItem == null) return;
                    string text;
                    Icon ico;
                    if (status == TrayStatus.Talking) {
                        ico = iconTalking;
                        text = string.IsNullOrEmpty(detail) ? "正在语音输入..." : ("正在听写: " + detail);
                    } else if (status == TrayStatus.Ready) {
                        ico = iconReady;
                        text = string.IsNullOrEmpty(detail) ? "已就绪（按住语音键说话）" : detail;
                    } else {
                        ico = iconConnecting;
                        text = string.IsNullOrEmpty(detail) ? "等待遥控器连接..." : detail;
                    }
                    notifyIcon.Icon = ico;
                    statusItem.Text = "状态：" + text;
                    string tip = "VibeRemote - " + text;
                    if (tip.Length > 63) tip = tip.Substring(0, 63);
                    notifyIcon.Text = tip;
                }));
            } catch { }
        }

        public void ShowRadialState(RadialViewState state, bool freshOpen) {
            if (stopped || invoker == null || !invoker.IsHandleCreated) return;
            try {
                invoker.BeginInvoke((Action)(() => {
                    if (radialOverlay != null && !radialOverlay.IsDisposed) {
                        radialOverlay.ShowState(state, freshOpen);
                    }
                }));
            } catch { }
        }

        public void HideRadialWheel() {
            if (stopped || invoker == null || !invoker.IsHandleCreated) return;
            try {
                invoker.BeginInvoke((Action)(() => {
                    if (radialOverlay != null && !radialOverlay.IsDisposed) {
                        radialOverlay.HideWheel();
                    }
                }));
            } catch { }
        }

        public void SetRadialClickThrough(bool enabled) {
            if (stopped || invoker == null || !invoker.IsHandleCreated) return;
            try {
                Action act = () => {
                    if (radialOverlay != null && !radialOverlay.IsDisposed) {
                        radialOverlay.SetClickThrough(enabled);
                    }
                };
                if (invoker.InvokeRequired) {
                    invoker.Invoke(act);
                } else {
                    act();
                }
            } catch { }
        }

        public void Stop() {
            stopped = true;
            try {
                if (invoker != null && invoker.IsHandleCreated) {
                    Action hideAndExit = () => {
                        if (radialOverlay != null && !radialOverlay.IsDisposed) {
                            radialOverlay.HideWheel();
                            radialOverlay.Dispose();
                            radialOverlay = null;
                        }
                        if (notifyIcon != null) {
                            notifyIcon.Visible = false;
                            notifyIcon.Dispose();
                            notifyIcon = null;
                        }
                        if (appContext != null) appContext.ExitThread();
                    };
                    if (invoker.InvokeRequired) {
                        invoker.BeginInvoke(hideAndExit);
                        if (uiThread != null) uiThread.Join(400);
                    } else {
                        hideAndExit();
                    }
                }
            } catch { }
        }

        private void DisposeIcons() {
            try { if (notifyIcon != null) { notifyIcon.Visible = false; notifyIcon.Dispose(); notifyIcon = null; } } catch { }
            try { if (iconConnecting != null) iconConnecting.Dispose(); } catch { }
            try { if (iconReady != null) iconReady.Dispose(); } catch { }
            try { if (iconTalking != null) iconTalking.Dispose(); } catch { }
        }

        private static void OpenFile(string path) {
            try {
                if (File.Exists(path)) {
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                }
            } catch { }
        }

        private static Icon CreateBadgeIcon(Color accent) {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp)) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                // Dark rounded background
                using (var bg = new SolidBrush(Color.FromArgb(24, 24, 27))) {
                    g.FillEllipse(bg, 1, 1, 30, 30);
                }
                // Simple mic capsule + stand
                using (var micBrush = new SolidBrush(accent))
                using (var micPen = new Pen(accent, 2.5f)) {
                    g.FillRectangle(micBrush, 12, 7, 8, 11);
                    g.FillEllipse(micBrush, 12, 5, 8, 6);
                    g.FillEllipse(micBrush, 12, 14, 8, 6);
                    g.DrawArc(micPen, 9, 11, 14, 11, 0, 180);
                    g.DrawLine(micPen, 16, 22, 16, 26);
                    g.DrawLine(micPen, 12, 26, 20, 26);
                }

                IntPtr hIcon = bmp.GetHicon();
                try {
                    return (Icon)Icon.FromHandle(hIcon).Clone();
                } finally {
                    DestroyIcon(hIcon);
                }
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr handle);
    }
}
