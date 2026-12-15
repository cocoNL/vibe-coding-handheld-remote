using System;
using System.Collections.Generic;
using System.Threading;

namespace VibeRemote {
    // Manages multi-wheel radial state:
    // - Normal Mode: Menu opens Wheel 1 / closes; Home cycles wheels; Arrows trigger hotkeys repeatedly (stay open)
    // - Edit Mode (Home hold >= 3s):
    //     * Short Home: cycle wheels
    //     * Long Home >= 3s: exit Edit Mode
    //     * Short Menu: close wheel (next open returns to Normal Mode)
    //     * Long Menu >= 3s (only when ALL existing wheels are full): add new empty wheel & switch to it
    //     * Short Arrow: enter keyboard hotkey recording for that sector (bare arrow cancels; any key/combo saves & stays in Edit Mode)
    //     * Long Arrow >= 3s: clear that sector's hotkey
    // - Auto-deletes a newly added wheel if left completely empty (on wheel switch, exit Edit Mode, or wheel close).
    public class RadialController {
        private readonly AppConfig config;
        private readonly string configPath;
        private readonly TrayIconHost trayIcon;
        private readonly Action<string> executeActionCallback;
        private readonly Action<bool> recordingStateChangedCallback;

        private readonly object stateLock = new object();
        private readonly List<RadialWheelConfig> wheels = new List<RadialWheelConfig>();

        private volatile bool isOpen;
        private volatile bool isEditMode;
        private volatile int currentWheelIndex;
        private volatile RadialDir recordingDir = RadialDir.None;
        private string recordingPreview = "";
        private RadialDir highlightDir = RadialDir.None;
        private string toastText = "";

        // 1.5-second hold tracking
        private int activeHoldSeq;
        private RadialKey activeHoldKey;
        private HoldActionKind activeHoldKind = HoldActionKind.None;
        private RadialDir activeHoldDir = RadialDir.None;
        private DateTime activeHoldStartUtc;
        private bool activeHoldFired;
        private bool activeHoldProgressShown;
        private float activeHoldProgress;
        private Timer holdTimer;

        // Smooth continuous scroll repeat while holding a direction bound to WHEEL_UP / WHEEL_DOWN
        private Timer scrollRepeatTimer;
        private RadialKey activeScrollKey;
        private string activeScrollAction;

        private int highlightSeq;
        private int toastSeq;

        public bool IsOpen { get { return isOpen; } }
        public bool IsRecordingSlot { get { return isOpen && isEditMode && recordingDir != RadialDir.None; } }

        public RadialController(
            AppConfig appConfig,
            string cfgPath,
            TrayIconHost tray,
            Action<string> actionExecutor,
            Action<bool> recordingStateChanged) {
            config = appConfig;
            configPath = cfgPath;
            trayIcon = tray;
            executeActionCallback = actionExecutor;
            recordingStateChangedCallback = recordingStateChanged;

            if (config.radialMenu != null && config.radialMenu.wheels != null) {
                for (int i = 0; i < config.radialMenu.wheels.Length; i++) {
                    var w = config.radialMenu.wheels[i];
                    if (w != null) {
                        w.EnsureSlots();
                        if (!w.IsCompletelyEmpty()) wheels.Add(w);
                    }
                }
            }
            if (wheels.Count == 0) {
                wheels.Add(new RadialWheelConfig());
            }
            if (config.radialMenu != null && config.radialMenu.wheels != null && wheels.Count != config.radialMenu.wheels.Length) {
                SaveConfigLocked();
            }

            holdTimer = new Timer(OnHoldTimerTick, null, Timeout.Infinite, Timeout.Infinite);
            scrollRepeatTimer = new Timer(OnScrollRepeatTick, null, Timeout.Infinite, Timeout.Infinite);
        }

        public void Dispose() {
            try { if (holdTimer != null) holdTimer.Dispose(); } catch { }
            try { if (scrollRepeatTimer != null) scrollRepeatTimer.Dispose(); } catch { }
        }

        private void SetRecordingDirLocked(RadialDir newDir) {
            bool wasRec = (recordingDir != RadialDir.None);
            bool nowRec = (newDir != RadialDir.None);
            recordingDir = newDir;
            if (wasRec != nowRec && recordingStateChangedCallback != null) {
                recordingStateChangedCallback(nowRec);
            }
        }

        private void StopScrollRepeatLocked() {
            activeScrollKey = 0;
            activeScrollAction = null;
            if (scrollRepeatTimer != null) scrollRepeatTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        private void OnScrollRepeatTick(object state) {
            string actionToRun = null;
            lock (stateLock) {
                if (!isOpen || isEditMode || string.IsNullOrEmpty(activeScrollAction)) {
                    StopScrollRepeatLocked();
                    return;
                }
                actionToRun = activeScrollAction;
            }
            if (!string.IsNullOrEmpty(actionToRun) && executeActionCallback != null) {
                executeActionCallback(actionToRun);
            }
        }

        public void Close() {
            lock (stateLock) {
                if (!isOpen) return;
                CloseLocked();
            }
        }

        // Cycles to the next wheel in both Normal Mode and Edit Mode (ignored while recording a slot).
        public void CycleWheel() {
            lock (stateLock) {
                if (!isOpen || recordingDir != RadialDir.None) return;
                SwitchToNextWheelLocked();
            }
        }

        public void HandleRadialKey(RadialKey key, bool isDown) {
            if (key == RadialKey.Escape) {
                if (isDown) Close();
                return;
            }

            if (key == RadialKey.Menu) {
                HandleMenuKey(isDown);
                return;
            }

            if (key == RadialKey.Home) {
                HandleHomeKey(isDown);
                return;
            }

            RadialDir dir = KeyToDir(key);
            if (dir != RadialDir.None) {
                HandleArrowKey(key, dir, isDown);
            }
        }

        private void HandleMenuKey(bool isDown) {
            lock (stateLock) {
                if (isDown) {
                    if (!isOpen) {
                        // Open Wheel 1 in Normal Mode
                        if (wheels.Count == 0) wheels.Add(new RadialWheelConfig());
                        currentWheelIndex = 0;
                        isEditMode = false;
                        SetRecordingDirLocked(RadialDir.None);
                        StopScrollRepeatLocked();
                        recordingPreview = "";
                        highlightDir = RadialDir.None;
                        toastText = "";
                        isOpen = true;
                        RenderLocked(true);
                        Console.WriteLine("[WHEEL] Opened (1/" + wheels.Count + ")");
                    } else if (!isEditMode) {
                        // Normal Mode: Menu immediately closes wheel
                        CloseLocked();
                    } else {
                        // Edit Mode: short press closes wheel; long press >= 1.5s adds new empty wheel if all full
                        StartHoldLocked(RadialKey.Menu, HoldActionKind.AddWheel, RadialDir.None);
                    }
                } else {
                    // KeyUp
                    if (isOpen && isEditMode && activeHoldKey == RadialKey.Menu) {
                        bool treatAsShort = ShouldTriggerShortPressOnReleaseLocked();
                        CancelHoldLocked();
                        if (treatAsShort) {
                            // Short press Menu in Edit Mode -> close wheel & exit Edit Mode
                            CloseLocked();
                        } else {
                            RenderLocked(false);
                        }
                    }
                }
            }
        }

        private void HandleHomeKey(bool isDown) {
            lock (stateLock) {
                if (!isOpen) return;

                if (isDown) {
                    // In both Normal & Edit modes: short press switches wheel, long press >= 1.5s toggles Edit Mode
                    StartHoldLocked(RadialKey.Home, HoldActionKind.ToggleEdit, RadialDir.None);
                } else {
                    if (activeHoldKey == RadialKey.Home) {
                        bool treatAsShort = ShouldTriggerShortPressOnReleaseLocked();
                        CancelHoldLocked();
                        if (treatAsShort) {
                            // Short press Home (released before progress bar appeared) -> cycle to next wheel
                            SwitchToNextWheelLocked();
                        } else {
                            // Released after progress bar appeared (or after long-press fired) -> no-op
                            RenderLocked(false);
                        }
                    }
                }
            }
        }

        private void HandleArrowKey(RadialKey key, RadialDir dir, bool isDown) {
            string actionToSend = null;
            bool closeAfter = false;
            int flashMs = (config.radialMenu != null && config.radialMenu.flashMs > 0) ? config.radialMenu.flashMs : 150;

            lock (stateLock) {
                if (!isOpen) return;

                if (!isEditMode) {
                    if (!isDown) {
                        if (activeScrollKey == key) {
                            StopScrollRepeatLocked();
                            highlightDir = RadialDir.None;
                            RenderLocked(false);
                        }
                        return;
                    }
                    StopScrollRepeatLocked();
                    RadialWheelConfig wheel = wheels[currentWheelIndex];
                    RadialSlotConfig slot = wheel.GetSlot((int)dir);
                    int seq = Interlocked.Increment(ref highlightSeq);
                    highlightDir = dir;
                    RenderLocked(false);

                    bool isScroll = false;
                    if (slot != null && !string.IsNullOrEmpty(slot.hotkey)) {
                        Console.WriteLine("[WHEEL] Triggered Wheel " + (currentWheelIndex + 1) + "/" + wheels.Count +
                                          " " + dir + " -> " + slot.hotkey);
                        actionToSend = slot.hotkey;
                        closeAfter = (config.radialMenu != null && config.radialMenu.closeAfterSelect);
                        isScroll = (!closeAfter && InputBridge.IsScrollAction(slot.hotkey));
                    } else {
                        Console.WriteLine("[WHEEL] Wheel " + (currentWheelIndex + 1) + "/" + wheels.Count + " " + dir + " is empty");
                    }

                    if (isScroll) {
                        // Keep glowing and smoothly repeat scroll while direction key is held
                        activeScrollKey = key;
                        activeScrollAction = slot.hotkey;
                        scrollRepeatTimer.Change(240, 85);
                    } else if (!closeAfter) {
                        ScheduleClearHighlight(seq, currentWheelIndex, flashMs);
                    }
                } else {
                    // Edit Mode (not recording): short press enters slot recording; long press >= 1.5s clears slot
                    if (isDown) {
                        StartHoldLocked(key, HoldActionKind.ClearSlot, dir);
                    } else {
                        if (activeHoldKey == key) {
                            bool treatAsShort = ShouldTriggerShortPressOnReleaseLocked();
                            CancelHoldLocked();
                            if (treatAsShort) {
                                // Short press -> enter keyboard/mouse recording for this sector
                                recordingPreview = "";
                                highlightDir = RadialDir.None;
                                toastText = "";
                                SetRecordingDirLocked(dir);
                                Console.WriteLine("[WHEEL] Recording Wheel " + (currentWheelIndex + 1) + "/" + wheels.Count + " " + dir);
                                RenderLocked(false);
                            } else {
                                RenderLocked(false);
                            }
                        }
                    }
                }
            }

            if (!string.IsNullOrEmpty(actionToSend) && executeActionCallback != null) {
                if (closeAfter) {
                    Thread.Sleep(flashMs);
                    Close();
                    Thread.Sleep(20);
                }
                executeActionCallback(actionToSend);
            }
        }

        public void HandleRecordPreview(string preview) {
            lock (stateLock) {
                if (!IsRecordingSlot) return;
                recordingPreview = preview ?? "";
                RenderLocked(false);
            }
        }

        public void HandleRecordCaptured(string combo) {
            lock (stateLock) {
                if (!IsRecordingSlot) return;
                RadialDir dir = recordingDir;
                RadialWheelConfig wheel = wheels[currentWheelIndex];
                wheel.GetSlot((int)dir).hotkey = combo ?? "";

                SetRecordingDirLocked(RadialDir.None);
                recordingPreview = "";
                highlightDir = dir;

                SaveConfigLocked();
                Console.WriteLine("[WHEEL] Bound Wheel " + (currentWheelIndex + 1) + "/" + wheels.Count + " " + dir + " = " + combo);

                string disp = InputBridge.FormatComboForDisplay(combo);
                SetToastLocked("已绑定 " + disp, 1400);
                int seq = Interlocked.Increment(ref highlightSeq);
                ScheduleClearHighlight(seq, currentWheelIndex, 220);
                RenderLocked(false);
            }
        }

        public void HandleRecordCancelled() {
            lock (stateLock) {
                if (!IsRecordingSlot) return;
                Console.WriteLine("[WHEEL] Cancelled recording for " + recordingDir);
                SetRecordingDirLocked(RadialDir.None);
                recordingPreview = "";
                SetToastLocked("已取消编辑该分区", 1000);
                RenderLocked(false);
            }
        }

        public void HandleRecordAbortClose() {
            Close();
        }

        private double GetProgressShowThresholdMsLocked() {
            int longMs = (config.radialMenu != null && config.radialMenu.longPressMs > 0) ? config.radialMenu.longPressMs : 1500;
            return Math.Min(300.0, longMs * 0.25);
        }

        // Only counts as a short press if released BEFORE the progress ring appeared (and before long-press threshold).
        private bool ShouldTriggerShortPressOnReleaseLocked() {
            if (activeHoldFired || activeHoldProgressShown) return false;
            double elapsedMs = (DateTime.UtcNow - activeHoldStartUtc).TotalMilliseconds;
            return elapsedMs < GetProgressShowThresholdMsLocked();
        }

        private void StartHoldLocked(RadialKey key, HoldActionKind kind, RadialDir dir) {
            activeHoldSeq++;
            activeHoldKey = key;
            activeHoldKind = kind;
            activeHoldDir = dir;
            activeHoldStartUtc = DateTime.UtcNow;
            activeHoldFired = false;
            activeHoldProgressShown = false;
            activeHoldProgress = 0f;
            holdTimer.Change(40, 40);
        }

        private void CancelHoldLocked() {
            activeHoldSeq++;
            activeHoldKey = 0;
            activeHoldKind = HoldActionKind.None;
            activeHoldDir = RadialDir.None;
            activeHoldFired = false;
            activeHoldProgressShown = false;
            activeHoldProgress = 0f;
            holdTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        private void OnHoldTimerTick(object state) {
            lock (stateLock) {
                if (!isOpen || activeHoldKind == HoldActionKind.None || activeHoldFired) {
                    holdTimer.Change(Timeout.Infinite, Timeout.Infinite);
                    return;
                }

                int longMs = (config.radialMenu != null && config.radialMenu.longPressMs > 0) ? config.radialMenu.longPressMs : 1500;
                double elapsedMs = (DateTime.UtcNow - activeHoldStartUtc).TotalMilliseconds;

                // Determine whether visual progress should be shown for ClearSlot / AddWheel
                bool canShowProgress = true;
                if (activeHoldKind == HoldActionKind.ClearSlot) {
                    var slot = wheels[currentWheelIndex].GetSlot((int)activeHoldDir);
                    if (slot == null || string.IsNullOrEmpty(slot.hotkey)) canShowProgress = false;
                } else if (activeHoldKind == HoldActionKind.AddWheel) {
                    if (!AllWheelsFullLocked()) canShowProgress = false;
                }

                if (elapsedMs < longMs) {
                    double showThresholdMs = GetProgressShowThresholdMsLocked();
                    if (elapsedMs >= showThresholdMs) {
                        activeHoldProgressShown = true;
                        if (canShowProgress) {
                            activeHoldProgress = (float)Math.Min(0.99, (elapsedMs - showThresholdMs) / Math.Max(1.0, longMs - showThresholdMs));
                            RenderLocked(false);
                        }
                    }
                    return;
                }

                // Reached 3.0s threshold! Fire long-press action immediately.
                activeHoldFired = true;
                activeHoldProgress = 0f;
                HoldActionKind kind = activeHoldKind;
                RadialDir dir = activeHoldDir;
                holdTimer.Change(Timeout.Infinite, Timeout.Infinite);

                if (kind == HoldActionKind.ToggleEdit) {
                    if (!isEditMode) {
                        StopScrollRepeatLocked();
                        isEditMode = true;
                        SetRecordingDirLocked(RadialDir.None);
                        recordingPreview = "";
                        Console.WriteLine("[WHEEL] Entered Edit Mode");
                        SetToastLocked("已进入编辑模式", 1400);
                    } else {
                        // Exiting Edit Mode counts as "leaving" the new wheel if still empty
                        bool deletedEmpty = CleanupEmptyNewWheelOnLeaveLocked(false);
                        isEditMode = false;
                        SetRecordingDirLocked(RadialDir.None);
                        recordingPreview = "";
                        Console.WriteLine("[WHEEL] Exited Edit Mode" + (deletedEmpty ? " (removed empty wheel)" : ""));
                        SetToastLocked(deletedEmpty ? "已退出编辑（空轮盘已移除）" : "已退出编辑模式", 1500);
                    }
                    RenderLocked(false);
                } else if (kind == HoldActionKind.ClearSlot) {
                    var slot = wheels[currentWheelIndex].GetSlot((int)dir);
                    if (slot != null && !string.IsNullOrEmpty(slot.hotkey)) {
                        slot.hotkey = "";
                        SaveConfigLocked();
                        Console.WriteLine("[WHEEL] Cleared Wheel " + (currentWheelIndex + 1) + "/" + wheels.Count + " " + dir);
                        SetToastLocked("已清除该分区按键", 1300);
                    } else {
                        SetToastLocked("该分区本来就是空的", 1100);
                    }
                    RenderLocked(false);
                } else if (kind == HoldActionKind.AddWheel) {
                    if (AllWheelsFullLocked()) {
                        var newWheel = new RadialWheelConfig();
                        wheels.Add(newWheel);
                        currentWheelIndex = wheels.Count - 1;
                        Console.WriteLine("[WHEEL] Added new empty wheel (" + (currentWheelIndex + 1) + "/" + wheels.Count + ")");
                        SetToastLocked("已新增空白轮盘（请分配按键）", 1800);
                    } else {
                        Console.WriteLine("[WHEEL] Cannot add wheel: existing wheels not all full");
                        SetToastLocked("现有轮盘全填满后才可新增", 1800);
                    }
                    RenderLocked(false);
                }
            }
        }

        private void SwitchToNextWheelLocked() {
            if (wheels.Count == 0) return;

            // In Edit Mode, leaving ANY completely empty wheel (whether newly added or emptied) deletes it
            if (isEditMode && wheels.Count > 1 && wheels[currentWheelIndex].IsCompletelyEmpty()) {
                int removedIdx = currentWheelIndex;
                wheels.RemoveAt(removedIdx);
                currentWheelIndex = removedIdx % wheels.Count;
                SaveConfigLocked();
                Console.WriteLine("[WHEEL] Left empty wheel -> deleted, switched to " + (currentWheelIndex + 1) + "/" + wheels.Count);
                SetToastLocked("空轮盘已自动移除", 1500);
                RenderLocked(false);
                return;
            }

            currentWheelIndex = (currentWheelIndex + 1) % wheels.Count;
            Console.WriteLine("[WHEEL] Switched -> " + (currentWheelIndex + 1) + "/" + wheels.Count);
            RenderLocked(false);
        }

        // Removes ALL completely empty wheels (whether newly added or cleared to empty in Edit Mode),
        // keeping at least one wheel if every wheel was wiped.
        private bool CleanupEmptyNewWheelOnLeaveLocked(bool isSwitchingAway) {
            bool anyRemoved = false;
            for (int i = wheels.Count - 1; i >= 0; i--) {
                if (wheels.Count <= 1) break;
                if (wheels[i].IsCompletelyEmpty()) {
                    wheels.RemoveAt(i);
                    anyRemoved = true;
                    if (i < currentWheelIndex) {
                        currentWheelIndex--;
                    }
                }
            }
            if (currentWheelIndex >= wheels.Count) currentWheelIndex = wheels.Count - 1;
            if (currentWheelIndex < 0) currentWheelIndex = 0;

            if (anyRemoved) {
                SaveConfigLocked();
            }
            return anyRemoved;
        }

        private bool AllWheelsFullLocked() {
            if (wheels.Count == 0) return false;
            for (int i = 0; i < wheels.Count; i++) {
                if (!wheels[i].IsCompletelyFull()) return false;
            }
            return true;
        }

        private void CloseLocked() {
            CancelHoldLocked();
            StopScrollRepeatLocked();
            CleanupEmptyNewWheelOnLeaveLocked(false);
            isOpen = false;
            isEditMode = false;
            SetRecordingDirLocked(RadialDir.None);
            recordingPreview = "";
            highlightDir = RadialDir.None;
            toastText = "";
            currentWheelIndex = 0;
            if (trayIcon != null) trayIcon.HideRadialWheel();
            Console.WriteLine("[WHEEL] Closed");
        }

        private void SaveConfigLocked() {
            // Persist all non-empty wheels (keep at least 1 wheel if all empty)
            var toSave = new List<RadialWheelConfig>();
            for (int i = 0; i < wheels.Count; i++) {
                if (!wheels[i].IsCompletelyEmpty()) toSave.Add(wheels[i]);
            }
            if (toSave.Count == 0 && wheels.Count > 0) {
                toSave.Add(wheels[0]);
            }
            if (config.radialMenu != null) {
                config.radialMenu.wheels = toSave.ToArray();
            }
            if (!string.IsNullOrEmpty(configPath)) {
                config.Save(configPath);
            }
        }

        private void SetToastLocked(string msg, int durationMs) {
            toastText = msg ?? "";
            int seq = Interlocked.Increment(ref toastSeq);
            ThreadPool.QueueUserWorkItem(_ => {
                Thread.Sleep(durationMs);
                lock (stateLock) {
                    if (Volatile.Read(ref toastSeq) != seq) return;
                    toastText = "";
                    if (isOpen) RenderLocked(false);
                }
            });
        }

        private void ScheduleClearHighlight(int expectedSeq, int expectedIdx, int delayMs) {
            ThreadPool.QueueUserWorkItem(_ => {
                Thread.Sleep(delayMs);
                lock (stateLock) {
                    if (!isOpen || currentWheelIndex != expectedIdx) return;
                    if (Volatile.Read(ref highlightSeq) != expectedSeq) return;
                    highlightDir = RadialDir.None;
                    RenderLocked(false);
                }
            });
        }

        private void RenderLocked(bool freshOpen) {
            if (trayIcon == null || !isOpen || wheels.Count == 0) return;
            if (currentWheelIndex < 0 || currentWheelIndex >= wheels.Count) currentWheelIndex = 0;
            var st = new RadialViewState {
                Wheel = wheels[currentWheelIndex],
                WheelIndex = currentWheelIndex,
                WheelCount = wheels.Count,
                HighlightDir = highlightDir,
                IsEditMode = isEditMode,
                CanAddWheel = isEditMode && AllWheelsFullLocked(),
                RecordingDir = recordingDir,
                RecordingPreview = recordingPreview,
                HoldKind = activeHoldProgress > 0f ? activeHoldKind : HoldActionKind.None,
                HoldDir = activeHoldDir,
                HoldProgress = activeHoldProgress,
                LongPressSecText = FormatLongPressSec(),
                ToastText = toastText
            };
            trayIcon.ShowRadialState(st, freshOpen);
        }

        private string FormatLongPressSec() {
            int ms = (config.radialMenu != null && config.radialMenu.longPressMs > 0) ? config.radialMenu.longPressMs : 1500;
            double sec = ms / 1000.0;
            return (Math.Abs(sec - Math.Round(sec)) < 0.01) ? ((int)Math.Round(sec)).ToString() + "s" : sec.ToString("0.0") + "s";
        }

        private static RadialDir KeyToDir(RadialKey key) {
            if (key == RadialKey.Up) return RadialDir.Up;
            if (key == RadialKey.Right) return RadialDir.Right;
            if (key == RadialKey.Down) return RadialDir.Down;
            if (key == RadialKey.Left) return RadialDir.Left;
            return RadialDir.None;
        }
    }
}
