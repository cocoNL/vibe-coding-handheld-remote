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
        const float LogicalInnerR = 52f;
        const float LogicalOrbR = 46f;
        const float LogicalPetalInR = 62f;
        const float LogicalPetalHalfGap = 7.0f;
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

        // Hit-test the 4 sculpted glass petals ONLY in Normal Mode (not Edit Mode, not Recording).
        private RadialDir HitTestNormalSector(float px, float py) {
            if (lastViewState == null || lastViewState.IsEditMode || lastViewState.RecordingDir != RadialDir.None) {
                return RadialDir.None;
            }
            float cx = LogicalWheelCx * currentScale;
            float cy = LogicalWheelCy * currentScale;
            float innerR = (LogicalPetalInR - 2f) * currentScale;
            float outerR = LogicalOuterR * currentScale;
            float dx = px - cx;
            float dy = py - cy;
            float distSq = dx * dx + dy * dy;
            if (distSq < innerR * innerR || distSq > outerR * outerR) {
                return RadialDir.None;
            }
            // Perpendicular distance from the +-45 degree gaps between adjacent glass petals
            float diagClearance = Math.Abs(Math.Abs(dx) - Math.Abs(dy)) * 0.70710678f;
            if (diagClearance < (LogicalPetalHalfGap - 1.0f) * currentScale) {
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

        // Unified palette for sculpted Crystal Liquid Glass (Normal: airy ice-blue, Edit: airy pale orange)
        private struct GlassTheme {
            public Color ShadowRgb;
            public Color FillTop;
            public Color FillMid;
            public Color FillBot;
            public Color RimRefract;
            public Color OuterEdge;
            public Color InnerWhite;
            public Color CausticEdge;
            public Color TextPrimary;
            public Color TextSecondary;
            public Color ChevronCol;
            public Color TitleCol;
            public Color ChipFill;
            public Color ChipBorder;
            public Color SepCol;
            public Color HoverTop;
            public Color HoverBot;
            public Color PressTop;
            public Color PressBot;
            public Color AccentRim;
            public bool IsLightBg;
            public bool IsEditMode;
        }

        private static GlassTheme GetGlassTheme(bool isEditMode, bool isLightBg) {
            var t = new GlassTheme();
            t.IsLightBg = isLightBg;
            t.IsEditMode = isEditMode;

            if (isLightBg) {
                if (!isEditMode) {
                    // Normal Mode — crisp minimalist ice-blue sculpted liquid glass (reference-matched)
                    t.ShadowRgb     = Color.FromArgb(255, 110, 172, 222);
                    t.FillTop       = Color.FromArgb(124, 246, 252, 255);
                    t.FillMid       = Color.FromArgb(96, 212, 238, 253);
                    t.FillBot       = Color.FromArgb(142, 174, 219, 249);
                    t.RimRefract    = Color.FromArgb(164, 128, 194, 238);
                    t.OuterEdge     = Color.FromArgb(178, 96, 158, 206);
                    t.InnerWhite    = Color.FromArgb(248, 255, 255, 255);
                    t.CausticEdge   = Color.FromArgb(228, 226, 245, 255);
                    t.TextPrimary   = Color.FromArgb(252, 26, 62, 98);
                    t.TextSecondary = Color.FromArgb(220, 64, 108, 146);
                    t.ChevronCol    = Color.FromArgb(248, 38, 86, 132);
                    t.TitleCol      = Color.FromArgb(252, 24, 96, 158);
                    t.ChipFill      = Color.FromArgb(128, 246, 252, 255);
                    t.ChipBorder    = Color.FromArgb(128, 120, 180, 224);
                    t.SepCol        = Color.FromArgb(72, 110, 170, 214);
                    t.HoverTop      = Color.FromArgb(186, 86, 198, 252);
                    t.HoverBot      = Color.FromArgb(214, 38, 126, 238);
                    t.PressTop      = Color.FromArgb(220, 40, 164, 244);
                    t.PressBot      = Color.FromArgb(238, 26, 92, 218);
                    t.AccentRim     = Color.FromArgb(245, 56, 168, 240);
                } else {
                    // Edit Mode — crisp minimalist pale-orange sculpted liquid glass
                    t.ShadowRgb     = Color.FromArgb(255, 226, 152, 88);
                    t.FillTop       = Color.FromArgb(132, 255, 250, 244);
                    t.FillMid       = Color.FromArgb(104, 255, 226, 192);
                    t.FillBot       = Color.FromArgb(148, 252, 196, 144);
                    t.RimRefract    = Color.FromArgb(170, 242, 168, 100);
                    t.OuterEdge     = Color.FromArgb(182, 210, 128, 60);
                    t.InnerWhite    = Color.FromArgb(248, 255, 255, 255);
                    t.CausticEdge   = Color.FromArgb(230, 255, 240, 220);
                    t.TextPrimary   = Color.FromArgb(252, 114, 48, 12);
                    t.TextSecondary = Color.FromArgb(222, 150, 78, 30);
                    t.ChevronCol    = Color.FromArgb(248, 176, 82, 18);
                    t.TitleCol      = Color.FromArgb(252, 184, 78, 12);
                    t.ChipFill      = Color.FromArgb(134, 255, 250, 244);
                    t.ChipBorder    = Color.FromArgb(134, 226, 150, 84);
                    t.SepCol        = Color.FromArgb(78, 220, 148, 84);
                    t.HoverTop      = Color.FromArgb(196, 253, 186, 116);
                    t.HoverBot      = Color.FromArgb(220, 234, 112, 28);
                    t.PressTop      = Color.FromArgb(226, 251, 146, 60);
                    t.PressBot      = Color.FromArgb(240, 217, 88, 16);
                    t.AccentRim     = Color.FromArgb(245, 238, 138, 42);
                }
            } else {
                if (!isEditMode) {
                    // Dark desktop fallback — luminous ice-blue crystal
                    t.ShadowRgb     = Color.FromArgb(255, 10, 24, 42);
                    t.FillTop       = Color.FromArgb(115, 166, 218, 252);
                    t.FillMid       = Color.FromArgb(105, 42, 76, 112);
                    t.FillBot       = Color.FromArgb(148, 24, 48, 78);
                    t.RimRefract    = Color.FromArgb(128, 125, 204, 250);
                    t.OuterEdge     = Color.FromArgb(165, 148, 214, 252);
                    t.InnerWhite    = Color.FromArgb(210, 240, 250, 255);
                    t.CausticEdge   = Color.FromArgb(175, 165, 222, 255);
                    t.TextPrimary   = Color.FromArgb(252, 240, 249, 255);
                    t.TextSecondary = Color.FromArgb(210, 186, 222, 246);
                    t.ChevronCol    = Color.FromArgb(245, 125, 211, 252);
                    t.TitleCol      = Color.FromArgb(252, 125, 211, 252);
                    t.ChipFill      = Color.FromArgb(72, 186, 230, 253);
                    t.ChipBorder    = Color.FromArgb(110, 148, 214, 252);
                    t.SepCol        = Color.FromArgb(70, 148, 214, 252);
                    t.HoverTop      = Color.FromArgb(190, 56, 189, 248);
                    t.HoverBot      = Color.FromArgb(215, 37, 99, 235);
                    t.PressTop      = Color.FromArgb(220, 14, 165, 233);
                    t.PressBot      = Color.FromArgb(240, 29, 78, 216);
                    t.AccentRim     = Color.FromArgb(245, 56, 189, 248);
                } else {
                    // Dark desktop fallback — luminous pale-orange crystal
                    t.ShadowRgb     = Color.FromArgb(255, 32, 18, 8);
                    t.FillTop       = Color.FromArgb(118, 253, 206, 152);
                    t.FillMid       = Color.FromArgb(112, 86, 54, 28);
                    t.FillBot       = Color.FromArgb(154, 58, 34, 16);
                    t.RimRefract    = Color.FromArgb(136, 251, 186, 116);
                    t.OuterEdge     = Color.FromArgb(172, 253, 198, 134);
                    t.InnerWhite    = Color.FromArgb(215, 255, 246, 235);
                    t.CausticEdge   = Color.FromArgb(182, 254, 215, 170);
                    t.TextPrimary   = Color.FromArgb(252, 255, 247, 237);
                    t.TextSecondary = Color.FromArgb(215, 254, 215, 170);
                    t.ChevronCol    = Color.FromArgb(245, 253, 186, 116);
                    t.TitleCol      = Color.FromArgb(252, 253, 186, 116);
                    t.ChipFill      = Color.FromArgb(74, 254, 215, 170);
                    t.ChipBorder    = Color.FromArgb(118, 253, 186, 116);
                    t.SepCol        = Color.FromArgb(74, 253, 186, 116);
                    t.HoverTop      = Color.FromArgb(196, 251, 146, 60);
                    t.HoverBot      = Color.FromArgb(222, 234, 88, 12);
                    t.PressTop      = Color.FromArgb(226, 249, 115, 22);
                    t.PressBot      = Color.FromArgb(240, 194, 65, 12);
                    t.AccentRim     = Color.FromArgb(245, 251, 146, 60);
                }
            }
            return t;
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

                GlassTheme theme = GetGlassTheme(st.IsEditMode, isLightBg);
                float cx = LogicalWheelCx * scale;
                float cy = LogicalWheelCy * scale;
                float outerR = LogicalOuterR * scale;
                float orbR = LogicalOrbR * scale;
                float petalInR = LogicalPetalInR * scale;
                float halfGap = LogicalPetalHalfGap * scale;

                // 1. Delicate concentric crystal recess ring linking the center orb and 4 floating petals
                DrawCenterRecessRing(g, cx, cy, (orbR + petalInR) * 0.5f, scale, theme);

                // 2. Four independent sculpted rounded-corner Liquid Glass petals (Up, Right, Down, Left)
                float[] centerAngles = { -90f, 0f, 90f, 180f };
                float textR = (petalInR + outerR) * 0.512f;
                PointF[] petalCenters = {
                    new PointF(cx, cy - textR),
                    new PointF(cx + textR, cy),
                    new PointF(cx, cy + textR),
                    new PointF(cx - textR, cy)
                };

                for (int dir = 0; dir < 4; dir++) {
                    RadialSlotConfig slot = (st.Wheel != null) ? st.Wheel.GetSlot(dir) : null;
                    bool hasAction = (slot != null && !string.IsNullOrEmpty(slot.hotkey));
                    bool isRecordingThis = ((int)st.RecordingDir == dir);
                    bool isClearingThis = (st.HoldKind == HoldActionKind.ClearSlot && (int)st.HoldDir == dir && st.HoldProgress > 0f);
                    bool isHighlighted = ((int)st.HighlightDir == dir) || (!st.IsEditMode && (int)ui.PressedSector == dir);
                    bool isHovered = (!st.IsEditMode && st.RecordingDir == RadialDir.None && (int)ui.HoverSector == dir);

                    DrawSculptedGlassPetal(
                        g, frostedBackdrop, w, h, cx, cy, petalInR, outerR, centerAngles[dir], halfGap,
                        scale, theme, dir, hasAction, isRecordingThis, isClearingThis, st.HoldProgress, isHighlighted, isHovered);

                    DrawPetalContent(
                        g, st, slot, dir, petalCenters[dir].X, petalCenters[dir].Y, scale, theme,
                        hasAction, isRecordingThis, isClearingThis, isHighlighted, isHovered);
                }

                // 3. Center sculpted 3D crystal water-drop orb (draggable handle)
                DrawCenterGlassOrb(g, st, frostedBackdrop, w, h, cx, cy, orbR, scale, theme, ui);

                // 4. Top-right Close (X) & Bottom-left Resize crystal water-drop buttons
                if (st.RecordingDir == RadialDir.None) {
                    float cornerOff = outerR - 20f * scale;
                    DrawCloseCircleButton(g, frostedBackdrop, w, h, cx + cornerOff, cy - cornerOff, scale, theme, ui);
                    DrawResizeCircleHandle(g, frostedBackdrop, w, h, cx - cornerOff, cy + cornerOff, scale, theme, ui);
                }

                // 5. Bottom clickable crystal capsule ("轮盘 1/2" / "编辑模式 · 轮盘 1/2" / Toast)
                DrawBottomWheelPill(g, st, frostedBackdrop, w, h, cx, cy + outerR + 20f * scale, scale, theme, ui);

                // 6. Right-side crystal Guide Card or Minimized crystal square
                float sideX = cx + outerR + 26f * scale;
                if (ui.GuideMinimized && st.RecordingDir == RadialDir.None) {
                    DrawMinimizedGuideSquare(g, st, frostedBackdrop, w, h, sideX, cy - outerR + 6f * scale, scale, theme, ui);
                } else {
                    DrawSideGuideCard(g, st, frostedBackdrop, w, h, sideX, cy, scale, theme, ui);
                }
            }

            return bmp;
        }

        private static void DrawCenterRecessRing(Graphics g, float cx, float cy, float ringR, float scale, GlassTheme theme) {
            using (var softRing = new Pen(Color.FromArgb(theme.IsLightBg ? 66 : 52, theme.RimRefract), 7.5f * scale))
            using (var whiteGlow = new Pen(Color.FromArgb(theme.IsLightBg ? 190 : 120, 255, 255, 255), 1.6f * scale))
            using (var outerHair = new Pen(Color.FromArgb(theme.IsLightBg ? 95 : 80, theme.OuterEdge), 1.0f * scale)) {
                g.DrawEllipse(softRing, cx - ringR, cy - ringR, ringR * 2f, ringR * 2f);
                g.DrawEllipse(whiteGlow, cx - (ringR - 1.6f * scale), cy - (ringR - 1.6f * scale), (ringR - 1.6f * scale) * 2f, (ringR - 1.6f * scale) * 2f);
                g.DrawEllipse(outerHair, cx - (ringR + 3.2f * scale), cy - (ringR + 3.2f * scale), (ringR + 3.2f * scale) * 2f, (ringR + 3.2f * scale) * 2f);
            }
        }

        private static void DrawSculptedGlassPetal(
            Graphics g, Bitmap frostedBackdrop, int canvasW, int canvasH,
            float cx, float cy, float rIn, float rOut, float centerDeg, float halfGap,
            float scale, GlassTheme theme, int dir, bool hasAction,
            bool isRecording, bool isClearing, float clearProgress, bool isHighlighted, bool isHovered) {

            float crOut = 19f * scale;
            float crIn = 14f * scale;

            using (var petalPath = CreateRoundedSectorPath(cx, cy, rIn, rOut, centerDeg, halfGap, crIn, crOut)) {
                RectangleF bounds = petalPath.GetBounds();
                if (bounds.Width < 4f || bounds.Height < 4f) return;

                // A. Soft luminous colored caustic drop shadow (offset gently down-right like reference)
                int shadowBaseA = theme.IsLightBg ? 34 : 58;
                for (int i = 4; i >= 1; i--) {
                    float ox = (1.6f + i * 1.4f) * scale;
                    float oy = (2.8f + i * 2.1f) * scale;
                    using (var sp = (GraphicsPath)petalPath.Clone())
                    using (var m = new Matrix())
                    using (var sb = new SolidBrush(Color.FromArgb(shadowBaseA / i, theme.ShadowRgb))) {
                        m.Translate(ox, oy);
                        sp.Transform(m);
                        g.FillPath(sb, sp);
                    }
                }

                // B. Crystal glass body clipped cleanly to the rounded petal
                GraphicsState saved = g.Save();
                g.SetClip(petalPath);

                if (frostedBackdrop != null) {
                    g.DrawImage(frostedBackdrop, 0, 0, canvasW, canvasH);
                }

                // Body gradient (airy crystal tint or active highlight state)
                if (isClearing) {
                    int a = 128 + (int)(100 * clearProgress);
                    using (var br = new LinearGradientBrush(bounds, Color.FromArgb(a, 251, 113, 133), Color.FromArgb(Math.Min(238, a + 22), 225, 29, 72), 45f)) {
                        g.FillRectangle(br, bounds);
                    }
                } else if (isRecording) {
                    using (var br = new LinearGradientBrush(bounds, Color.FromArgb(196, 52, 211, 153), Color.FromArgb(222, 5, 150, 105), 45f)) {
                        g.FillRectangle(br, bounds);
                    }
                } else if (isHighlighted) {
                    Color c1 = hasAction ? theme.PressTop : Color.FromArgb(158, 96, 185, 248);
                    Color c2 = hasAction ? theme.PressBot : Color.FromArgb(182, 56, 132, 236);
                    using (var br = new LinearGradientBrush(bounds, c1, c2, 45f)) {
                        g.FillRectangle(br, bounds);
                    }
                } else if (isHovered) {
                    Color c1 = hasAction ? theme.HoverTop : Color.FromArgb(128, 120, 198, 252);
                    Color c2 = hasAction ? theme.HoverBot : Color.FromArgb(152, 68, 146, 244);
                    using (var br = new LinearGradientBrush(bounds, c1, c2, 45f)) {
                        g.FillRectangle(br, bounds);
                    }
                } else {
                    Color cTop = hasAction ? theme.FillTop : Color.FromArgb(Math.Max(50, theme.FillTop.A - 28), theme.FillTop);
                    Color cMid = hasAction ? theme.FillMid : Color.FromArgb(Math.Max(40, theme.FillMid.A - 26), theme.FillMid);
                    Color cBot = hasAction ? theme.FillBot : Color.FromArgb(Math.Max(60, theme.FillBot.A - 32), theme.FillBot);
                    using (var br = new LinearGradientBrush(new PointF(bounds.Left, bounds.Top), new PointF(bounds.Right, bounds.Bottom), cTop, cBot)) {
                        var blend = new ColorBlend(3);
                        blend.Positions = new float[] { 0.0f, 0.50f, 1.0f };
                        blend.Colors = new Color[] { cTop, cMid, cBot };
                        br.InterpolationColors = blend;
                        g.FillRectangle(br, bounds);
                    }
                }

                // Thick inner Fresnel glass refraction wall (signature sculptural edge depth)
                bool vividState = isClearing || isRecording || isHighlighted || isHovered;
                Color fresnelCol = vividState ? Color.FromArgb(115, 255, 255, 255) : theme.RimRefract;
                using (var fresnelPen = new Pen(fresnelCol, 11.5f * scale)) {
                    fresnelPen.LineJoin = LineJoin.Round;
                    g.DrawPath(fresnelPen, petalPath);
                }

                // Soft glossy upper-left curved meniscus sheen inside each petal
                RectangleF sheenRect = new RectangleF(
                    bounds.Left - bounds.Width * 0.08f,
                    bounds.Top - bounds.Height * 0.25f,
                    bounds.Width * 1.16f,
                    bounds.Height * 0.72f);
                using (var sheenPath = new GraphicsPath()) {
                    sheenPath.AddEllipse(sheenRect);
                    using (var sheenBr = new LinearGradientBrush(
                        new PointF(sheenRect.Left, sheenRect.Top), new PointF(sheenRect.Left, sheenRect.Bottom),
                        Color.FromArgb(vividState ? 112 : (theme.IsLightBg ? 152 : 76), 255, 255, 255),
                        Color.FromArgb(0, 255, 255, 255))) {
                        g.FillPath(sheenBr, sheenPath);
                    }
                }

                // Crisp inset second glass wall (double-bevel refraction seen on every petal in reference)
                float inset = 3.2f * scale;
                using (var innerWall = CreateRoundedSectorPath(
                    cx, cy, rIn + inset, rOut - inset, centerDeg, halfGap + inset,
                    Math.Max(4f * scale, crIn - inset), Math.Max(6f * scale, crOut - inset)))
                using (var wallGrad = new LinearGradientBrush(
                    new PointF(bounds.Left, bounds.Top), new PointF(bounds.Right, bounds.Bottom),
                    theme.InnerWhite,
                    vividState ? Color.FromArgb(200, 255, 255, 255) : theme.CausticEdge))
                using (var wallPen = new Pen(wallGrad, 2.0f * scale)) {
                    wallPen.LineJoin = LineJoin.Round;
                    g.DrawPath(wallPen, innerWall);
                }

                // Delicate water-drop micro-bubbles tucked near petal edges (signature reference touch)
                if (!isClearing && !isRecording) {
                    DrawPetalMicroBubbles(g, cx, cy, rIn, rOut, centerDeg, scale, theme, vividState);
                }

                g.Restore(saved);

                // C. Crisp outer crystal edge + directional specular highlight
                using (var specGrad = new LinearGradientBrush(
                    new PointF(bounds.Left, bounds.Top), new PointF(bounds.Right, bounds.Bottom),
                    Color.FromArgb(vividState ? 245 : 235, 255, 255, 255),
                    vividState ? Color.FromArgb(190, 255, 255, 255) : Color.FromArgb(theme.IsLightBg ? 195 : 155, theme.OuterEdge)))
                using (var specPen = new Pen(specGrad, 2.0f * scale))
                using (var outerPen = new Pen(vividState ? Color.FromArgb(165, 255, 255, 255) : theme.OuterEdge, 1.15f * scale)) {
                    specPen.LineJoin = LineJoin.Round;
                    outerPen.LineJoin = LineJoin.Round;
                    g.DrawPath(specPen, petalPath);
                    g.DrawPath(outerPen, petalPath);
                }
            }
        }

        private static void DrawPetalMicroBubbles(
            Graphics g, float cx, float cy, float rIn, float rOut, float centerDeg,
            float scale, GlassTheme theme, bool vivid) {
            // Two tiny symmetric/organic pinpoint water bubbles near outer curve of each petal
            float[,] offsets = {
                { -21f, 0.78f, 2.3f },
                {  23f, 0.56f, 1.8f },
                {  14f, 0.84f, 1.35f }
            };
            Color rimCol = vivid ? Color.FromArgb(145, 255, 255, 255) : Color.FromArgb(theme.IsLightBg ? 130 : 105, theme.OuterEdge);
            using (var rimPen = new Pen(rimCol, 0.85f * scale))
            using (var glintBrush = new SolidBrush(Color.FromArgb(225, 255, 255, 255))) {
                for (int i = 0; i < offsets.GetLength(0); i++) {
                    double rad = (centerDeg + offsets[i, 0]) * Math.PI / 180.0;
                    float r = rIn + (rOut - rIn) * offsets[i, 1];
                    float br = offsets[i, 2] * scale;
                    float bx = cx + (float)Math.Cos(rad) * r;
                    float by = cy + (float)Math.Sin(rad) * r;
                    g.DrawEllipse(rimPen, bx - br, by - br, br * 2f, br * 2f);
                    float gr = Math.Max(0.8f * scale, br * 0.42f);
                    g.FillEllipse(glintBrush, bx - br * 0.45f, by - br * 0.45f, gr, gr);
                }
            }
        }

        private static void DrawPetalContent(
            Graphics g, RadialViewState st, RadialSlotConfig slot, int dir,
            float tx, float ty, float scale, GlassTheme theme,
            bool hasAction, bool isRecording, bool isClearing, bool isHighlighted, bool isHovered) {

            bool activeWhite = isRecording || isClearing || isHighlighted || isHovered;
            string mainText;
            string subHint = "";
            if (isClearing) {
                mainText = "清除中...";
            } else if (isRecording) {
                mainText = string.IsNullOrEmpty(st.RecordingPreview) ? "按键盘/鼠标" : st.RecordingPreview;
                subHint = "方向键取消";
            } else if (hasAction) {
                mainText = InputBridge.FormatComboForDisplay(slot.hotkey);
            } else {
                mainText = st.IsEditMode ? "+ 空" : "—";
            }

            Color chevCol = activeWhite
                ? Color.White
                : (hasAction ? theme.ChevronCol : Color.FromArgb(135, theme.TextSecondary));
            Color txtCol = activeWhite
                ? Color.White
                : (hasAction ? theme.TextPrimary : Color.FromArgb(150, theme.TextSecondary));

            // Clean minimalist chevron matching reference image proportions
            float chevY = ty - (string.IsNullOrEmpty(subHint) ? 16f : 23f) * scale;
            DrawVectorChevron(g, dir, tx, chevY, 7.2f * scale, chevCol, 2.7f * scale);

            // Auto-fit crisp hotkey text directly inside crystal petal (no bulky opaque box)
            float maxTextW = (dir == 0 || dir == 2) ? 140f * scale : 82f * scale;
            float keyPx = (dir == 0 || dir == 2) ? 20f : 18.5f;
            bool hasChinese = ContainsNonAscii(mainText);
            string fontFamily = hasChinese ? "Microsoft YaHei UI" : "Segoe UI";

            Font keyFont = new Font(fontFamily, keyPx * scale, FontStyle.Bold, GraphicsUnit.Pixel);
            SizeF ks = g.MeasureString(mainText, keyFont);
            while (ks.Width > maxTextW && keyPx > 8.5f) {
                keyFont.Dispose();
                keyPx -= 1.0f;
                keyFont = new Font(fontFamily, keyPx * scale, FontStyle.Bold, GraphicsUnit.Pixel);
                ks = g.MeasureString(mainText, keyFont);
            }

            float textY = ty + (string.IsNullOrEmpty(subHint) ? 10f : 3f) * scale;

            using (keyFont)
            using (var kb = new SolidBrush(txtCol)) {
                // Whisper-soft halo behind text ensures effortless legibility over busy desktops without hiding glass
                Color haloCol = activeWhite
                    ? Color.FromArgb(55, 10, 36, 78)
                    : (theme.IsLightBg ? Color.FromArgb(125, 255, 255, 255) : Color.FromArgb(110, 8, 18, 34));
                using (var hb = new SolidBrush(haloCol)) {
                    DrawCentered(g, mainText, keyFont, hb, tx, textY + 1.0f * scale);
                }
                DrawCentered(g, mainText, keyFont, kb, tx, textY);

                if (!string.IsNullOrEmpty(subHint)) {
                    using (var subFont = new Font("Microsoft YaHei UI", 11f * scale, FontStyle.Bold, GraphicsUnit.Pixel)) {
                        DrawCentered(g, subHint, subFont, kb, tx, ty + 26f * scale);
                    }
                }
            }
        }

        private static void DrawVectorChevron(Graphics g, int dir, float cx, float cy, float sz, Color col, float strokeW) {
            PointF[] pts;
            if (dir == 0) { // Up ^
                pts = new PointF[] { new PointF(cx - sz, cy + sz * 0.42f), new PointF(cx, cy - sz * 0.48f), new PointF(cx + sz, cy + sz * 0.42f) };
            } else if (dir == 1) { // Right >
                pts = new PointF[] { new PointF(cx - sz * 0.42f, cy - sz), new PointF(cx + sz * 0.48f, cy), new PointF(cx - sz * 0.42f, cy + sz) };
            } else if (dir == 2) { // Down v
                pts = new PointF[] { new PointF(cx - sz, cy - sz * 0.42f), new PointF(cx, cy + sz * 0.48f), new PointF(cx + sz, cy - sz * 0.42f) };
            } else { // Left <
                pts = new PointF[] { new PointF(cx + sz * 0.42f, cy - sz), new PointF(cx - sz * 0.48f, cy), new PointF(cx + sz * 0.42f, cy + sz) };
            }
            using (var pen = new Pen(col, strokeW)) {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, pts);
            }
        }

        private static void DrawCenterGlassOrb(
            Graphics g, RadialViewState st, Bitmap frostedBackdrop, int canvasW, int canvasH,
            float cx, float cy, float orbR, float scale, GlassTheme theme, OverlayUiState ui) {

            DrawSculptedGlassOrb(
                g, frostedBackdrop, canvasW, canvasH, cx, cy, orbR, scale, theme,
                ui.HoverCenter, false, Color.Empty, Color.Empty);

            // Smooth 1.5s hold progress arc wrapping center crystal orb
            if (st.HoldProgress > 0.001f && st.HoldKind != HoldActionKind.None) {
                Color progCol = st.IsEditMode
                    ? Color.FromArgb(245, 245, 148, 32)
                    : (theme.IsLightBg ? Color.FromArgb(245, 24, 96, 178) : Color.FromArgb(245, 56, 152, 248));
                if (st.HoldKind == HoldActionKind.ClearSlot) progCol = Color.FromArgb(245, 239, 68, 68);
                else if (st.HoldKind == HoldActionKind.AddWheel) progCol = Color.FromArgb(245, 16, 185, 129);

                float pr = orbR - 2.5f * scale;
                using (var progPen = new Pen(progCol, 4.2f * scale)) {
                    progPen.StartCap = LineCap.Round;
                    progPen.EndCap = LineCap.Round;
                    g.DrawArc(progPen, cx - pr, cy - pr, pr * 2f, pr * 2f, -90f, Math.Min(360f, st.HoldProgress * 360f));
                }
            }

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
                                              (hubMain.Length > 1 ? 17.5f : 23f) * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var hubSubFont = new Font("Microsoft YaHei UI", 10.8f * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var hubMainBrush = new SolidBrush(theme.TextPrimary))
            using (var hubSubBrush = new SolidBrush(theme.TextSecondary)) {
                DrawCentered(g, hubMain, hubMainFont, hubMainBrush, cx, cy - 9f * scale);
                DrawCentered(g, hubSub, hubSubFont, hubSubBrush, cx, cy + 13f * scale);
            }
        }

        // Reusable sculpted 3D crystal water-drop orb (used by Center Hub, Close X button, and Resize handle)
        private static void DrawSculptedGlassOrb(
            Graphics g, Bitmap frostedBackdrop, int canvasW, int canvasH,
            float cx, float cy, float r, float scale, GlassTheme theme,
            bool isHover, bool useCustomTint, Color customTop, Color customBot) {

            // 1. Soft colored caustic drop shadow
            int shadowA = theme.IsLightBg ? 34 : 58;
            for (int i = 3; i >= 1; i--) {
                float exp = i * 1.6f * scale;
                float ox = (1.0f + i * 0.9f) * scale;
                float oy = (2.0f + i * 1.4f) * scale;
                using (var sb = new SolidBrush(Color.FromArgb(shadowA / i, theme.ShadowRgb))) {
                    g.FillEllipse(sb, cx - r - exp + ox, cy - r - exp + oy, (r + exp) * 2f, (r + exp) * 2f);
                }
            }

            RectangleF rect = new RectangleF(cx - r, cy - r, r * 2f, r * 2f);
            using (var orbPath = new GraphicsPath()) {
                orbPath.AddEllipse(rect);
                GraphicsState saved = g.Save();
                g.SetClip(orbPath);

                if (frostedBackdrop != null) {
                    g.DrawImage(frostedBackdrop, 0, 0, canvasW, canvasH);
                }

                if (useCustomTint) {
                    using (var br = new LinearGradientBrush(new PointF(cx - r, cy - r), new PointF(cx + r, cy + r), customTop, customBot)) {
                        g.FillEllipse(br, rect);
                    }
                } else {
                    // Radial Fresnel sphere body: airy transparent center deepening smoothly toward refractive perimeter
                    using (var pgb = new PathGradientBrush(orbPath)) {
                        pgb.CenterPoint = new PointF(cx - r * 0.16f, cy - r * 0.18f);
                        pgb.CenterColor = isHover
                            ? Color.FromArgb(Math.Min(235, theme.FillTop.A + 34), theme.FillTop)
                            : Color.FromArgb(Math.Max(70, theme.FillTop.A - 36), theme.FillTop);
                        Color rimFill = isHover
                            ? Color.FromArgb(Math.Min(235, theme.FillBot.A + 38), theme.FillBot)
                            : theme.FillBot;
                        pgb.SurroundColors = new Color[] { rimFill };
                        g.FillEllipse(pgb, rect);
                    }
                }

                // Thick inner Fresnel wall refraction band
                Color innerRefractCol = useCustomTint ? Color.FromArgb(120, 255, 255, 255) : theme.RimRefract;
                using (var fresnel = new Pen(innerRefractCol, Math.Max(2.6f * scale, r * 0.19f))) {
                    g.DrawEllipse(fresnel, rect);
                }

                // Signature curved glossy top-left lens crescent arc (crisp 3D dewdrop dome, keeps center clear)
                float arcR = r - Math.Max(3.4f * scale, r * 0.14f);
                using (var domeArc = new Pen(Color.FromArgb(useCustomTint ? 175 : (theme.IsLightBg ? 235 : 145), 255, 255, 255), Math.Max(2.6f * scale, r * 0.125f))) {
                    domeArc.StartCap = LineCap.Round;
                    domeArc.EndCap = LineCap.Round;
                    g.DrawArc(domeArc, cx - arcR, cy - arcR, arcR * 2f, arcR * 2f, 198f, 62f);
                }
                // Secondary crisp inner refraction depth ring along perimeter
                float depthR = r - Math.Max(1.6f * scale, r * 0.055f);
                using (var depthPen = new Pen(useCustomTint ? Color.FromArgb(95, 255, 255, 255) : Color.FromArgb(theme.IsLightBg ? 150 : 120, theme.OuterEdge), Math.Max(1.4f * scale, r * 0.05f))) {
                    g.DrawEllipse(depthPen, cx - depthR, cy - depthR, depthR * 2f, depthR * 2f);
                }

                // Bright bottom-right caustic bounce arc (light exiting bottom-right of water droplet)
                float bounceR = r - Math.Max(2.4f * scale, r * 0.095f);
                using (var bouncePen = new Pen(Color.FromArgb(useCustomTint ? 200 : 235, 255, 255, 255), Math.Max(1.7f * scale, r * 0.068f))) {
                    bouncePen.StartCap = LineCap.Round;
                    bouncePen.EndCap = LineCap.Round;
                    g.DrawArc(bouncePen, cx - bounceR, cy - bounceR, bounceR * 2f, bounceR * 2f, 18f, 66f);
                }

                // Inset second crystal wall circle
                float inset = Math.Max(1.6f * scale, r * 0.075f);
                using (var innerGrad = new LinearGradientBrush(
                    new PointF(cx - r, cy - r), new PointF(cx + r, cy + r),
                    theme.InnerWhite, useCustomTint ? Color.FromArgb(190, 255, 255, 255) : theme.CausticEdge))
                using (var innerPen = new Pen(innerGrad, Math.Max(1.2f * scale, r * 0.045f))) {
                    g.DrawEllipse(innerPen, cx - (r - inset), cy - (r - inset), (r - inset) * 2f, (r - inset) * 2f);
                }

                g.Restore(saved);

                // Outer crisp crystal rim
                Color edgeCol = isHover && !useCustomTint ? theme.AccentRim : (useCustomTint ? Color.FromArgb(200, 255, 255, 255) : theme.OuterEdge);
                using (var outerSpec = new Pen(Color.FromArgb(235, 255, 255, 255), 1.8f * scale))
                using (var outerHair = new Pen(edgeCol, (isHover ? 1.5f : 1.15f) * scale)) {
                    g.DrawEllipse(outerSpec, cx - r + 0.7f * scale, cy - r + 0.7f * scale, (r - 0.7f * scale) * 2f, (r - 0.7f * scale) * 2f);
                    g.DrawEllipse(outerHair, rect);
                }
            }
        }

        // Reusable sculpted rounded-rect Liquid Glass surface (used by Bottom Pill, Guide Card, and Minimized Badge)
        private static void DrawSculptedRoundedRectGlass(
            Graphics g, Bitmap frostedBackdrop, int canvasW, int canvasH,
            float x, float y, float w, float h, float radius, float scale,
            GlassTheme theme, bool isHover, bool isRecordingAccent) {

            float r = Math.Min(radius, Math.Min(w, h) * 0.5f);

            // 1. Colored caustic drop shadow
            int shadowA = theme.IsLightBg ? 28 : 54;
            Color shCol = isRecordingAccent ? Color.FromArgb(255, 16, 185, 129) : theme.ShadowRgb;
            for (int i = 3; i >= 1; i--) {
                float exp = i * 2.0f * scale;
                float ox = (1.0f + i * 0.8f) * scale;
                float oy = (2.2f + i * 1.5f) * scale;
                using (var sp = CreateRoundedRect(x - exp + ox, y - exp + oy, w + exp * 2f, h + exp * 2f, r + exp))
                using (var sb = new SolidBrush(Color.FromArgb(shadowA / i, shCol))) {
                    g.FillPath(sb, sp);
                }
            }

            using (var path = CreateRoundedRect(x, y, w, h, r)) {
                GraphicsState saved = g.Save();
                g.SetClip(path);

                if (frostedBackdrop != null) {
                    g.DrawImage(frostedBackdrop, 0, 0, canvasW, canvasH);
                }

                // Crystal body gradient
                Color cTop, cMid, cBot;
                if (isRecordingAccent) {
                    cTop = theme.IsLightBg ? Color.FromArgb(164, 236, 253, 245) : Color.FromArgb(148, 22, 74, 58);
                    cMid = theme.IsLightBg ? Color.FromArgb(136, 209, 250, 229) : Color.FromArgb(142, 16, 56, 46);
                    cBot = theme.IsLightBg ? Color.FromArgb(172, 167, 243, 208) : Color.FromArgb(174, 12, 42, 34);
                } else if (isHover) {
                    cTop = Color.FromArgb(Math.Min(230, theme.FillTop.A + 38), theme.FillTop);
                    cMid = Color.FromArgb(Math.Min(215, theme.FillMid.A + 36), theme.FillMid);
                    cBot = Color.FromArgb(Math.Min(232, theme.FillBot.A + 34), theme.FillBot);
                } else {
                    cTop = theme.FillTop;
                    cMid = theme.FillMid;
                    cBot = theme.FillBot;
                }

                using (var tint = new LinearGradientBrush(new PointF(x, y), new PointF(x + w, y + h), cTop, cBot)) {
                    var blend = new ColorBlend(3);
                    blend.Positions = new float[] { 0.0f, 0.50f, 1.0f };
                    blend.Colors = new Color[] { cTop, cMid, cBot };
                    tint.InterpolationColors = blend;
                    g.FillRectangle(tint, x, y, w, h);
                }

                // Inner Fresnel refraction wall
                Color refract = isRecordingAccent ? Color.FromArgb(145, 52, 211, 153) : theme.RimRefract;
                using (var fresnelPen = new Pen(refract, 7.5f * scale)) {
                    fresnelPen.LineJoin = LineJoin.Round;
                    g.DrawPath(fresnelPen, path);
                }

                // Upper glossy curved glass meniscus highlight
                float sheenH = Math.Min(h * 0.48f, 84f * scale);
                using (var sheen = new LinearGradientBrush(
                    new PointF(x, y), new PointF(x, y + sheenH),
                    Color.FromArgb(theme.IsLightBg ? 148 : 66, 255, 255, 255),
                    Color.FromArgb(0, 255, 255, 255))) {
                    g.FillRectangle(sheen, x, y, w, sheenH);
                }

                // Inset second crystal bevel wall
                float inset = 2.6f * scale;
                if (w > inset * 4f && h > inset * 4f) {
                    using (var innerPath = CreateRoundedRect(x + inset, y + inset, w - inset * 2f, h - inset * 2f, Math.Max(2f * scale, r - inset)))
                    using (var wallGrad = new LinearGradientBrush(new PointF(x, y), new PointF(x + w, y + h), theme.InnerWhite, theme.CausticEdge))
                    using (var wallPen = new Pen(wallGrad, 1.7f * scale)) {
                        g.DrawPath(wallPen, innerPath);
                    }
                }

                g.Restore(saved);

                // Crisp outer crystal outline + luminous rim
                Color rimCol = isRecordingAccent
                    ? Color.FromArgb(220, 16, 185, 129)
                    : (isHover ? theme.AccentRim : theme.OuterEdge);
                using (var specPen = new Pen(Color.FromArgb(theme.IsLightBg ? 235 : 175, 255, 255, 255), 1.8f * scale))
                using (var hairPen = new Pen(rimCol, (isHover ? 1.55f : 1.15f) * scale)) {
                    g.DrawPath(specPen, path);
                    g.DrawPath(hairPen, path);
                }
            }
        }

        private static void DrawBottomWheelPill(
            Graphics g, RadialViewState st, Bitmap frostedBackdrop, int canvasW, int canvasH,
            float cx, float pillY, float scale, GlassTheme theme, OverlayUiState ui) {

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
            using (var fMain = new Font("Microsoft YaHei UI", 15.5f * scale, FontStyle.Bold, GraphicsUnit.Pixel)) {
                SizeF pts = g.MeasureString(pillText, fMain);
                float pillW = Math.Max(156f * scale, Math.Min(336f * scale, pts.Width + 46f * scale));
                float pillX = cx - pillW / 2f;
                bool pillClickable = (st.RecordingDir == RadialDir.None);
                bool pillHover = pillClickable && ui.HoverWheelPill;
                if (pillClickable) {
                    ui.WheelPillRect = new RectangleF(pillX, pillY, pillW, pillH);
                }

                DrawSculptedRoundedRectGlass(
                    g, frostedBackdrop, canvasW, canvasH,
                    pillX, pillY, pillW, pillH, pillH / 2f, scale,
                    theme, pillHover, st.RecordingDir != RadialDir.None);

                using (var bMain = new SolidBrush(theme.TextPrimary)) {
                    DrawCentered(g, pillText, fMain, bMain, cx, pillY + pillH / 2f);
                }
            }
        }

        private static void DrawCloseCircleButton(
            Graphics g, Bitmap frostedBackdrop, int canvasW, int canvasH,
            float bx, float by, float scale, GlassTheme theme, OverlayUiState ui) {

            float r = 17f * scale;
            ui.CloseBtnRect = new RectangleF(bx - r - 3f * scale, by - r - 3f * scale, (r + 3f * scale) * 2f, (r + 3f * scale) * 2f);

            DrawSculptedGlassOrb(
                g, frostedBackdrop, canvasW, canvasH, bx, by, r, scale, theme,
                ui.HoverClose, ui.HoverClose,
                Color.FromArgb(225, 251, 113, 133), Color.FromArgb(238, 225, 29, 72));

            float arm = 5.6f * scale;
            Color xCol = ui.HoverClose ? Color.White : theme.TextPrimary;
            using (var pen = new Pen(xCol, 2.2f * scale)) {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, bx - arm, by - arm, bx + arm, by + arm);
                g.DrawLine(pen, bx + arm, by - arm, bx - arm, by + arm);
            }
        }

        private static void DrawResizeCircleHandle(
            Graphics g, Bitmap frostedBackdrop, int canvasW, int canvasH,
            float bx, float by, float scale, GlassTheme theme, OverlayUiState ui) {

            float r = 17f * scale;
            ui.ResizeBtnRect = new RectangleF(bx - r - 4f * scale, by - r - 4f * scale, (r + 4f * scale) * 2f, (r + 4f * scale) * 2f);

            DrawSculptedGlassOrb(
                g, frostedBackdrop, canvasW, canvasH, bx, by, r, scale, theme,
                ui.HoverResize, ui.HoverResize,
                theme.HoverTop, theme.HoverBot);

            float arm = 6.0f * scale;
            float head = 4.1f * scale;
            Color icoCol = ui.HoverResize ? Color.White : theme.TextPrimary;
            using (var pen = new Pen(icoCol, 2.0f * scale)) {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                float x1 = bx - arm, y1 = by + arm;
                float x2 = bx + arm, y2 = by - arm;
                g.DrawLine(pen, x1, y1, x2, y2);
                g.DrawLine(pen, x1, y1, x1 + head, y1);
                g.DrawLine(pen, x1, y1, x1, y1 - head);
                g.DrawLine(pen, x2, y2, x2 - head, y2);
                g.DrawLine(pen, x2, y2, x2, y2 + head);
            }
        }

        private static void DrawMinimizedGuideSquare(
            Graphics g, RadialViewState st, Bitmap frostedBackdrop, int canvasW, int canvasH,
            float boxX, float boxY, float scale, GlassTheme theme, OverlayUiState ui) {

            float boxSize = 68f * scale;
            float radius = 18f * scale;
            ui.MiniBadgeRect = new RectangleF(boxX, boxY, boxSize, boxSize);

            DrawSculptedRoundedRectGlass(
                g, frostedBackdrop, canvasW, canvasH,
                boxX, boxY, boxSize, boxSize, radius, scale,
                theme, ui.HoverGuideToggle, false);

            string line1 = st.IsEditMode ? "编辑" : "操作";
            string line2 = st.IsEditMode ? "规则" : "提示";
            using (var font = new Font("Microsoft YaHei UI", 16f * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(theme.TextPrimary)) {
                DrawCentered(g, line1, font, brush, boxX + boxSize / 2f, boxY + boxSize * 0.35f);
                DrawCentered(g, line2, font, brush, boxX + boxSize / 2f, boxY + boxSize * 0.67f);
            }
        }

        private static void DrawSideGuideCard(
            Graphics g, RadialViewState st, Bitmap frostedBackdrop, int canvasW, int canvasH,
            float cardX, float wheelCy, float scale, GlassTheme theme, OverlayUiState ui) {

            string holdStr = string.IsNullOrEmpty(st.LongPressSecText) ? "1.5s" : st.LongPressSecText;
            string title;
            string[,] rows;
            string footNote = "";
            bool showMinimizeBtn = (st.RecordingDir == RadialDir.None);
            bool isRec = (st.RecordingDir != RadialDir.None);

            if (isRec) {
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
                    { "主页 / 点底部", "循环切换轮盘" },
                    { "长按主页 " + holdStr, "退出编辑模式" },
                    { "短按菜单键", "关闭轮盘" },
                    { "长按菜单 " + holdStr, "新增轮盘（需填满）" }
                };
                footNote = "中心拖动 · 左下缩放 · 空盘自动删";
            } else {
                title = "操作提示";
                rows = new string[,] {
                    { "方向键 / 点击", "触发绑定（滚轮可连滚）" },
                    { "主页 / 点底部", "切换下一个轮盘" },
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
            float radius = 22f * scale;

            DrawSculptedRoundedRectGlass(
                g, frostedBackdrop, canvasW, canvasH,
                cardX, cardY, cardW, cardH, radius, scale,
                theme, false, isRec);

            Color titleColor = isRec
                ? (theme.IsLightBg ? Color.FromArgb(250, 4, 120, 87) : Color.FromArgb(250, 110, 231, 183))
                : theme.TitleCol;

            using (var titleFont = new Font("Microsoft YaHei UI", 15f * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var chipFont = new Font("Microsoft YaHei UI", 12f * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var descFont = new Font("Microsoft YaHei UI", 13f * scale, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var footFont = new Font("Microsoft YaHei UI", 11.5f * scale, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var titleBrush = new SolidBrush(titleColor))
            using (var keyBrush = new SolidBrush(theme.TextPrimary))
            using (var descBrush = new SolidBrush(theme.TextSecondary))
            using (var footBrush = new SolidBrush(theme.TextSecondary))
            using (var sepPen = new Pen(theme.SepCol, 1.0f * scale))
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
                        ? Color.FromArgb(Math.Min(235, theme.ChipFill.A + 60), 255, 255, 255)
                        : theme.ChipFill;
                    Color btnBorder = ui.HoverGuideToggle ? theme.AccentRim : theme.ChipBorder;
                    Color minusCol = ui.HoverGuideToggle ? theme.TitleCol : theme.TextPrimary;

                    using (var bp = CreateRoundedRect(btnX, btnY, btnSz, btnSz, 8f * scale))
                    using (var bbg = new SolidBrush(btnBg))
                    using (var bbd = new Pen(btnBorder, 1.15f * scale))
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

                    using (var cp = CreateRoundedRect(cardX + padX, chipY, chipColW, chipH, 8f * scale))
                    using (var cbg = new SolidBrush(theme.ChipFill))
                    using (var cbd = new Pen(theme.ChipBorder, 1.0f * scale)) {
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

        // Creates a mathematically C1-smooth filleted-corner annular sector petal with exact parallel channel gaps.
        private static GraphicsPath CreateRoundedSectorPath(
            float cx, float cy, float rIn, float rOut, float centerDeg,
            float halfGap, float crIn, float crOut) {

            var p = new GraphicsPath();
            float rcOut = rOut - crOut;
            float rcIn = rIn + crIn;
            if (rcOut <= halfGap + crOut + 1f || rcIn <= halfGap + crIn + 1f || rOut <= rIn + 4f) {
                p.AddArc(cx - rOut, cy - rOut, rOut * 2f, rOut * 2f, centerDeg - 40f, 80f);
                p.AddArc(cx - rIn, cy - rIn, rIn * 2f, rIn * 2f, centerDeg + 40f, -80f);
                p.CloseFigure();
                return p;
            }

            const double Rad2Deg = 180.0 / Math.PI;
            const double Deg2Rad = Math.PI / 180.0;

            float dOutDeg = (float)(Math.Asin((halfGap + crOut) / rcOut) * Rad2Deg);
            float dInDeg  = (float)(Math.Asin((halfGap + crIn) / rcIn) * Rad2Deg);

            float startDiv = centerDeg - 45f;
            float endDiv   = centerDeg + 45f;

            float aOutStart = startDiv + dOutDeg;
            float aOutEnd   = endDiv   - dOutDeg;
            float aInEnd    = endDiv   - dInDeg;
            float aInStart  = startDiv + dInDeg;

            // 1. Outer-start corner fillet
            float osX = cx + (float)(Math.Cos(aOutStart * Deg2Rad) * rcOut);
            float osY = cy + (float)(Math.Sin(aOutStart * Deg2Rad) * rcOut);
            p.AddArc(osX - crOut, osY - crOut, crOut * 2f, crOut * 2f, startDiv - 90f, 90f + dOutDeg);

            // 2. Outer main arc
            p.AddArc(cx - rOut, cy - rOut, rOut * 2f, rOut * 2f, aOutStart, aOutEnd - aOutStart);

            // 3. Outer-end corner fillet
            float oeX = cx + (float)(Math.Cos(aOutEnd * Deg2Rad) * rcOut);
            float oeY = cy + (float)(Math.Sin(aOutEnd * Deg2Rad) * rcOut);
            p.AddArc(oeX - crOut, oeY - crOut, crOut * 2f, crOut * 2f, aOutEnd, 90f + dOutDeg);

            // 4. Inner-end corner fillet (automatically connected by straight side wall)
            float ieX = cx + (float)(Math.Cos(aInEnd * Deg2Rad) * rcIn);
            float ieY = cy + (float)(Math.Sin(aInEnd * Deg2Rad) * rcIn);
            p.AddArc(ieX - crIn, ieY - crIn, crIn * 2f, crIn * 2f, endDiv + 90f, 90f - dInDeg);

            // 5. Inner main arc (counter-clockwise)
            p.AddArc(cx - rIn, cy - rIn, rIn * 2f, rIn * 2f, aInEnd, aInStart - aInEnd);

            // 6. Inner-start corner fillet
            float isX = cx + (float)(Math.Cos(aInStart * Deg2Rad) * rcIn);
            float isY = cy + (float)(Math.Sin(aInStart * Deg2Rad) * rcIn);
            p.AddArc(isX - crIn, isY - crIn, crIn * 2f, crIn * 2f, aInStart + 180f, 90f - dInDeg);

            p.CloseFigure();
            return p;
        }

        private static GraphicsPath CreateRoundedRect(float x, float y, float w, float h, float r) {
            float rad = Math.Max(0.5f, Math.Min(r, Math.Min(w, h) * 0.5f));
            float d = rad * 2f;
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
