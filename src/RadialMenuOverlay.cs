using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace VibeRemote {
    public enum RadialDir {
        None = -1,
        Up = 0,
        Right = 1,
        Down = 2,
        Left = 3
    }

    public enum HoldActionKind {
        None = 0,
        ToggleEdit = 1,
        ClearSlot = 2,
        AddWheel = 3
    }

    public class RadialViewState {
        public RadialWheelConfig Wheel;
        public int WheelIndex;
        public int WheelCount;
        public RadialDir HighlightDir;
        public bool IsEditMode;
        public bool CanAddWheel;
        public RadialDir RecordingDir;
        public string RecordingPreview;
        public HoldActionKind HoldKind;
        public RadialDir HoldDir;
        public float HoldProgress; // 0..1
        public string LongPressSecText;
        public string ToastText;

        public RadialViewState() {
            HighlightDir = RadialDir.None;
            RecordingDir = RadialDir.None;
            HoldDir = RadialDir.None;
            HoldKind = HoldActionKind.None;
            LongPressSecText = "1.5s";
        }
    }

    public class OverlayUiState {
        public bool GuideMinimized;
        public bool HoverCenter;
        public bool HoverGuideToggle;
        public bool HoverClose;
        public bool HoverResize;
        public bool HoverWheelPill;
        public RadialDir HoverSector;
        public RadialDir PressedSector;
        public RectangleF MinimizeBtnRect;
        public RectangleF MiniBadgeRect;
        public RectangleF CloseBtnRect;
        public RectangleF ResizeBtnRect;
        public RectangleF WheelPillRect;

        public OverlayUiState() {
            HoverSector = RadialDir.None;
            PressedSector = RadialDir.None;
        }
    }

    // Per-Monitor HiDPI, non-activating Liquid Glass radial wheel HUD.
    // Supports:
    //  - Center hub drag-to-move (SizeAll cursor) in both Normal and Edit modes
    //  - Top-right circular Close (X) button (does not overlap minimized guide badge)
    //  - Bottom-left diagonal Resize handle (SizeNESW cursor) with wheel top-right pinned as fixed anchor,
    //    proportional aspect-locked scaling, min/max bounds, and dynamic font scaling
    //  - Independent minimize/restore for Normal Mode and Edit Mode right-side guide cards
    //  - Click-through everywhere else (HTTRANSPARENT), never steals focus (MA_NOACTIVATE)
    public class RadialMenuOverlay : Form {
        const int WS_EX_LAYERED = 0x00080000;
        const int WS_EX_TOPMOST = 0x00000008;
        const int WS_EX_TOOLWINDOW = 0x00000080;
        const int WS_EX_NOACTIVATE = 0x08000000;
        const int WS_EX_TRANSPARENT = 0x00000020;
        const int GWL_EXSTYLE = -20;
        const uint SWP_NOSIZE = 0x0001;
        const uint SWP_NOMOVE = 0x0002;
        const uint SWP_NOZORDER = 0x0004;
        const uint SWP_NOACTIVATE = 0x0010;
        const uint SWP_FRAMECHANGED = 0x0020;
        const int SW_SHOWNOACTIVATE = 4;
        const int SW_HIDE = 0;
        const byte AC_SRC_OVER = 0x00;
        const byte AC_SRC_ALPHA = 0x01;
        const int ULW_ALPHA = 0x00000002;

        const int WM_NCHITTEST = 0x0084;
        const int WM_MOUSEACTIVATE = 0x0021;
        const int WM_SETCURSOR = 0x0020;
        const int HTCLIENT = 1;
        const int HTTRANSPARENT = -1;
        const int MA_NOACTIVATE = 3;

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        struct SIZE { public int CX, CY; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct BLENDFUNCTION {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hDC);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObj);
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UpdateLayeredWindow(
            IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")]
        static extern bool UpdateLayeredWindow(
            IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, IntPtr psize,
            IntPtr hdcSrc, IntPtr pptSrc, int crKey, IntPtr pblend, int dwFlags);

        const float LogicalWheelCx = 200f;
        const float LogicalWheelCy = 192f;
        const float LogicalOuterR = 168f;
        const float LogicalInnerR = 50f;
        const float LogicalW = 716f;
        const float LogicalH = 456f;

        // Fixed anchor for diagonal scaling: top-right corner of the wheel's bounding box
        const float AnchorLogicalX = LogicalWheelCx + LogicalOuterR; // 368
        const float AnchorLogicalY = LogicalWheelCy - LogicalOuterR; // 24

        const float MinZoom = 0.65f;
        const float MaxZoom = 1.45f;

        private readonly Action onCloseRequested;
        private readonly Action<RadialDir, bool> onSectorMouseEvent;
        private readonly Action onCycleWheelRequested;
        private volatile bool clickThroughActive;

        private Bitmap cachedBlurredBackdrop;
        private bool cachedIsLightBg = true;
        private float dpiScale = 1.0f;
        private float userZoom = 1.0f;
        private float currentScale = 1.0f; // dpiScale * userZoom
        private int physW = 716;
        private int physH = 456;

        // Current view & interactive UI state
        private RadialViewState lastViewState;
        private bool normalGuideMinimized;
        private bool editGuideMinimized;
        private bool hoverCenter;
        private bool hoverGuideToggle;
        private bool hoverClose;
        private bool hoverResize;
        private bool hoverWheelPill;
        private RadialDir hoverSector = RadialDir.None;
        private RadialDir pressedSector = RadialDir.None;
        private RectangleF currentMinimizeBtnRect = RectangleF.Empty;
        private RectangleF currentMiniBadgeRect = RectangleF.Empty;
        private RectangleF currentCloseBtnRect = RectangleF.Empty;
        private RectangleF currentResizeBtnRect = RectangleF.Empty;
        private RectangleF currentWheelPillRect = RectangleF.Empty;

        // Drag-to-move state
        private bool isDragging;
        private Point dragStartMouseScreen;
        private Point dragStartWindowPos;
        private bool hasCustomPosition;
        private Point customWindowPos;

        // Diagonal resize state (anchored at wheel top-right)
        private bool isResizing;
        private double resizeAnchorScreenX;
        private double resizeAnchorScreenY;
        private float resizeStartZoom;
        private double resizeStartDiagDist;
        private DateTime lastResizeRenderUtc = DateTime.MinValue;

        public RadialMenuOverlay(Action closeCallback, Action<RadialDir, bool> sectorMouseCallback, Action cycleWheelCallback) {
            onCloseRequested = closeCallback;
            onSectorMouseEvent = sectorMouseCallback;
            onCycleWheelRequested = cycleWheelCallback;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(716, 456);
            TopMost = true;
        }

        protected override bool ShowWithoutActivation {
            get { return true; }
        }

        protected override CreateParams CreateParams {
            get {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                return cp;
            }
        }

        private bool IsCurrentGuideMinimized(RadialViewState st) {
            if (st == null) return false;
            return st.IsEditMode ? editGuideMinimized : normalGuideMinimized;
        }

        private bool IsPointInCenterHub(float px, float py) {
            float cx = LogicalWheelCx * currentScale;
            float cy = LogicalWheelCy * currentScale;
            float r = LogicalInnerR * currentScale;
            float dx = px - cx;
            float dy = py - cy;
            return (dx * dx + dy * dy) <= (r * r);
        }

        private bool IsPointInCloseBtn(float px, float py) {
            return !currentCloseBtnRect.IsEmpty && currentCloseBtnRect.Contains(px, py);
        }

        private bool IsPointInResizeBtn(float px, float py) {
            return !currentResizeBtnRect.IsEmpty && currentResizeBtnRect.Contains(px, py);
        }

        // Temporarily toggles true cross-process click-through (WS_EX_TRANSPARENT + SWP_FRAMECHANGED)
        // while injecting synthetic mouse/scroll actions so Windows 11 DWM delivers WM_MOUSEWHEEL / clicks underneath.
        public void SetClickThrough(bool enabled) {
            clickThroughActive = enabled;
            if (!IsHandleCreated) return;
            int ex = GetWindowLong(Handle, GWL_EXSTYLE);
            int next = enabled ? (ex | WS_EX_TRANSPARENT) : (ex & ~WS_EX_TRANSPARENT);
            if (next != ex) {
                SetWindowLong(Handle, GWL_EXSTYLE, next);
                SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
            }
        }

        private bool IsPointInWheelPill(float px, float py) {
            return lastViewState != null && lastViewState.RecordingDir == RadialDir.None &&
                   !currentWheelPillRect.IsEmpty && currentWheelPillRect.Contains(px, py);
        }

        private bool IsPointInGuideToggle(float px, float py) {
            if (lastViewState == null) return false;
            if (IsCurrentGuideMinimized(lastViewState)) {
                return !currentMiniBadgeRect.IsEmpty && currentMiniBadgeRect.Contains(px, py);
            }
            return !currentMinimizeBtnRect.IsEmpty && currentMinimizeBtnRect.Contains(px, py);
        }

        // Hit-test the 4 ring sectors ONLY in Normal Mode (not Edit Mode, not Recording).
        private RadialDir HitTestNormalSector(float px, float py) {
            if (lastViewState == null || lastViewState.IsEditMode || lastViewState.RecordingDir != RadialDir.None) {
                return RadialDir.None;
            }
            float cx = LogicalWheelCx * currentScale;
            float cy = LogicalWheelCy * currentScale;
            float innerR = LogicalInnerR * currentScale;
            float outerR = LogicalOuterR * currentScale;
            float dx = px - cx;
            float dy = py - cy;
            float distSq = dx * dx + dy * dy;
            if (distSq <= innerR * innerR || distSq > outerR * outerR) {
                return RadialDir.None;
            }
            if (Math.Abs(dx) >= Math.Abs(dy)) {
                return dx >= 0f ? RadialDir.Right : RadialDir.Left;
            }
            return dy < 0f ? RadialDir.Up : RadialDir.Down;
        }

        protected override void WndProc(ref Message m) {
            if (m.Msg == WM_MOUSEACTIVATE) {
                m.Result = (IntPtr)MA_NOACTIVATE;
                return;
            }

            if (m.Msg == WM_NCHITTEST) {
                if (isDragging || isResizing) {
                    m.Result = (IntPtr)HTCLIENT;
                    return;
                }
                if (clickThroughActive || InputBridge.IsSyntheticMouseActive()) {
                    m.Result = (IntPtr)HTTRANSPARENT;
                    return;
                }
                if (pressedSector != RadialDir.None) {
                    m.Result = (IntPtr)HTCLIENT;
                    return;
                }
                if (lastViewState == null || lastViewState.RecordingDir != RadialDir.None) {
                    m.Result = (IntPtr)HTTRANSPARENT;
                    return;
                }

                long lp = m.LParam.ToInt64();
                int sx = (short)(lp & 0xFFFF);
                int sy = (short)((lp >> 16) & 0xFFFF);
                float px = sx - Left;
                float py = sy - Top;

                if (IsPointInCenterHub(px, py) ||
                    IsPointInCloseBtn(px, py) ||
                    IsPointInResizeBtn(px, py) ||
                    IsPointInGuideToggle(px, py) ||
                    IsPointInWheelPill(px, py) ||
                    HitTestNormalSector(px, py) != RadialDir.None) {
                    m.Result = (IntPtr)HTCLIENT;
                } else {
                    m.Result = (IntPtr)HTTRANSPARENT;
                }
                return;
            }

            if (m.Msg == WM_SETCURSOR) {
                if (isDragging) {
                    Cursor.Current = Cursors.SizeAll;
                    m.Result = (IntPtr)1;
                    return;
                }
                if (isResizing) {
                    Cursor.Current = Cursors.SizeNESW;
                    m.Result = (IntPtr)1;
                    return;
                }
                Point cur = Cursor.Position;
                float px = cur.X - Left;
                float py = cur.Y - Top;
                if (IsPointInCenterHub(px, py)) {
                    Cursor.Current = Cursors.SizeAll;
                    m.Result = (IntPtr)1;
                    return;
                }
                if (IsPointInResizeBtn(px, py)) {
                    Cursor.Current = Cursors.SizeNESW;
                    m.Result = (IntPtr)1;
                    return;
                }
                if (IsPointInCloseBtn(px, py) || IsPointInGuideToggle(px, py) || IsPointInWheelPill(px, py) || HitTestNormalSector(px, py) != RadialDir.None) {
                    Cursor.Current = Cursors.Hand;
                    m.Result = (IntPtr)1;
                    return;
                }
            }

            base.WndProc(ref m);
        }

        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if (isDragging) {
                Point cur = Cursor.Position;
                int nx = dragStartWindowPos.X + (cur.X - dragStartMouseScreen.X);
                int ny = dragStartWindowPos.Y + (cur.Y - dragStartMouseScreen.Y);
                MoveWindowFast(nx, ny);
                Cursor = Cursors.SizeAll;
                return;
            }

            if (isResizing) {
                float clampedZoom = ComputeZoomFromCursor(Cursor.Position);
                DateTime now = DateTime.UtcNow;
                if (Math.Abs(clampedZoom - userZoom) >= 0.008f && (now - lastResizeRenderUtc).TotalMilliseconds >= 16.0) {
                    lastResizeRenderUtc = now;
                    ApplyZoomAroundTopRightAnchor(clampedZoom);
                }
                Cursor = Cursors.SizeNESW;
                return;
            }

            bool inCenter = IsPointInCenterHub(e.X, e.Y);
            bool inResize = !inCenter && IsPointInResizeBtn(e.X, e.Y);
            bool inClose = !inCenter && !inResize && IsPointInCloseBtn(e.X, e.Y);
            bool inToggle = !inCenter && !inResize && !inClose && IsPointInGuideToggle(e.X, e.Y);
            bool inPill = !inCenter && !inResize && !inClose && !inToggle && IsPointInWheelPill(e.X, e.Y);
            RadialDir inSector = (!inCenter && !inResize && !inClose && !inToggle && !inPill) ? HitTestNormalSector(e.X, e.Y) : RadialDir.None;

            if (inCenter) Cursor = Cursors.SizeAll;
            else if (inResize) Cursor = Cursors.SizeNESW;
            else if (inClose || inToggle || inPill || inSector != RadialDir.None) Cursor = Cursors.Hand;
            else Cursor = Cursors.Default;

            if (inCenter != hoverCenter || inResize != hoverResize || inClose != hoverClose ||
                inToggle != hoverGuideToggle || inPill != hoverWheelPill || inSector != hoverSector) {
                hoverCenter = inCenter;
                hoverResize = inResize;
                hoverClose = inClose;
                hoverGuideToggle = inToggle;
                hoverWheelPill = inPill;
                hoverSector = inSector;
                RedrawCurrent();
            }
        }

        protected override void OnMouseLeave(EventArgs e) {
            base.OnMouseLeave(e);
            if (!isDragging && !isResizing && !clickThroughActive && pressedSector == RadialDir.None &&
                (hoverCenter || hoverResize || hoverClose || hoverGuideToggle || hoverWheelPill || hoverSector != RadialDir.None)) {
                hoverCenter = false;
                hoverResize = false;
                hoverClose = false;
                hoverGuideToggle = false;
                hoverWheelPill = false;
                hoverSector = RadialDir.None;
                Cursor = Cursors.Default;
                RedrawCurrent();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || lastViewState == null) return;
            if (lastViewState.RecordingDir != RadialDir.None) return;
            if (clickThroughActive || InputBridge.IsSyntheticMouseActive()) return;

            if (IsPointInCloseBtn(e.X, e.Y)) {
                hoverClose = false;
                hoverWheelPill = false;
                hoverSector = RadialDir.None;
                if (onCloseRequested != null) onCloseRequested();
                return;
            }

            if (IsPointInResizeBtn(e.X, e.Y)) {
                isResizing = true;
                hoverResize = true;
                hoverWheelPill = false;
                hoverSector = RadialDir.None;
                Point cur = Cursor.Position;
                resizeAnchorScreenX = Left + AnchorLogicalX * currentScale;
                resizeAnchorScreenY = Top + AnchorLogicalY * currentScale;
                resizeStartZoom = userZoom;
                const double invSqrt2 = 0.7071067811865475;
                double d0 = (resizeAnchorScreenX - cur.X) * invSqrt2 + (cur.Y - resizeAnchorScreenY) * invSqrt2;
                resizeStartDiagDist = Math.Max(40.0, d0);
                Capture = true;
                Cursor = Cursors.SizeNESW;
                return;
            }

            if (IsPointInCenterHub(e.X, e.Y)) {
                isDragging = true;
                hoverCenter = true;
                hoverWheelPill = false;
                hoverSector = RadialDir.None;
                dragStartMouseScreen = Cursor.Position;
                dragStartWindowPos = Location;
                Capture = true;
                Cursor = Cursors.SizeAll;
                return;
            }

            if (IsPointInGuideToggle(e.X, e.Y)) {
                if (lastViewState.IsEditMode) {
                    editGuideMinimized = !editGuideMinimized;
                } else {
                    normalGuideMinimized = !normalGuideMinimized;
                }
                hoverGuideToggle = false;
                hoverWheelPill = false;
                hoverSector = RadialDir.None;
                RedrawCurrent();
                return;
            }

            // Both Normal Mode and Edit Mode: clicking bottom "轮盘 x/x" pill cycles to next wheel
            if (IsPointInWheelPill(e.X, e.Y)) {
                if (onCycleWheelRequested != null) onCycleWheelRequested();
                return;
            }

            // Normal Mode: clicking any sector directly executes that sector's bound key/action
            RadialDir hitSector = HitTestNormalSector(e.X, e.Y);
            if (hitSector != RadialDir.None) {
                RadialSlotConfig slot = (lastViewState.Wheel != null) ? lastViewState.Wheel.GetSlot((int)hitSector) : null;
                bool isLeftClickBinding = (slot != null && InputBridge.IsMouseLeftClickAction(slot.hotkey));
                hoverSector = hitSector;
                if (!isLeftClickBinding) {
                    pressedSector = hitSector;
                    Capture = true;
                }
                RedrawCurrent();
                if (onSectorMouseEvent != null) onSectorMouseEvent(hitSector, true);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            if (isDragging && e.Button == MouseButtons.Left) {
                isDragging = false;
                Capture = false;
                hasCustomPosition = true;
                customWindowPos = Location;
                RefreshBackdropAtCurrentPosition();
                return;
            }
            if (isResizing && e.Button == MouseButtons.Left) {
                float finalZoom = ComputeZoomFromCursor(Cursor.Position);
                if (Math.Abs(finalZoom - userZoom) >= 0.002f) {
                    ApplyZoomAroundTopRightAnchor(finalZoom);
                }
                isResizing = false;
                hoverResize = false;
                Capture = false;
                hasCustomPosition = true;
                customWindowPos = Location;
                RefreshBackdropAtCurrentPosition();
                return;
            }
            if (pressedSector != RadialDir.None && e.Button == MouseButtons.Left) {
                RadialDir released = pressedSector;
                pressedSector = RadialDir.None;
                Capture = false;
                hoverSector = HitTestNormalSector(e.X, e.Y);
                RedrawCurrent();
                if (onSectorMouseEvent != null) onSectorMouseEvent(released, false);
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e);
            if (pressedSector != RadialDir.None && !Capture) {
                RadialDir released = pressedSector;
                pressedSector = RadialDir.None;
                RedrawCurrent();
                if (onSectorMouseEvent != null) onSectorMouseEvent(released, false);
            }
        }

        private float ComputeZoomFromCursor(Point cur) {
            // Projection along down-left diagonal (-1/sqrt2, +1/sqrt2) from fixed top-right wheel anchor
            const double invSqrt2 = 0.7071067811865475;
            double d = (resizeAnchorScreenX - cur.X) * invSqrt2 + (cur.Y - resizeAnchorScreenY) * invSqrt2;
            float rawZoom = resizeStartZoom * (float)(d / resizeStartDiagDist);
            return Math.Max(MinZoom, Math.Min(MaxZoom, rawZoom));
        }

        private void ApplyZoomAroundTopRightAnchor(float newZoom) {
            userZoom = newZoom;
            currentScale = dpiScale * userZoom;
            physW = (int)Math.Round(LogicalW * currentScale);
            physH = (int)Math.Round(LogicalH * currentScale);

            int newLeft = (int)Math.Round(resizeAnchorScreenX - AnchorLogicalX * currentScale);
            int newTop = (int)Math.Round(resizeAnchorScreenY - AnchorLogicalY * currentScale);

            // Commit position + size + pixels in a single atomic UpdateLayeredWindow frame (zero anchor jitter)
            RedrawCurrentAt(newLeft, newTop);
            if (Left != newLeft || Top != newTop) {
                Location = new Point(newLeft, newTop);
            }
            if (Width != physW || Height != physH) {
                Size = new Size(physW, physH);
            }
        }

        private void MoveWindowFast(int nx, int ny) {
            Location = new Point(nx, ny);
            if (IsHandleCreated) {
                var dst = new POINT { X = nx, Y = ny };
                UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero, 0);
            }
        }

        private void RefreshBackdropAtCurrentPosition() {
            if (lastViewState == null || !IsHandleCreated) return;
            ShowWindow(Handle, SW_HIDE);
            CaptureFrostedBackdrop();
            RedrawCurrent();
            ShowWindow(Handle, SW_SHOWNOACTIVATE);
        }

        private void RedrawCurrent() {
            RedrawCurrentAt(Left, Top);
        }

        private void RedrawCurrentAt(int dstX, int dstY) {
            if (lastViewState == null || !IsHandleCreated) return;
            var ui = new OverlayUiState {
                GuideMinimized = IsCurrentGuideMinimized(lastViewState),
                HoverCenter = hoverCenter,
                HoverGuideToggle = hoverGuideToggle,
                HoverClose = hoverClose,
                HoverResize = hoverResize,
                HoverWheelPill = hoverWheelPill,
                HoverSector = hoverSector,
                PressedSector = pressedSector
            };
            using (var bmp = RenderGlassBitmap(lastViewState, cachedBlurredBackdrop, cachedIsLightBg, currentScale, ui)) {
                currentMinimizeBtnRect = ui.MinimizeBtnRect;
                currentMiniBadgeRect = ui.MiniBadgeRect;
                currentCloseBtnRect = ui.CloseBtnRect;
                currentResizeBtnRect = ui.ResizeBtnRect;
                currentWheelPillRect = ui.WheelPillRect;
                ApplyLayeredBitmap(bmp, dstX, dstY);
            }
        }

        public void ShowState(RadialViewState state, bool freshOpen) {
            if (!IsHandleCreated) CreateHandle();
            lastViewState = state;

            if (state == null || state.IsEditMode || state.RecordingDir != RadialDir.None) {
                hoverSector = RadialDir.None;
                pressedSector = RadialDir.None;
            }

            if (freshOpen || cachedBlurredBackdrop == null) {
                hoverCenter = false;
                hoverGuideToggle = false;
                hoverClose = false;
                hoverResize = false;
                hoverWheelPill = false;
                hoverSector = RadialDir.None;
                pressedSector = RadialDir.None;
                isDragging = false;
                isResizing = false;
                SetClickThrough(false);
                HideWheel();
                PositionOnActiveScreen();
                CaptureFrostedBackdrop();
            }

            RedrawCurrent();
            ShowWindow(Handle, SW_SHOWNOACTIVATE);
        }

        public void HideWheel() {
            isDragging = false;
            isResizing = false;
            hoverCenter = false;
            hoverGuideToggle = false;
            hoverClose = false;
            hoverResize = false;
            hoverWheelPill = false;
            hoverSector = RadialDir.None;
            pressedSector = RadialDir.None;
            SetClickThrough(false);
            if (IsHandleCreated) {
                ShowWindow(Handle, SW_HIDE);
            }
            DisposeBackdrop();
        }

        protected override void Dispose(bool disposing) {
            if (disposing) DisposeBackdrop();
            base.Dispose(disposing);
        }

        private void DisposeBackdrop() {
            if (cachedBlurredBackdrop != null) {
                cachedBlurredBackdrop.Dispose();
                cachedBlurredBackdrop = null;
            }
        }

        private void PositionOnActiveScreen() {
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            float detectedDpi = 1.0f;
            try {
                IntPtr fg = GetForegroundWindow();
                if (fg != IntPtr.Zero) {
                    area = Screen.FromHandle(fg).WorkingArea;
                    uint dpi = GetDpiForWindow(fg);
                    if (dpi >= 96 && dpi <= 480) detectedDpi = dpi / 96.0f;
                }
            } catch {
                try {
                    uint dpi = GetDpiForWindow(Handle);
                    if (dpi >= 96 && dpi <= 480) detectedDpi = dpi / 96.0f;
                } catch { }
            }

            dpiScale = detectedDpi;
            currentScale = dpiScale * userZoom;
            physW = (int)Math.Round(LogicalW * currentScale);
            physH = (int)Math.Round(LogicalH * currentScale);
            Size = new Size(physW, physH);

            int x, y;
            if (hasCustomPosition) {
                x = customWindowPos.X;
                y = customWindowPos.Y;
                Rectangle vscreen = SystemInformation.VirtualScreen;
                int minX = vscreen.Left - (int)Math.Round(24f * currentScale);
                int maxX = vscreen.Right - (int)Math.Round((LogicalWheelCx + 180f) * currentScale);
                int minY = vscreen.Top - (int)Math.Round(20f * currentScale);
                int maxY = vscreen.Bottom - (int)Math.Round(390f * currentScale);
                if (x < minX) x = minX;
                if (x > maxX) x = maxX;
                if (y < minY) y = minY;
                if (y > maxY) y = maxY;
            } else {
                int wheelCenterOffsetX = (int)Math.Round(LogicalWheelCx * currentScale);
                x = area.Left + (area.Width / 2) - wheelCenterOffsetX;
                y = area.Top + (area.Height - physH) / 2;
                if (x + physW > area.Right - 8) x = area.Right - physW - 8;
                if (x < area.Left + 8) x = area.Left + 8;
            }
            Location = new Point(x, y);
        }

        private void CaptureFrostedBackdrop() {
            DisposeBackdrop();
            try {
                using (var raw = new Bitmap(physW, physH, PixelFormat.Format32bppArgb)) {
                    using (var g = Graphics.FromImage(raw)) {
                        g.CopyFromScreen(Left, Top, 0, 0, new Size(physW, physH), CopyPixelOperation.SourceCopy);
                    }
                    double lum;
                    cachedBlurredBackdrop = CreateFrostedBlur(raw, out lum);
                    cachedIsLightBg = (lum >= 128.0);
                }
            } catch {
                cachedBlurredBackdrop = null;
                cachedIsLightBg = true;
            }
        }

        private static Bitmap CreateFrostedBlur(Bitmap src, out double avgLuminance) {
            int dw = Math.Max(32, src.Width / 4);
            int dh = Math.Max(32, src.Height / 4);
            using (var small = new Bitmap(dw, dh, PixelFormat.Format32bppArgb)) {
                using (var g = Graphics.FromImage(small)) {
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.DrawImage(src, 0, 0, dw, dh);
                }

                BitmapData bd = small.LockBits(new Rectangle(0, 0, dw, dh), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                int stride = bd.Stride;
                int totalBytes = stride * dh;
                byte[] bufA = new byte[totalBytes];
                byte[] bufB = new byte[totalBytes];
                Marshal.Copy(bd.Scan0, bufA, 0, totalBytes);

                double lumSum = 0;
                int lumCount = 0;
                for (int y = dh / 6; y < dh * 5 / 6; y += 2) {
                    int row = y * stride;
                    for (int x = dw / 10; x < dw * 6 / 10; x += 2) {
                        int idx = row + x * 4;
                        lumSum += 0.299 * bufA[idx + 2] + 0.587 * bufA[idx + 1] + 0.114 * bufA[idx];
                        lumCount++;
                    }
                }
                avgLuminance = lumCount > 0 ? (lumSum / lumCount) : 200.0;

                int radius = 3;
                for (int pass = 0; pass < 3; pass++) {
                    BoxBlurH(bufA, bufB, dw, dh, stride, radius);
                    BoxBlurV(bufB, bufA, dw, dh, stride, radius);
                }

                for (int i = 0; i < totalBytes; i += 4) {
                    int b = bufA[i], gr = bufA[i + 1], r = bufA[i + 2];
                    int avg = (r + gr + b) / 3;
                    bufA[i]     = (byte)ClampByte(avg + (int)((b  - avg) * 1.18));
                    bufA[i + 1] = (byte)ClampByte(avg + (int)((gr - avg) * 1.18));
                    bufA[i + 2] = (byte)ClampByte(avg + (int)((r  - avg) * 1.18));
                    bufA[i + 3] = 255;
                }

                Marshal.Copy(bufA, 0, bd.Scan0, totalBytes);
                small.UnlockBits(bd);

                var blurred = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(blurred)) {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(small, 0, 0, src.Width, src.Height);
                }
                return blurred;
            }
        }

        private static void BoxBlurH(byte[] src, byte[] dst, int w, int h, int stride, int r) {
            int div = r * 2 + 1;
            for (int y = 0; y < h; y++) {
                int row = y * stride;
                int sumB = 0, sumG = 0, sumR = 0;
                for (int k = -r; k <= r; k++) {
                    int x = k < 0 ? 0 : (k >= w ? w - 1 : k);
                    int idx = row + x * 4;
                    sumB += src[idx]; sumG += src[idx + 1]; sumR += src[idx + 2];
                }
                for (int x = 0; x < w; x++) {
                    int outIdx = row + x * 4;
                    dst[outIdx] = (byte)(sumB / div);
                    dst[outIdx + 1] = (byte)(sumG / div);
                    dst[outIdx + 2] = (byte)(sumR / div);
                    dst[outIdx + 3] = 255;

                    int xAdd = x + r + 1; if (xAdd >= w) xAdd = w - 1;
                    int xSub = x - r; if (xSub < 0) xSub = 0;
                    int iAdd = row + xAdd * 4;
                    int iSub = row + xSub * 4;
                    sumB += src[iAdd] - src[iSub];
                    sumG += src[iAdd + 1] - src[iSub + 1];
                    sumR += src[iAdd + 2] - src[iSub + 2];
                }
            }
        }

        private static void BoxBlurV(byte[] src, byte[] dst, int w, int h, int stride, int r) {
            int div = r * 2 + 1;
            for (int x = 0; x < w; x++) {
                int col = x * 4;
                int sumB = 0, sumG = 0, sumR = 0;
                for (int k = -r; k <= r; k++) {
                    int y = k < 0 ? 0 : (k >= h ? h - 1 : k);
                    int idx = y * stride + col;
                    sumB += src[idx]; sumG += src[idx + 1]; sumR += src[idx + 2];
                }
                for (int y = 0; y < h; y++) {
                    int outIdx = y * stride + col;
                    dst[outIdx] = (byte)(sumB / div);
                    dst[outIdx + 1] = (byte)(sumG / div);
                    dst[outIdx + 2] = (byte)(sumR / div);
                    dst[outIdx + 3] = 255;

                    int yAdd = y + r + 1; if (yAdd >= h) yAdd = h - 1;
                    int ySub = y - r; if (ySub < 0) ySub = 0;
                    int iAdd = yAdd * stride + col;
                    int iSub = ySub * stride + col;
                    sumB += src[iAdd] - src[iSub];
                    sumG += src[iAdd + 1] - src[iSub + 1];
                    sumR += src[iAdd + 2] - src[iSub + 2];
                }
            }
        }

        private static int ClampByte(int v) {
            if (v < 0) return 0;
            if (v > 255) return 255;
            return v;
        }

        public static Bitmap RenderGlassBitmap(RadialViewState st, Bitmap frostedBackdrop, bool isLightBg, float scale, OverlayUiState ui) {
            if (ui == null) ui = new OverlayUiState();
            ui.MinimizeBtnRect = RectangleF.Empty;
            ui.MiniBadgeRect = RectangleF.Empty;
            ui.CloseBtnRect = RectangleF.Empty;
            ui.ResizeBtnRect = RectangleF.Empty;
            ui.WheelPillRect = RectangleF.Empty;

            int w = (int)Math.Round(LogicalW * scale);
            int h = (int)Math.Round(LogicalH * scale);
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);

            using (var g = Graphics.FromImage(bmp)) {
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                float cx = LogicalWheelCx * scale;
                float cy = LogicalWheelCy * scale;
                float outerR = LogicalOuterR * scale;
                float innerR = LogicalInnerR * scale;

                // 1. Soft multi-layer ambient shadow
                DrawSoftCircleShadow(g, cx, cy, outerR, scale, isLightBg);

                // 2. Main Liquid Glass disk
                using (var outerPath = new GraphicsPath()) {
                    outerPath.AddEllipse(cx - outerR, cy - outerR, outerR * 2f, outerR * 2f);

                    GraphicsState saved = g.Save();
                    g.SetClip(outerPath);

                    if (frostedBackdrop != null) {
                        g.DrawImage(frostedBackdrop, 0, 0, w, h);
                    }

                    RectangleF diskRect = new RectangleF(cx - outerR, cy - outerR, outerR * 2f, outerR * 2f);
                    if (isLightBg) {
                        Color cTop = Color.FromArgb(114, 255, 255, 255);
                        Color cMid = st.IsEditMode
                            ? Color.FromArgb(74, 255, 251, 235)
                            : Color.FromArgb(66, 240, 248, 255);
                        Color cBot = st.IsEditMode
                            ? Color.FromArgb(104, 254, 240, 199)
                            : Color.FromArgb(96, 212, 232, 255);
                        using (var tint = new LinearGradientBrush(new PointF(cx - outerR, cy - outerR), new PointF(cx + outerR, cy + outerR), cTop, cBot)) {
                            var blend = new ColorBlend(3);
                            blend.Positions = new float[] { 0.0f, 0.50f, 1.0f };
                            blend.Colors = new Color[] { cTop, cMid, cBot };
                            tint.InterpolationColors = blend;
                            g.FillRectangle(tint, diskRect);
                        }
                    } else {
                        Color cTop = st.IsEditMode ? Color.FromArgb(100, 217, 170, 90) : Color.FromArgb(95, 160, 190, 230);
                        Color cMid = st.IsEditMode ? Color.FromArgb(105, 48, 38, 24) : Color.FromArgb(96, 24, 34, 52);
                        Color cBot = Color.FromArgb(132, 16, 22, 36);
                        using (var tint = new LinearGradientBrush(new PointF(cx - outerR, cy - outerR), new PointF(cx + outerR, cy + outerR), cTop, cBot)) {
                            var blend = new ColorBlend(3);
                            blend.Positions = new float[] { 0.0f, 0.48f, 1.0f };
                            blend.Colors = new Color[] { cTop, cMid, cBot };
                            tint.InterpolationColors = blend;
                            g.FillRectangle(tint, diskRect);
                        }
                    }

                    // 4 Sector fills
                    float[] startAngles = { -135f, -45f, 45f, 135f };
                    for (int dir = 0; dir < 4; dir++) {
                        RadialSlotConfig slot = (st.Wheel != null) ? st.Wheel.GetSlot(dir) : null;
                        bool hasAction = (slot != null && !string.IsNullOrEmpty(slot.hotkey));
                        bool isRecordingThis = ((int)st.RecordingDir == dir);
                        bool isClearingThis = (st.HoldKind == HoldActionKind.ClearSlot && (int)st.HoldDir == dir && st.HoldProgress > 0f);
                        bool isHighlighted = ((int)st.HighlightDir == dir) || (!st.IsEditMode && (int)ui.PressedSector == dir);
                        bool isHovered = (!st.IsEditMode && st.RecordingDir == RadialDir.None && (int)ui.HoverSector == dir);

                        using (var secPath = CreateRingSector(cx, cy, innerR + 1.5f * scale, outerR - 1.5f * scale, startAngles[dir], 90f)) {
                            if (isClearingThis) {
                                int a = 110 + (int)(110 * st.HoldProgress);
                                using (var br = new LinearGradientBrush(diskRect, Color.FromArgb(a, 244, 63, 94), Color.FromArgb(Math.Min(235, a + 20), 220, 38, 38), 45f)) {
                                    g.FillPath(br, secPath);
                                }
                            } else if (isRecordingThis) {
                                using (var br = new LinearGradientBrush(diskRect, Color.FromArgb(205, 16, 185, 129), Color.FromArgb(220, 5, 150, 105), 45f)) {
                                    g.FillPath(br, secPath);
                                }
                            } else if (isHighlighted) {
                                Color c1 = hasAction ? Color.FromArgb(215, 14, 165, 233) : Color.FromArgb(145, 56, 189, 248);
                                Color c2 = hasAction ? Color.FromArgb(232, 29, 78, 216) : Color.FromArgb(165, 37, 99, 235);
                                using (var br = new LinearGradientBrush(diskRect, c1, c2, 45f)) {
                                    g.FillPath(br, secPath);
                                }
                            } else if (isHovered) {
                                Color c1 = hasAction ? Color.FromArgb(168, 56, 189, 248) : Color.FromArgb(120, 96, 165, 250);
                                Color c2 = hasAction ? Color.FromArgb(192, 37, 99, 235) : Color.FromArgb(140, 59, 130, 246);
                                using (var br = new LinearGradientBrush(diskRect, c1, c2, 45f)) {
                                    g.FillPath(br, secPath);
                                }
                            } else if (!hasAction) {
                                using (var dim = new SolidBrush(isLightBg ? Color.FromArgb(26, 148, 163, 184) : Color.FromArgb(30, 0, 0, 0))) {
                                    g.FillPath(dim, secPath);
                                }
                            }
                        }
                    }

                    // Top curved Liquid Glass dome sheen
                    RectangleF sheenRect = new RectangleF(cx - outerR * 0.88f, cy - outerR * 0.96f, outerR * 1.76f, outerR * 1.05f);
                    using (var sheenPath = new GraphicsPath()) {
                        sheenPath.AddEllipse(sheenRect);
                        using (var sheenBrush = new LinearGradientBrush(
                            new PointF(cx, sheenRect.Top), new PointF(cx, sheenRect.Bottom),
                            Color.FromArgb(isLightBg ? 128 : 58, 255, 255, 255),
                            Color.FromArgb(0, 255, 255, 255))) {
                            g.FillPath(sheenBrush, sheenPath);
                        }
                    }

                    // Embossed diagonal glass seams
                    double[] diagDeg = { 45, 135, 225, 315 };
                    using (var seamDark = new Pen(isLightBg ? Color.FromArgb(40, 15, 23, 42) : Color.FromArgb(75, 0, 0, 0), 1.2f * scale))
                    using (var seamLight = new Pen(isLightBg ? Color.FromArgb(170, 255, 255, 255) : Color.FromArgb(70, 255, 255, 255), 1.1f * scale)) {
                        for (int i = 0; i < diagDeg.Length; i++) {
                            double rad = diagDeg[i] * Math.PI / 180.0;
                            float cos = (float)Math.Cos(rad);
                            float sin = (float)Math.Sin(rad);
                            float x1 = cx + cos * (innerR + 2f * scale);
                            float y1 = cy + sin * (innerR + 2f * scale);
                            float x2 = cx + cos * (outerR - 2f * scale);
                            float y2 = cy + sin * (outerR - 2f * scale);
                            g.DrawLine(seamDark, x1, y1, x2, y2);
                            g.DrawLine(seamLight, x1 + 0.8f * scale, y1 + 0.8f * scale, x2 + 0.8f * scale, y2 + 0.8f * scale);
                        }
                    }

                    g.Restore(saved);

                    // Outer Liquid Glass double-refraction specular rim
                    Color refractColor = st.IsEditMode
                        ? (isLightBg ? Color.FromArgb(170, 245, 158, 11) : Color.FromArgb(150, 251, 191, 36))
                        : (isLightBg ? Color.FromArgb(125, 186, 230, 253) : Color.FromArgb(85, 125, 211, 252));
                    using (var innerRefract = new Pen(refractColor, (st.IsEditMode ? 4.5f : 4.0f) * scale)) {
                        g.DrawEllipse(innerRefract, cx - outerR + 3.0f * scale, cy - outerR + 3.0f * scale, (outerR - 3.0f * scale) * 2f, (outerR - 3.0f * scale) * 2f);
                    }
                    using (var rimGrad = new LinearGradientBrush(
                        new PointF(cx - outerR, cy - outerR), new PointF(cx + outerR, cy + outerR),
                        Color.FromArgb(252, 255, 255, 255),
                        st.IsEditMode ? Color.FromArgb(220, 253, 224, 71) : Color.FromArgb(isLightBg ? 210 : 140, 224, 242, 254)))
                    using (var rimPen = new Pen(rimGrad, 2.4f * scale)) {
                        g.DrawEllipse(rimPen, cx - outerR + 1.2f * scale, cy - outerR + 1.2f * scale, (outerR - 1.2f * scale) * 2f, (outerR - 1.2f * scale) * 2f);
                    }
                    using (var outerHairline = new Pen(isLightBg ? Color.FromArgb(52, 15, 23, 42) : Color.FromArgb(95, 0, 0, 0), 1.0f * scale)) {
                        g.DrawEllipse(outerHairline, cx - outerR, cy - outerR, outerR * 2f, outerR * 2f);
                    }
                }

                // 3. Center glass droplet hub (draggable handle)
                RectangleF hubRect = new RectangleF(cx - innerR, cy - innerR, innerR * 2f, innerR * 2f);
                Color hubTop = ui.HoverCenter
                    ? (isLightBg ? Color.FromArgb(220, 255, 255, 255) : Color.FromArgb(200, 68, 84, 114))
                    : (isLightBg ? Color.FromArgb(178, 255, 255, 255) : Color.FromArgb(165, 48, 60, 84));
                Color hubBot = st.IsEditMode
                    ? (isLightBg ? Color.FromArgb(175, 254, 243, 199) : Color.FromArgb(190, 68, 48, 20))
                    : (ui.HoverCenter
                        ? (isLightBg ? Color.FromArgb(185, 186, 230, 253) : Color.FromArgb(205, 28, 46, 74))
                        : (isLightBg ? Color.FromArgb(145, 219, 234, 254) : Color.FromArgb(185, 18, 24, 38)));
                Color hubRimCol = ui.HoverCenter
                    ? (st.IsEditMode ? Color.FromArgb(245, 245, 158, 11) : Color.FromArgb(245, 14, 165, 233))
                    : (isLightBg ? Color.FromArgb(245, 255, 255, 255) : Color.FromArgb(160, 255, 255, 255));

                using (var hubFill = new LinearGradientBrush(new PointF(cx - innerR, cy - innerR), new PointF(cx + innerR, cy + innerR), hubTop, hubBot))
                using (var hubRim = new Pen(hubRimCol, (ui.HoverCenter ? 2.6f : 2.0f) * scale))
                using (var hubEdge = new Pen(isLightBg ? Color.FromArgb(46, 15, 23, 42) : Color.FromArgb(95, 0, 0, 0), 1.0f * scale)) {
                    g.FillEllipse(hubFill, hubRect);
                    g.DrawEllipse(hubRim, cx - innerR + 1.0f * scale, cy - innerR + 1.0f * scale, (innerR - 1.0f * scale) * 2f, (innerR - 1.0f * scale) * 2f);
                    g.DrawEllipse(hubEdge, hubRect);
                }

                // 3b. Smooth 1.5s hold progress arc around center droplet
                if (st.HoldProgress > 0.001f && st.HoldKind != HoldActionKind.None) {
                    Color progCol = Color.FromArgb(245, 245, 158, 11);
                    if (st.HoldKind == HoldActionKind.ClearSlot) progCol = Color.FromArgb(245, 239, 68, 68);
                    else if (st.HoldKind == HoldActionKind.AddWheel) progCol = Color.FromArgb(245, 16, 185, 129);

                    float pr = innerR - 2.5f * scale;
                    using (var progPen = new Pen(progCol, 4.5f * scale)) {
                        progPen.StartCap = LineCap.Round;
                        progPen.EndCap = LineCap.Round;
                        g.DrawArc(progPen, cx - pr, cy - pr, pr * 2f, pr * 2f, -90f, Math.Min(360f, st.HoldProgress * 360f));
                    }
                }

                // Center hub text
                string hubMain, hubSub;
                if (st.HoldProgress > 0.001f && st.HoldKind != HoldActionKind.None) {
                    if (st.HoldKind == HoldActionKind.ClearSlot) { hubMain = "清除"; hubSub = "保持按住"; }
                    else if (st.HoldKind == HoldActionKind.AddWheel) { hubMain = "新增"; hubSub = "保持按住"; }
                    else { hubMain = st.IsEditMode ? "退出" : "编辑"; hubSub = "保持按住"; }
                } else if (st.RecordingDir != RadialDir.None) {
                    hubMain = "录制";
                    hubSub = "方向取消";
                } else if (st.IsEditMode) {
                    hubMain = "编辑";
                    hubSub = ui.HoverCenter ? "按住拖动" : "长按主页退";
                } else {
                    hubMain = (st.WheelIndex + 1).ToString();
                    hubSub = ui.HoverCenter ? "按住拖动" : "菜单关闭";
                }

                using (var hubMainFont = new Font(st.IsEditMode || st.HoldProgress > 0 ? "Microsoft YaHei UI" : "Segoe UI",
                                                  (hubMain.Length > 1 ? 18f : 24f) * scale, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var hubSubFont = new Font("Microsoft YaHei UI", 11.5f * scale, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var hubMainBrush = new SolidBrush(st.IsEditMode && st.HoldKind == HoldActionKind.None
                    ? (isLightBg ? Color.FromArgb(245, 180, 83, 9) : Color.FromArgb(250, 251, 191, 36))
                    : (isLightBg ? Color.FromArgb(245, 15, 23, 42) : Color.FromArgb(248, 248, 250, 252))))
                using (var hubSubBrush = new SolidBrush(isLightBg ? Color.FromArgb(190, 51, 65, 85) : Color.FromArgb(200, 203, 213, 225))) {
                    DrawCentered(g, hubMain, hubMainFont, hubMainBrush, cx, cy - 10f * scale);
                    DrawCentered(g, hubSub, hubSubFont, hubSubBrush, cx, cy + 14f * scale);
                }

                // 4. Key-only sector text (dynamically scales & auto-fits so text never overflows at any zoom)
                string[] arrows = { "▲", "▶", "▼", "◀" };
                float textR = 109f * scale;
                PointF[] centers = {
                    new PointF(cx, cy - textR),
                    new PointF(cx + textR, cy),
                    new PointF(cx, cy + textR),
                    new PointF(cx - textR, cy)
                };

                using (var arrowFont = new Font("Segoe UI Symbol", 12f * scale, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var subFont = new Font("Microsoft YaHei UI", 11.5f * scale, FontStyle.Bold, GraphicsUnit.Pixel)) {
                    for (int dir = 0; dir < 4; dir++) {
                        RadialSlotConfig slot = (st.Wheel != null) ? st.Wheel.GetSlot(dir) : null;
                        bool hasAction = (slot != null && !string.IsNullOrEmpty(slot.hotkey));
                        bool isRecordingThis = ((int)st.RecordingDir == dir);
                        bool isClearingThis = (st.HoldKind == HoldActionKind.ClearSlot && (int)st.HoldDir == dir && st.HoldProgress > 0f);
                        bool isHighlighted = ((int)st.HighlightDir == dir) || (!st.IsEditMode && (int)ui.PressedSector == dir);
                        bool isHovered = (!st.IsEditMode && st.RecordingDir == RadialDir.None && (int)ui.HoverSector == dir);
                        bool activeWhite = isRecordingThis || isClearingThis || isHighlighted || isHovered;

                        string mainText;
                        string subHint = "";
                        if (isClearingThis) {
                            mainText = "清除中...";
                        } else if (isRecordingThis) {
                            mainText = string.IsNullOrEmpty(st.RecordingPreview) ? "按键盘/鼠标" : st.RecordingPreview;
                            subHint = "方向键取消";
                        } else if (hasAction) {
                            mainText = InputBridge.FormatComboForDisplay(slot.hotkey);
                        } else {
                            mainText = st.IsEditMode ? "+ 空" : "—";
                        }

                        Color arrowCol, keyCol, badgeBg, badgeBorder;
                        if (activeWhite) {
                            arrowCol = Color.White;
                            keyCol = Color.White;
                            badgeBg = Color.FromArgb(65, 255, 255, 255);
                            badgeBorder = Color.FromArgb(145, 255, 255, 255);
                        } else if (isLightBg) {
                            arrowCol = st.IsEditMode
                                ? Color.FromArgb(230, 217, 119, 6)
                                : (hasAction ? Color.FromArgb(230, 2, 132, 199) : Color.FromArgb(100, 100, 116, 139));
                            keyCol = hasAction ? Color.FromArgb(250, 15, 23, 42) : Color.FromArgb(130, 100, 116, 139);
                            badgeBg = hasAction ? Color.FromArgb(155, 255, 255, 255) : Color.FromArgb(60, 255, 255, 255);
                            badgeBorder = hasAction ? Color.FromArgb(48, 15, 23, 42) : Color.FromArgb(28, 15, 23, 42);
                        } else {
                            arrowCol = st.IsEditMode
                                ? Color.FromArgb(240, 251, 191, 36)
                                : (hasAction ? Color.FromArgb(235, 56, 189, 248) : Color.FromArgb(95, 148, 163, 184));
                            keyCol = hasAction ? Color.FromArgb(252, 248, 250, 252) : Color.FromArgb(125, 148, 163, 184);
                            badgeBg = hasAction ? Color.FromArgb(62, 255, 255, 255) : Color.FromArgb(24, 255, 255, 255);
                            badgeBorder = hasAction ? Color.FromArgb(95, 255, 255, 255) : Color.FromArgb(40, 255, 255, 255);
                        }

                        float maxPillW = (dir == 0 || dir == 2) ? 148f * scale : 104f * scale;
                        float keyPx = 20f;
                        bool hasChinese = ContainsNonAscii(mainText);
                        string fontFamily = hasChinese ? "Microsoft YaHei UI" : "Segoe UI";

                        float tx = centers[dir].X;
                        float ty = centers[dir].Y;

                        Font keyFont = new Font(fontFamily, keyPx * scale, FontStyle.Bold, GraphicsUnit.Pixel);
                        SizeF ks = g.MeasureString(mainText, keyFont);
                        while (ks.Width > maxPillW - 14f * scale && keyPx > 7.5f) {
                            keyFont.Dispose();
                            keyPx -= 1.0f;
                            keyFont = new Font(fontFamily, keyPx * scale, FontStyle.Bold, GraphicsUnit.Pixel);
                            ks = g.MeasureString(mainText, keyFont);
                        }

                        using (keyFont)
                        using (var ab = new SolidBrush(arrowCol))
                        using (var kb = new SolidBrush(keyCol)) {
                            DrawCentered(g, arrows[dir], arrowFont, ab, tx, ty - 24f * scale);

                            if (hasAction || isRecordingThis || isClearingThis) {
                                float bw = Math.Min(maxPillW, Math.Max(62f * scale, ks.Width + 16f * scale));
                                float bh = 32f * scale;
                                float bx = tx - bw / 2f;
                                float by = ty - 10f * scale;
                                using (var bp = CreateRoundedRect(bx, by, bw, bh, bh / 2f))
                                using (var bbg = new SolidBrush(badgeBg))
                                using (var bbd = new Pen(badgeBorder, 1.1f * scale)) {
                                    g.FillPath(bbg, bp);
                                    g.DrawPath(bbd, bp);
                                }
                                DrawCentered(g, mainText, keyFont, kb, tx, by + bh / 2f);
                            } else {
                                DrawCentered(g, mainText, keyFont, kb, tx, ty + 4f * scale);
                            }

                            if (!string.IsNullOrEmpty(subHint)) {
                                DrawCentered(g, subHint, subFont, kb, tx, ty + 32f * scale);
                            }
                        }
                    }
                }

                // 4b. Top-right circular Close (X) droplet button & Bottom-left circular Resize droplet handle
                if (st.RecordingDir == RadialDir.None) {
                    float cornerOff = outerR - 22f * scale; // tucked cleanly inside wheel bounding-box corners
                    DrawCloseCircleButton(g, frostedBackdrop, w, h, cx + cornerOff, cy - cornerOff, scale, isLightBg, ui);
                    DrawResizeCircleHandle(g, st, frostedBackdrop, w, h, cx - cornerOff, cy + cornerOff, scale, isLightBg, ui);
                }

                // 5. Clean single-line bottom Liquid Glass pill ("轮盘 1/2" / "编辑模式 · 轮盘 1/2" / Toast)
                bool hasToast = !string.IsNullOrEmpty(st.ToastText);
                string wheelLabel = "轮盘 " + (st.WheelIndex + 1) + "/" + Math.Max(1, st.WheelCount);
                string pillText;
                if (hasToast) {
                    pillText = st.ToastText;
                } else if (st.RecordingDir != RadialDir.None) {
                    pillText = "录制中  ·  " + wheelLabel;
                } else if (st.IsEditMode) {
                    pillText = "编辑模式  ·  " + wheelLabel;
                } else {
                    pillText = wheelLabel;
                }

                float pillH = 44f * scale;
                float pillY = cy + outerR + 20f * scale;
                using (var fMain = new Font("Microsoft YaHei UI", 16f * scale, FontStyle.Bold, GraphicsUnit.Pixel)) {
                    SizeF pts = g.MeasureString(pillText, fMain);
                    float pillW = Math.Max(156f * scale, Math.Min(336f * scale, pts.Width + 44f * scale));
                    float pillX = cx - pillW / 2f;
                    bool pillClickable = (st.RecordingDir == RadialDir.None);
                    bool pillHover = pillClickable && ui.HoverWheelPill;
                    if (pillClickable) {
                        ui.WheelPillRect = new RectangleF(pillX, pillY, pillW, pillH);
                    }

                    using (var ps = CreateRoundedRect(pillX, pillY + 4f * scale, pillW, pillH, pillH / 2f))
                    using (var psb = new SolidBrush(Color.FromArgb(isLightBg ? 32 : 70, 15, 23, 42))) {
                        g.FillPath(psb, ps);
                    }

                    using (var pillPath = CreateRoundedRect(pillX, pillY, pillW, pillH, pillH / 2f)) {
                        GraphicsState savedPill = g.Save();
                        g.SetClip(pillPath);
                        if (frostedBackdrop != null) {
                            g.DrawImage(frostedBackdrop, 0, 0, w, h);
                        }
                        Color pTop = pillHover
                            ? (isLightBg ? Color.FromArgb(205, 255, 255, 255) : Color.FromArgb(180, 62, 76, 104))
                            : (isLightBg ? Color.FromArgb(148, 255, 255, 255) : Color.FromArgb(135, 45, 55, 76));
                        Color pBot = st.IsEditMode
                            ? (pillHover
                                ? (isLightBg ? Color.FromArgb(190, 253, 230, 138) : Color.FromArgb(195, 92, 62, 22))
                                : (isLightBg ? Color.FromArgb(145, 254, 240, 199) : Color.FromArgb(165, 66, 46, 20)))
                            : (pillHover
                                ? (isLightBg ? Color.FromArgb(175, 186, 230, 253) : Color.FromArgb(190, 28, 48, 78))
                                : (isLightBg ? Color.FromArgb(120, 214, 234, 255) : Color.FromArgb(158, 20, 27, 42)));
                        using (var pillTint = new LinearGradientBrush(new PointF(pillX, pillY), new PointF(pillX, pillY + pillH), pTop, pBot)) {
                            g.FillRectangle(pillTint, pillX, pillY, pillW, pillH);
                        }
                        g.Restore(savedPill);

                        Color pillRimCol = pillHover
                            ? (st.IsEditMode ? Color.FromArgb(255, 245, 158, 11) : Color.FromArgb(245, 14, 165, 233))
                            : (st.IsEditMode
                                ? Color.FromArgb(220, 245, 158, 11)
                                : (isLightBg ? Color.FromArgb(240, 255, 255, 255) : Color.FromArgb(160, 255, 255, 255)));
                        using (var pillRim = new Pen(pillRimCol, (pillHover ? 2.2f : 1.8f) * scale))
                        using (var pillHair = new Pen(isLightBg ? Color.FromArgb(45, 15, 23, 42) : Color.FromArgb(80, 0, 0, 0), 1.0f * scale)) {
                            g.DrawPath(pillRim, pillPath);
                            g.DrawPath(pillHair, pillPath);
                        }
                    }

                    using (var bMain = new SolidBrush(isLightBg ? Color.FromArgb(250, 15, 23, 42) : Color.FromArgb(250, 248, 250, 252))) {
                        DrawCentered(g, pillText, fMain, bMain, cx, pillY + pillH / 2f);
                    }
                }

                // 6. Right-side Liquid Glass Guide Card (or minimized upper-right Liquid Glass square well clear of Close X)
                float sideX = cx + outerR + 26f * scale;
                if (ui.GuideMinimized && st.RecordingDir == RadialDir.None) {
                    DrawMinimizedGuideSquare(g, st, frostedBackdrop, w, h, sideX, cy - outerR + 6f * scale, scale, isLightBg, ui);
                } else {
                    DrawSideGuideCard(g, st, frostedBackdrop, w, h, sideX, cy, scale, isLightBg, ui);
                }
            }

            return bmp;
        }

        private static void DrawCloseCircleButton(
            Graphics g, Bitmap frostedBackdrop, int canvasW, int canvasH,
            float bx, float by, float scale, bool isLightBg, OverlayUiState ui) {

            float r = 16.5f * scale;
            ui.CloseBtnRect = new RectangleF(bx - r - 3f * scale, by - r - 3f * scale, (r + 3f * scale) * 2f, (r + 3f * scale) * 2f);

            // Soft shadow
            using (var sh = new SolidBrush(Color.FromArgb(isLightBg ? 28 : 60, 15, 23, 42))) {
                g.FillEllipse(sh, bx - r - 1f * scale, by - r + 2.5f * scale, (r + 1f * scale) * 2f, (r + 1f * scale) * 2f);
            }

            using (var path = new GraphicsPath()) {
                path.AddEllipse(bx - r, by - r, r * 2f, r * 2f);
                GraphicsState saved = g.Save();
                g.SetClip(path);
                if (frostedBackdrop != null) {
                    g.DrawImage(frostedBackdrop, 0, 0, canvasW, canvasH);
                }
                Color fillTop, fillBot;
                if (ui.HoverClose) {
                    fillTop = Color.FromArgb(225, 248, 113, 113);
                    fillBot = Color.FromArgb(235, 220, 38, 38);
                } else if (isLightBg) {
                    fillTop = Color.FromArgb(195, 255, 255, 255);
                    fillBot = Color.FromArgb(165, 226, 238, 252);
                } else {
                    fillTop = Color.FromArgb(165, 58, 68, 92);
                    fillBot = Color.FromArgb(190, 24, 30, 44);
                }
                using (var br = new LinearGradientBrush(new PointF(bx - r, by - r), new PointF(bx + r, by + r), fillTop, fillBot)) {
                    g.FillRectangle(br, bx - r, by - r, r * 2f, r * 2f);
                }
                g.Restore(saved);

                Color rimCol = ui.HoverClose
                    ? Color.FromArgb(245, 254, 202, 202)
                    : (isLightBg ? Color.FromArgb(245, 255, 255, 255) : Color.FromArgb(165, 255, 255, 255));
                using (var rim = new Pen(rimCol, 1.6f * scale))
                using (var hair = new Pen(isLightBg ? Color.FromArgb(48, 15, 23, 42) : Color.FromArgb(90, 0, 0, 0), 1.0f * scale)) {
                    g.DrawEllipse(rim, bx - r + 0.8f * scale, by - r + 0.8f * scale, (r - 0.8f * scale) * 2f, (r - 0.8f * scale) * 2f);
                    g.DrawEllipse(hair, bx - r, by - r, r * 2f, r * 2f);
                }
            }

            // Crisp vector 'X'
            float arm = 5.8f * scale;
            Color xCol = ui.HoverClose
                ? Color.White
                : (isLightBg ? Color.FromArgb(230, 51, 65, 85) : Color.FromArgb(235, 241, 245, 249));
            using (var pen = new Pen(xCol, 2.2f * scale)) {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, bx - arm, by - arm, bx + arm, by + arm);
                g.DrawLine(pen, bx + arm, by - arm, bx - arm, by + arm);
            }
        }

        private static void DrawResizeCircleHandle(
            Graphics g, RadialViewState st, Bitmap frostedBackdrop, int canvasW, int canvasH,
            float bx, float by, float scale, bool isLightBg, OverlayUiState ui) {

            float r = 16.5f * scale;
            ui.ResizeBtnRect = new RectangleF(bx - r - 4f * scale, by - r - 4f * scale, (r + 4f * scale) * 2f, (r + 4f * scale) * 2f);

            // Soft shadow
            using (var sh = new SolidBrush(Color.FromArgb(isLightBg ? 28 : 60, 15, 23, 42))) {
                g.FillEllipse(sh, bx - r - 1f * scale, by - r + 2.5f * scale, (r + 1f * scale) * 2f, (r + 1f * scale) * 2f);
            }

            using (var path = new GraphicsPath()) {
                path.AddEllipse(bx - r, by - r, r * 2f, r * 2f);
                GraphicsState saved = g.Save();
                g.SetClip(path);
                if (frostedBackdrop != null) {
                    g.DrawImage(frostedBackdrop, 0, 0, canvasW, canvasH);
                }
                Color fillTop, fillBot;
                if (ui.HoverResize) {
                    fillTop = st.IsEditMode ? Color.FromArgb(225, 251, 191, 36) : Color.FromArgb(220, 56, 189, 248);
                    fillBot = st.IsEditMode ? Color.FromArgb(235, 217, 119, 6) : Color.FromArgb(235, 37, 99, 235);
                } else if (isLightBg) {
                    fillTop = Color.FromArgb(195, 255, 255, 255);
                    fillBot = st.IsEditMode ? Color.FromArgb(170, 254, 240, 199) : Color.FromArgb(165, 226, 238, 252);
                } else {
                    fillTop = Color.FromArgb(165, 58, 68, 92);
                    fillBot = Color.FromArgb(190, 24, 30, 44);
                }
                using (var br = new LinearGradientBrush(new PointF(bx - r, by - r), new PointF(bx + r, by + r), fillTop, fillBot)) {
                    g.FillRectangle(br, bx - r, by - r, r * 2f, r * 2f);
                }
                g.Restore(saved);

                Color rimCol = ui.HoverResize
                    ? Color.FromArgb(245, 255, 255, 255)
                    : (st.IsEditMode ? Color.FromArgb(220, 245, 158, 11) : (isLightBg ? Color.FromArgb(245, 255, 255, 255) : Color.FromArgb(165, 255, 255, 255)));
                using (var rim = new Pen(rimCol, 1.6f * scale))
                using (var hair = new Pen(isLightBg ? Color.FromArgb(48, 15, 23, 42) : Color.FromArgb(90, 0, 0, 0), 1.0f * scale)) {
                    g.DrawEllipse(rim, bx - r + 0.8f * scale, by - r + 0.8f * scale, (r - 0.8f * scale) * 2f, (r - 0.8f * scale) * 2f);
                    g.DrawEllipse(hair, bx - r, by - r, r * 2f, r * 2f);
                }
            }

            // Crisp diagonal double-arrow icon (SW <-> NE) matching SizeNESW cursor
            float arm = 6.2f * scale;
            float head = 4.2f * scale;
            Color icoCol = ui.HoverResize
                ? Color.White
                : (isLightBg ? Color.FromArgb(230, 51, 65, 85) : Color.FromArgb(235, 241, 245, 249));
            using (var pen = new Pen(icoCol, 2.0f * scale)) {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                // Main diagonal shaft from bottom-left to top-right
                float x1 = bx - arm, y1 = by + arm;
                float x2 = bx + arm, y2 = by - arm;
                g.DrawLine(pen, x1, y1, x2, y2);
                // Bottom-left arrowhead
                g.DrawLine(pen, x1, y1, x1 + head, y1);
                g.DrawLine(pen, x1, y1, x1, y1 - head);
                // Top-right arrowhead
                g.DrawLine(pen, x2, y2, x2 - head, y2);
                g.DrawLine(pen, x2, y2, x2, y2 + head);
            }
        }

        private static void DrawMinimizedGuideSquare(
            Graphics g, RadialViewState st, Bitmap frostedBackdrop, int canvasW, int canvasH,
            float boxX, float boxY, float scale, bool isLightBg, OverlayUiState ui) {

            float boxSize = 68f * scale;
            float radius = 16f * scale;
            ui.MiniBadgeRect = new RectangleF(boxX, boxY, boxSize, boxSize);

            for (int i = 3; i >= 1; i--) {
                float exp = i * 2.0f * scale;
                using (var sp = CreateRoundedRect(boxX - exp, boxY - exp + (2f + i) * scale, boxSize + exp * 2f, boxSize + exp * 2f, radius + exp))
                using (var sb = new SolidBrush(Color.FromArgb((isLightBg ? 24 : 52) / i, 15, 23, 42))) {
                    g.FillPath(sb, sp);
                }
            }

            using (var boxPath = CreateRoundedRect(boxX, boxY, boxSize, boxSize, radius)) {
                GraphicsState saved = g.Save();
                g.SetClip(boxPath);

                if (frostedBackdrop != null) {
                    g.DrawImage(frostedBackdrop, 0, 0, canvasW, canvasH);
                }

                Color cTop, cBot;
                if (st.IsEditMode) {
                    cTop = isLightBg
                        ? Color.FromArgb(ui.HoverGuideToggle ? 205 : 168, 255, 251, 235)
                        : Color.FromArgb(ui.HoverGuideToggle ? 185 : 150, 74, 56, 26);
                    cBot = isLightBg
                        ? Color.FromArgb(ui.HoverGuideToggle ? 188 : 148, 254, 240, 199)
                        : Color.FromArgb(ui.HoverGuideToggle ? 200 : 175, 42, 30, 16);
                } else {
                    cTop = isLightBg
                        ? Color.FromArgb(ui.HoverGuideToggle ? 205 : 162, 255, 255, 255)
                        : Color.FromArgb(ui.HoverGuideToggle ? 175 : 138, 52, 66, 92);
                    cBot = isLightBg
                        ? Color.FromArgb(ui.HoverGuideToggle ? 182 : 132, 214, 234, 255)
                        : Color.FromArgb(ui.HoverGuideToggle ? 195 : 168, 20, 28, 44);
                }
                using (var tint = new LinearGradientBrush(new PointF(boxX, boxY), new PointF(boxX + boxSize, boxY + boxSize), cTop, cBot)) {
                    g.FillRectangle(tint, boxX, boxY, boxSize, boxSize);
                }

                using (var sheen = new LinearGradientBrush(
                    new PointF(boxX, boxY), new PointF(boxX, boxY + boxSize * 0.5f),
                    Color.FromArgb(isLightBg ? 115 : 50, 255, 255, 255),
                    Color.FromArgb(0, 255, 255, 255))) {
                    g.FillRectangle(sheen, boxX, boxY, boxSize, boxSize * 0.5f);
                }
                g.Restore(saved);

                Color rimCol = st.IsEditMode
                    ? Color.FromArgb(ui.HoverGuideToggle ? 255 : 225, 245, 158, 11)
                    : (ui.HoverGuideToggle ? Color.FromArgb(245, 14, 165, 233) : (isLightBg ? Color.FromArgb(245, 255, 255, 255) : Color.FromArgb(165, 255, 255, 255)));
                using (var rimPen = new Pen(rimCol, (ui.HoverGuideToggle ? 2.2f : 1.8f) * scale))
                using (var hairPen = new Pen(isLightBg ? Color.FromArgb(46, 15, 23, 42) : Color.FromArgb(85, 0, 0, 0), 1.0f * scale)) {
                    g.DrawPath(rimPen, boxPath);
                    g.DrawPath(hairPen, boxPath);
                }
            }

            string line1 = st.IsEditMode ? "编辑" : "操作";
            string line2 = st.IsEditMode ? "规则" : "提示";
            Color txtCol = st.IsEditMode
                ? (isLightBg ? Color.FromArgb(250, 180, 83, 9) : Color.FromArgb(250, 251, 191, 36))
                : (isLightBg ? Color.FromArgb(250, 15, 23, 42) : Color.FromArgb(250, 248, 250, 252));

            using (var font = new Font("Microsoft YaHei UI", 16f * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(txtCol)) {
                DrawCentered(g, line1, font, brush, boxX + boxSize / 2f, boxY + boxSize * 0.35f);
                DrawCentered(g, line2, font, brush, boxX + boxSize / 2f, boxY + boxSize * 0.67f);
            }
        }

        private static void DrawSideGuideCard(
            Graphics g, RadialViewState st, Bitmap frostedBackdrop, int canvasW, int canvasH,
            float cardX, float wheelCy, float scale, bool isLightBg, OverlayUiState ui) {

            string holdStr = string.IsNullOrEmpty(st.LongPressSecText) ? "1.5s" : st.LongPressSecText;
            string title;
            string[,] rows;
            string footNote = "";
            bool showMinimizeBtn = (st.RecordingDir == RadialDir.None);

            if (st.RecordingDir != RadialDir.None) {
                title = "正在录制分区操作";
                rows = new string[,] {
                    { "键盘按键", "录制单键 / 组合键" },
                    { "鼠标操作", "左/右/中键/滚轮/侧键" },
                    { "任一方向键", "取消该分区编辑" },
                    { "菜单键", "关闭轮盘" }
                };
                footNote = "也支持 Ctrl+滚轮 等键鼠组合";
            } else if (st.IsEditMode) {
                title = "编辑模式规则";
                rows = new string[,] {
                    { "短按方向键", "录制该分区按键" },
                    { "长按方向 " + holdStr, "清除该分区按键" },
                    { "短按主页键", "循环切换轮盘" },
                    { "长按主页 " + holdStr, "退出编辑模式" },
                    { "短按菜单键", "关闭轮盘" },
                    { "长按菜单 " + holdStr, "新增轮盘（需填满）" }
                };
                footNote = "中心拖动 · 左下缩放 · 空盘自动删";
            } else {
                title = "操作提示";
                rows = new string[,] {
                    { "方向键 / 点击", "触发绑定（滚轮可连滚）" },
                    { "短按主页键", "切换下一个轮盘" },
                    { "长按主页 " + holdStr, "进入编辑模式" },
                    { "短按菜单键", "关闭轮盘" },
                    { "拖动中心圆", "移动轮盘位置" },
                    { "拖动左下角", "等比缩放轮盘" }
                };
            }

            int rowCount = rows.GetLength(0);
            float cardW = 296f * scale;
            float padX = 18f * scale;
            float padY = 16f * scale;
            float titleH = 30f * scale;
            float rowH = 31f * scale;
            float footH = string.IsNullOrEmpty(footNote) ? 0f : 26f * scale;
            float cardH = padY * 2f + titleH + rowCount * rowH + footH;
            float cardY = wheelCy - cardH / 2f;
            float radius = 20f * scale;

            for (int i = 3; i >= 1; i--) {
                float exp = i * 2.5f * scale;
                using (var sp = CreateRoundedRect(cardX - exp, cardY - exp + (2f + i) * scale, cardW + exp * 2f, cardH + exp * 2f, radius + exp))
                using (var sb = new SolidBrush(Color.FromArgb((isLightBg ? 22 : 52) / i, 15, 23, 42))) {
                    g.FillPath(sb, sp);
                }
            }

            using (var cardPath = CreateRoundedRect(cardX, cardY, cardW, cardH, radius)) {
                GraphicsState saved = g.Save();
                g.SetClip(cardPath);

                if (frostedBackdrop != null) {
                    g.DrawImage(frostedBackdrop, 0, 0, canvasW, canvasH);
                }

                Color cTop, cBot;
                if (st.RecordingDir != RadialDir.None) {
                    cTop = isLightBg ? Color.FromArgb(158, 236, 253, 245) : Color.FromArgb(148, 22, 62, 52);
                    cBot = isLightBg ? Color.FromArgb(136, 209, 250, 229) : Color.FromArgb(172, 16, 40, 36);
                } else if (st.IsEditMode) {
                    cTop = isLightBg ? Color.FromArgb(160, 255, 251, 235) : Color.FromArgb(148, 62, 48, 24);
                    cBot = isLightBg ? Color.FromArgb(138, 254, 240, 199) : Color.FromArgb(172, 38, 28, 16);
                } else {
                    cTop = isLightBg ? Color.FromArgb(148, 255, 255, 255) : Color.FromArgb(132, 42, 52, 72);
                    cBot = isLightBg ? Color.FromArgb(120, 218, 236, 255) : Color.FromArgb(162, 18, 24, 38);
                }

                using (var tint = new LinearGradientBrush(new PointF(cardX, cardY), new PointF(cardX + cardW, cardY + cardH), cTop, cBot)) {
                    g.FillRectangle(tint, cardX, cardY, cardW, cardH);
                }

                using (var sheen = new LinearGradientBrush(
                    new PointF(cardX, cardY), new PointF(cardX, cardY + cardH * 0.45f),
                    Color.FromArgb(isLightBg ? 105 : 45, 255, 255, 255),
                    Color.FromArgb(0, 255, 255, 255))) {
                    g.FillRectangle(sheen, cardX, cardY, cardW, cardH * 0.45f);
                }

                g.Restore(saved);

                Color rimCol = st.RecordingDir != RadialDir.None
                    ? Color.FromArgb(220, 16, 185, 129)
                    : (st.IsEditMode ? Color.FromArgb(220, 245, 158, 11) : (isLightBg ? Color.FromArgb(242, 255, 255, 255) : Color.FromArgb(160, 255, 255, 255)));
                using (var rimPen = new Pen(rimCol, 1.8f * scale))
                using (var hairPen = new Pen(isLightBg ? Color.FromArgb(44, 15, 23, 42) : Color.FromArgb(85, 0, 0, 0), 1.0f * scale)) {
                    g.DrawPath(rimPen, cardPath);
                    g.DrawPath(hairPen, cardPath);
                }
            }

            Color titleColor = st.RecordingDir != RadialDir.None
                ? (isLightBg ? Color.FromArgb(250, 4, 120, 87) : Color.FromArgb(250, 110, 231, 183))
                : (st.IsEditMode
                    ? (isLightBg ? Color.FromArgb(250, 180, 83, 9) : Color.FromArgb(250, 251, 191, 36))
                    : (isLightBg ? Color.FromArgb(250, 2, 132, 199) : Color.FromArgb(250, 56, 189, 248)));
            Color keyTextCol = isLightBg ? Color.FromArgb(250, 15, 23, 42) : Color.FromArgb(250, 248, 250, 252);
            Color descTextCol = isLightBg ? Color.FromArgb(230, 51, 65, 85) : Color.FromArgb(225, 203, 213, 225);
            Color chipBg = isLightBg ? Color.FromArgb(165, 255, 255, 255) : Color.FromArgb(65, 255, 255, 255);
            Color chipBorder = isLightBg ? Color.FromArgb(42, 15, 23, 42) : Color.FromArgb(75, 255, 255, 255);
            Color footCol = isLightBg ? Color.FromArgb(190, 100, 116, 139) : Color.FromArgb(185, 148, 163, 184);

            using (var titleFont = new Font("Microsoft YaHei UI", 15f * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var chipFont = new Font("Microsoft YaHei UI", 12f * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var descFont = new Font("Microsoft YaHei UI", 13f * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var footFont = new Font("Microsoft YaHei UI", 11.5f * scale, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var titleBrush = new SolidBrush(titleColor))
            using (var keyBrush = new SolidBrush(keyTextCol))
            using (var descBrush = new SolidBrush(descTextCol))
            using (var footBrush = new SolidBrush(footCol))
            using (var sepPen = new Pen(isLightBg ? Color.FromArgb(30, 15, 23, 42) : Color.FromArgb(45, 255, 255, 255), 1.0f * scale))
            using (var sfLeft = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center }) {

                float curY = cardY + padY;
                float titleMidY = curY + titleH * 0.42f;
                g.DrawString(title, titleFont, titleBrush, new PointF(cardX + padX, titleMidY), sfLeft);

                if (showMinimizeBtn) {
                    float btnSz = 24f * scale;
                    float btnX = cardX + cardW - padX - btnSz;
                    float btnY = titleMidY - btnSz / 2f;
                    ui.MinimizeBtnRect = new RectangleF(btnX - 4f * scale, btnY - 4f * scale, btnSz + 8f * scale, btnSz + 8f * scale);

                    Color btnBg = ui.HoverGuideToggle
                        ? (isLightBg ? Color.FromArgb(220, 255, 255, 255) : Color.FromArgb(120, 255, 255, 255))
                        : (isLightBg ? Color.FromArgb(140, 255, 255, 255) : Color.FromArgb(55, 255, 255, 255));
                    Color btnBorder = ui.HoverGuideToggle
                        ? (st.IsEditMode ? Color.FromArgb(210, 217, 119, 6) : Color.FromArgb(210, 2, 132, 199))
                        : (isLightBg ? Color.FromArgb(46, 15, 23, 42) : Color.FromArgb(85, 255, 255, 255));
                    Color minusCol = ui.HoverGuideToggle
                        ? (st.IsEditMode ? Color.FromArgb(250, 180, 83, 9) : Color.FromArgb(250, 2, 132, 199))
                        : keyTextCol;

                    using (var bp = CreateRoundedRect(btnX, btnY, btnSz, btnSz, 7f * scale))
                    using (var bbg = new SolidBrush(btnBg))
                    using (var bbd = new Pen(btnBorder, 1.1f * scale))
                    using (var mp = new Pen(minusCol, 2.0f * scale)) {
                        mp.StartCap = LineCap.Round;
                        mp.EndCap = LineCap.Round;
                        g.FillPath(bbg, bp);
                        g.DrawPath(bbd, bp);
                        float midY = btnY + btnSz / 2f;
                        g.DrawLine(mp, btnX + 6.5f * scale, midY, btnX + btnSz - 6.5f * scale, midY);
                    }
                }

                curY += titleH;
                g.DrawLine(sepPen, cardX + padX, curY - 3f * scale, cardX + cardW - padX, curY - 3f * scale);

                float chipColW = 104f * scale;
                for (int r = 0; r < rowCount; r++) {
                    float rowMidY = curY + rowH / 2f;
                    float chipH = 22f * scale;
                    float chipY = rowMidY - chipH / 2f;

                    using (var cp = CreateRoundedRect(cardX + padX, chipY, chipColW, chipH, 7f * scale))
                    using (var cbg = new SolidBrush(chipBg))
                    using (var cbd = new Pen(chipBorder, 1.0f * scale)) {
                        g.FillPath(cbg, cp);
                        g.DrawPath(cbd, cp);
                    }
                    DrawCentered(g, rows[r, 0], chipFont, keyBrush, cardX + padX + chipColW / 2f, rowMidY);
                    g.DrawString(rows[r, 1], descFont, descBrush, new PointF(cardX + padX + chipColW + 10f * scale, rowMidY), sfLeft);
                    curY += rowH;
                }

                if (!string.IsNullOrEmpty(footNote)) {
                    curY += 4f * scale;
                    g.DrawString("※ " + footNote, footFont, footBrush, new PointF(cardX + padX, curY + 10f * scale), sfLeft);
                }
            }
        }

        private static void DrawSoftCircleShadow(Graphics g, float cx, float cy, float r, float scale, bool isLightBg) {
            int maxAlpha = isLightBg ? 26 : 55;
            for (int i = 4; i >= 1; i--) {
                float expand = i * 3.5f * scale;
                float yOff = (2f + i * 1.4f) * scale;
                int a = maxAlpha / i;
                using (var b = new SolidBrush(Color.FromArgb(a, 15, 23, 42))) {
                    g.FillEllipse(b, cx - r - expand, cy - r - expand + yOff, (r + expand) * 2f, (r + expand) * 2f);
                }
            }
        }

        private void ApplyLayeredBitmap(Bitmap bmp, int dstX, int dstY) {
            IntPtr screenDc = GetDC(IntPtr.Zero);
            IntPtr memDc = CreateCompatibleDC(screenDc);
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr oldBitmap = IntPtr.Zero;
            try {
                hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                oldBitmap = SelectObject(memDc, hBitmap);

                var size = new SIZE { CX = bmp.Width, CY = bmp.Height };
                var src = new POINT { X = 0, Y = 0 };
                var dst = new POINT { X = dstX, Y = dstY };
                var blend = new BLENDFUNCTION {
                    BlendOp = AC_SRC_OVER,
                    BlendFlags = 0,
                    SourceConstantAlpha = 255,
                    AlphaFormat = AC_SRC_ALPHA
                };
                UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, ULW_ALPHA);
            } finally {
                if (oldBitmap != IntPtr.Zero) SelectObject(memDc, oldBitmap);
                if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private static GraphicsPath CreateRingSector(float cx, float cy, float rInner, float rOuter, float startDeg, float sweepDeg) {
            var p = new GraphicsPath();
            p.AddArc(cx - rOuter, cy - rOuter, rOuter * 2, rOuter * 2, startDeg, sweepDeg);
            p.AddArc(cx - rInner, cy - rInner, rInner * 2, rInner * 2, startDeg + sweepDeg, -sweepDeg);
            p.CloseFigure();
            return p;
        }

        private static GraphicsPath CreateRoundedRect(float x, float y, float w, float h, float r) {
            float d = r * 2f;
            var p = new GraphicsPath();
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private static bool ContainsNonAscii(string s) {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++) {
                if (s[i] > 127) return true;
            }
            return false;
        }

        private static void DrawCentered(Graphics g, string text, Font font, Brush brush, float cx, float cy) {
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center }) {
                g.DrawString(text, font, brush, new PointF(cx, cy), sf);
            }
        }
    }
}
