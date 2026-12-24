using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace CitrixSyncClipboard
{
    /// <summary>
    /// 配合豆包语音输入法（长按左 Alt 说话、松手一次性上屏）：
    /// 仅在聚焦 Citrix 云桌面时生效，长按左 Alt 弹出液态玻璃悬浮输入板并聚焦，
    /// 接住上屏文字（含 IME 组合态优化与剪贴板兜底双通道）后归还焦点并自动粘贴到云桌面。
    /// </summary>
    internal sealed class VoiceInputPad : Form
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;
        private const int WM_SYSCOMMAND = 0x0112;
        private const int WM_DPICHANGED = 0x02E0;
        private const int SC_KEYMENU = 0xF100;
        private const int VK_LMENU = 0xA4;
        private const uint LLKHF_INJECTED = 0x10;
        private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new IntPtr(-4);

        private const int HoldThresholdMs = 140;
        private const int CommitDebounceMs = 350;
        private const int CommitAfterImeMs = 120;
        private const int CommitComposingFallbackMs = 4000;
        private const int FocusRestoreDelayMs = 80;
        private const int IdleTimeoutMs = 12000;
        private const int FallbackClipboardWindowMs = 8000;
        private const int LogicalWidth = 380;
        private const int MinLogicalHeight = 76;
        private const int MaxLogicalHeight = 204;

        /// <summary>
        /// 真实持有 Win32 EDIT 焦点和 TSF/IME 上下文，放置在父窗体客户区下沿外侧被硬件裁剪，
        /// 彻底避免 Win32 EDIT/IME 通过 GetDC 直接绘制的白底黑字补丁漏到液态玻璃画布上。
        /// </summary>
        private sealed class GlassImeTextBox : TextBox
        {
            private const int WM_IME_STARTCOMPOSITION = 0x010D;
            private const int WM_IME_ENDCOMPOSITION = 0x010E;
            private const int WM_IME_COMPOSITION = 0x010F;
            private const int WM_IME_SETCONTEXT = 0x0281;
            private const int GCS_COMPSTR = 0x0008;
            private const uint CFS_FORCE_POSITION = 0x0020;

            [StructLayout(LayoutKind.Sequential)]
            private struct POINT
            {
                public int X;
                public int Y;
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct RECT
            {
                public int Left;
                public int Top;
                public int Right;
                public int Bottom;
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct COMPOSITIONFORM
            {
                public uint dwStyle;
                public POINT ptCurrentPos;
                public RECT rcArea;
            }

            [DllImport("imm32.dll")]
            private static extern IntPtr ImmGetContext(IntPtr hWnd);

            [DllImport("imm32.dll")]
            private static extern bool ImmReleaseContext(IntPtr hWnd, IntPtr hIMC);

            [DllImport("imm32.dll", CharSet = CharSet.Unicode)]
            private static extern int ImmGetCompositionString(IntPtr hIMC, int dwIndex, byte[] lpBuf, int dwBufLen);

            [DllImport("imm32.dll")]
            private static extern bool ImmSetCompositionWindow(IntPtr hIMC, ref COMPOSITIONFORM lpCompForm);

            public bool IsComposing { get; private set; }
            public string CompositionText { get; private set; }
            public event EventHandler<bool> CompositionChanged;
            public event EventHandler VisualChanged;

            public GlassImeTextBox()
            {
                CompositionText = string.Empty;
            }

            public void ResetCompositionState()
            {
                IsComposing = false;
                CompositionText = string.Empty;
            }

            private void NotifyVisualChanged()
            {
                EventHandler handler = VisualChanged;
                if (handler != null) handler(this, EventArgs.Empty);
            }

            private void RefreshCompositionString()
            {
                IntPtr hImc = ImmGetContext(Handle);
                if (hImc == IntPtr.Zero)
                {
                    return;
                }
                try
                {
                    int bytes = ImmGetCompositionString(hImc, GCS_COMPSTR, null, 0);
                    if (bytes > 0)
                    {
                        byte[] buf = new byte[bytes];
                        int read = ImmGetCompositionString(hImc, GCS_COMPSTR, buf, bytes);
                        if (read > 0)
                        {
                            CompositionText = Encoding.Unicode.GetString(buf, 0, read);
                        }
                    }
                    else
                    {
                        CompositionText = string.Empty;
                    }
                }
                catch
                {
                }
                finally
                {
                    ImmReleaseContext(Handle, hImc);
                }
            }

            private void HideSystemCompositionWindow()
            {
                IntPtr hImc = ImmGetContext(Handle);
                if (hImc == IntPtr.Zero)
                {
                    return;
                }
                try
                {
                    COMPOSITIONFORM cf = new COMPOSITIONFORM();
                    cf.dwStyle = CFS_FORCE_POSITION;
                    cf.ptCurrentPos.X = -32000;
                    cf.ptCurrentPos.Y = -32000;
                    ImmSetCompositionWindow(hImc, ref cf);
                }
                catch
                {
                }
                finally
                {
                    ImmReleaseContext(Handle, hImc);
                }
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_IME_SETCONTEXT)
                {
                    // 清除 ISC_SHOWUICOMPOSITIONWINDOW (0x80000000)，告知系统不要弹出默认白底黑字组合窗
                    if (IntPtr.Size == 8)
                    {
                        m.LParam = new IntPtr(m.LParam.ToInt64() & ~0x80000000L);
                    }
                    else
                    {
                        m.LParam = new IntPtr(m.LParam.ToInt32() & 0x7FFFFFFF);
                    }
                    base.WndProc(ref m);
                    return;
                }
                if (m.Msg == WM_IME_STARTCOMPOSITION)
                {
                    IsComposing = true;
                    HideSystemCompositionWindow();
                    EventHandler<bool> handler = CompositionChanged;
                    if (handler != null) handler(this, true);
                    NotifyVisualChanged();
                }
                else if (m.Msg == WM_IME_COMPOSITION)
                {
                    HideSystemCompositionWindow();
                    base.WndProc(ref m);
                    RefreshCompositionString();
                    NotifyVisualChanged();
                    return;
                }
                else if (m.Msg == WM_IME_ENDCOMPOSITION)
                {
                    IsComposing = false;
                    CompositionText = string.Empty;
                    base.WndProc(ref m);
                    EventHandler<bool> handler = CompositionChanged;
                    if (handler != null) handler(this, false);
                    NotifyVisualChanged();
                    return;
                }
                base.WndProc(ref m);
            }
        }

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            public int AccentState;
            public int AccentFlags;
            public uint GradientColor;
            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr SetActiveWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr SetFocus(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern IntPtr GetKeyboardLayout(uint idThread);

        [DllImport("user32.dll")]
        private static extern IntPtr ActivateKeyboardLayout(IntPtr hkl, uint flags);

        [StructLayout(LayoutKind.Sequential)]
        private struct WIN32_POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WIN32_RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public WIN32_RECT rcMonitor;
            public WIN32_RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        [DllImport("user32.dll")]
        private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out WIN32_POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(WIN32_POINT pt, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        private readonly Action<string, string> logCallback;
        private readonly Action<string> commitCallback;
        private readonly LowLevelKeyboardProc hookProc;
        private IntPtr hookHandle = IntPtr.Zero;

        private readonly GlassImeTextBox txtInput;
        private readonly System.Windows.Forms.Timer holdTimer;
        private readonly System.Windows.Forms.Timer commitTimer;
        private readonly System.Windows.Forms.Timer dispatchTimer;
        private readonly System.Windows.Forms.Timer idleCloseTimer;
        private readonly System.Windows.Forms.Timer caretBlinkTimer;

        private Font statusFont;
        private Font bodyFont;
        private float fontDpiScale;

        private readonly int selfProcessId;
        private IntPtr previousForegroundHwnd = IntPtr.Zero;
        private string pendingDispatchText;
        private string statusText = "正在语音输入 · 松开左 Alt 自动粘贴到云桌面（Esc 取消）";
        private Color statusDotColor = Color.FromArgb(96, 165, 250);
        private float dpiScale = 1.0f;
        private int anchorLeftX;
        private int anchorWidth;
        private int anchorBottomY;
        private int anchorMinTopY;
        private bool caretVisible = true;
        private long leftAltReleasedUtcTicks;

        private volatile bool leftAltDown;
        private volatile bool otherKeyPressed;
        private bool suppressTextEvents;
        private bool padActive;

        public bool IsHookActive
        {
            get { return hookHandle != IntPtr.Zero; }
        }

        public VoiceInputPad(Action<string, string> onLog, Action<string> onVoiceTextCommitted)
        {
            logCallback = onLog;
            commitCallback = onVoiceTextCommitted;
            hookProc = KeyboardHookCallback;
            selfProcessId = Process.GetCurrentProcess().Id;

            EnsureFontsForCurrentDpi();

            SuspendLayout();
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(0, 0, 0);
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);

            txtInput = new GlassImeTextBox();
            txtInput.Multiline = true;
            txtInput.BorderStyle = BorderStyle.None;
            // 保持正常大尺寸和可见焦点，但置于父窗客户区下沿外侧由系统自动裁剪，彻底阻断白底黑字绘出
            txtInput.Location = new Point(16, 160);
            txtInput.Size = new Size(428, 40);
            txtInput.Font = bodyFont;
            txtInput.TextChanged += OnInputTextChanged;
            txtInput.KeyDown += OnInputKeyDown;
            txtInput.CompositionChanged += OnImeCompositionChanged;
            txtInput.VisualChanged += delegate
            {
                UpdateAutoHeight();
                Invalidate();
            };
            Controls.Add(txtInput);

            // 全自绘玻璃浮窗关闭 WinForms 自动缩放，统一由 dpiScale 精确控宽控高，避免首次 Show 触发二次缩放
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(LogicalWidth, MinLogicalHeight);

            ResumeLayout(false);
            PerformLayout();

            holdTimer = new System.Windows.Forms.Timer();
            holdTimer.Interval = HoldThresholdMs;
            holdTimer.Tick += OnHoldTimerTick;

            commitTimer = new System.Windows.Forms.Timer();
            commitTimer.Interval = CommitDebounceMs;
            commitTimer.Tick += OnCommitTimerTick;

            dispatchTimer = new System.Windows.Forms.Timer();
            dispatchTimer.Interval = FocusRestoreDelayMs;
            dispatchTimer.Tick += OnDispatchTimerTick;

            idleCloseTimer = new System.Windows.Forms.Timer();
            idleCloseTimer.Interval = IdleTimeoutMs;
            idleCloseTimer.Tick += OnIdleCloseTimerTick;

            caretBlinkTimer = new System.Windows.Forms.Timer();
            caretBlinkTimer.Interval = 530;
            caretBlinkTimer.Tick += delegate
            {
                if (Visible && padActive)
                {
                    caretVisible = !caretVisible;
                    Invalidate();
                }
            };

            MouseDown += delegate { txtInput.Focus(); };

            // 提前创建句柄以便隐藏状态下安全接收 BeginInvoke
            IntPtr unused = Handle;
        }

        protected override void CreateHandle()
        {
            // 仅将语音浮窗自身设为 Per-Monitor DPI Aware V2：彻底避免混合 DPI 双屏下 Win10 DWM 跨屏反复缩放，
            // 同时不改动主窗口及其他标准 WinForms 弹窗的 DPI 上下文。
            IntPtr prevCtx = EnterPerMonitorV2Context();
            try
            {
                base.CreateHandle();
            }
            finally
            {
                RestoreDpiAwarenessContext(prevCtx);
            }
        }

        private static IntPtr EnterPerMonitorV2Context()
        {
            try
            {
                return SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            }
            catch
            {
                return IntPtr.Zero;
            }
        }

        private static void RestoreDpiAwarenessContext(IntPtr prevCtx)
        {
            if (prevCtx != IntPtr.Zero)
            {
                try
                {
                    SetThreadDpiAwarenessContext(prevCtx);
                }
                catch
                {
                }
            }
        }

        private void EnsureFontsForCurrentDpi()
        {
            float scale = dpiScale > 0.5f ? dpiScale : 1.0f;
            if (statusFont != null && bodyFont != null && Math.Abs(fontDpiScale - scale) < 0.01f)
            {
                return;
            }
            Font oldStatus = statusFont;
            Font oldBody = bodyFont;
            // 使用 GraphicsUnit.Pixel 按目标屏真实物理 DPI 精确缩放，跨屏零偏大/偏小
            statusFont = new Font("Microsoft YaHei UI", 11.5F * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            bodyFont = new Font("Microsoft YaHei UI", 14.2F * scale, FontStyle.Regular, GraphicsUnit.Pixel);
            fontDpiScale = scale;
            if (txtInput != null && !txtInput.IsDisposed)
            {
                txtInput.Font = bodyFont;
            }
            if (oldStatus != null) oldStatus.Dispose();
            if (oldBody != null) oldBody.Dispose();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            PositionHiddenInputControl();
            ApplyLiquidGlassEffect();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (IsHandleCreated)
            {
                PositionHiddenInputControl();
            }
        }

        private void PositionHiddenInputControl()
        {
            if (txtInput == null || txtInput.IsDisposed)
            {
                return;
            }
            int margin = (int)Math.Round(16f * dpiScale);
            int h = (int)Math.Round(40f * dpiScale);
            int w = Width - margin * 2;
            if (w < 100) w = 100;
            txtInput.SetBounds(margin, Height + (int)Math.Round(40f * dpiScale), w, h);
        }

        private void ResolveTargetMonitorMetrics(IntPtr targetWindow, out Rectangle workArea, out float monitorScale)
        {
            workArea = Screen.PrimaryScreen.WorkingArea;
            monitorScale = dpiScale > 0.5f ? dpiScale : 1.0f;

            IntPtr prevCtx = EnterPerMonitorV2Context();
            try
            {
                IntPtr hMon = IntPtr.Zero;
                if (targetWindow != IntPtr.Zero && IsWindow(targetWindow))
                {
                    hMon = MonitorFromWindow(targetWindow, MONITOR_DEFAULTTONEAREST);
                }
                if (hMon == IntPtr.Zero)
                {
                    WIN32_POINT pt;
                    if (GetCursorPos(out pt))
                    {
                        hMon = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
                    }
                }
                if (hMon != IntPtr.Zero)
                {
                    MONITORINFO mi = new MONITORINFO();
                    mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                    if (GetMonitorInfo(hMon, ref mi))
                    {
                        workArea = new Rectangle(
                            mi.rcWork.Left,
                            mi.rcWork.Top,
                            mi.rcWork.Right - mi.rcWork.Left,
                            mi.rcWork.Bottom - mi.rcWork.Top);
                    }

                    try
                    {
                        uint dx, dy;
                        if (GetDpiForMonitor(hMon, 0, out dx, out dy) == 0 && dx >= 72)
                        {
                            monitorScale = dx / 96.0f;
                        }
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
                Screen scr = Screen.FromPoint(Cursor.Position);
                workArea = scr.WorkingArea;
            }
            finally
            {
                RestoreDpiAwarenessContext(prevCtx);
            }
        }

        private void SetPhysicalBounds(int x, int y, int w, int h, bool keepZOrder)
        {
            IntPtr prevCtx = EnterPerMonitorV2Context();
            try
            {
                uint flags = SWP_NOACTIVATE | (keepZOrder ? SWP_NOZORDER : 0u);
                SetWindowPos(Handle, HWND_TOPMOST, x, y, w, h, flags);
            }
            finally
            {
                RestoreDpiAwarenessContext(prevCtx);
            }
        }

        private void ApplyLiquidGlassEffect()
        {
            try
            {
                AccentPolicy accent = new AccentPolicy();
                // 直角窗体下满血启用 ACCENT_ENABLE_ACRYLICBLURBEHIND(4)：高半径 GPU 柔焦模糊 + 细腻磨砂，
                // 彻底将背后文字打散为柔雾不重影，且直角下零黑角零白边。
                accent.AccentState = 4;
                accent.AccentFlags = 2;
                // ABGR: ~43% 不透明深色亚克力玻璃（A=0x6E, B=0x24, G=0x1C, R=0x16），高半径强模糊不重影且明显透光
                accent.GradientColor = 0x6E241C16u;
                int size = Marshal.SizeOf(typeof(AccentPolicy));
                IntPtr ptr = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(accent, ptr, false);
                    WindowCompositionAttributeData data = new WindowCompositionAttributeData();
                    data.Attribute = 19; // WCA_ACCENT_POLICY
                    data.SizeOfData = size;
                    data.Data = ptr;
                    SetWindowCompositionAttribute(Handle, ref data);
                }
                finally
                {
                    Marshal.FreeHGlobal(ptr);
                }
            }
            catch
            {
                // 极老系统不支持 BlurBehind 时降级为柔和半透明深色玻璃
                BackColor = Color.FromArgb(16, 20, 30);
                Opacity = 0.82;
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // 全透底色交由 DWM GPU 高斯模糊渲染，绝不刷实色底
            e.Graphics.Clear(Color.FromArgb(0, 0, 0, 0));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            float s = dpiScale;

            // 1. 顶部微弱发光状态点 + 柔和提示文案（底板完全交由 DWM 原生均匀亚克力磨砂玻璃渲染，不叠加人工打光）
            float dotX = 18f * s;
            float dotY = 16f * s;
            float dotD = 8f * s;
            using (SolidBrush halo = new SolidBrush(Color.FromArgb(72, statusDotColor.R, statusDotColor.G, statusDotColor.B)))
            {
                g.FillEllipse(halo, dotX - 3f * s, dotY - 3f * s, dotD + 6f * s, dotD + 6f * s);
            }
            using (SolidBrush dotBrush = new SolidBrush(statusDotColor))
            {
                g.FillEllipse(dotBrush, dotX, dotY, dotD, dotD);
            }

            using (SolidBrush statusBrush = new SolidBrush(Color.FromArgb(195, 226, 232, 240)))
            {
                g.DrawString(statusText, statusFont, statusBrush, 34f * s, 12.5f * s);
            }

            // 4. 玻璃正文区：实时展示已上屏或 IME 组合优化中文字，彻底告别 Win32 白底黑字补丁
            string liveText = !string.IsNullOrEmpty(txtInput.Text) ? txtInput.Text : txtInput.CompositionText;
            RectangleF textRect = new RectangleF(18f * s, 40f * s, Width - 36f * s, Height - 52f * s);

            if (string.IsNullOrEmpty(liveText))
            {
                if (caretVisible)
                {
                    using (Pen caretPen = new Pen(Color.FromArgb(220, 248, 250, 252), 1.5f * s))
                    {
                        float cx = textRect.Left + 1f * s;
                        g.DrawLine(caretPen, cx, textRect.Top + 2f * s, cx, textRect.Top + 20f * s);
                    }
                }
                string placeholder = leftAltDown ? "正在聆听，请说话..." : "识别中，请稍候...";
                using (SolidBrush hintBrush = new SolidBrush(Color.FromArgb(118, 226, 232, 240)))
                {
                    g.DrawString(placeholder, bodyFont, hintBrush, textRect.Left + 7f * s, textRect.Top + 1f * s);
                }
            }
            else
            {
                using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
                using (SolidBrush textBrush = new SolidBrush(Color.FromArgb(252, 248, 250, 252)))
                {
                    sf.FormatFlags = StringFormatFlags.LineLimit;
                    sf.Trimming = StringTrimming.EllipsisCharacter;
                    g.DrawString(liveText, bodyFont, textBrush, textRect, sf);

                    // 豆包「识别优化中」组合态：在文字底部绘制细腻柔和的琥珀微光下划线
                    if (txtInput.IsComposing)
                    {
                        SizeF measured = g.MeasureString(liveText, bodyFont, textRect.Size, sf);
                        float lineW = Math.Min(textRect.Width, measured.Width);
                        float lineY = Math.Min(textRect.Bottom - 2f * s, textRect.Top + measured.Height + 1f * s);
                        if (lineW > 4f)
                        {
                            using (Pen compPen = new Pen(Color.FromArgb(170, 251, 191, 36), 1.5f * s))
                            {
                                g.DrawLine(compPen, textRect.Left, lineY, textRect.Left + lineW, lineY);
                            }
                        }
                    }
                }
            }
        }

        private void SetStatusIndicator(Color dotColor, string text)
        {
            statusDotColor = dotColor;
            statusText = text;
            Invalidate();
        }

        private void UpdateAutoHeight()
        {
            if (IsDisposed || !IsHandleCreated)
            {
                return;
            }

            float s = dpiScale;
            int minH = (int)Math.Round(MinLogicalHeight * s);
            int maxH = (int)Math.Round(MaxLogicalHeight * s);
            if (maxH < minH) maxH = minH;

            string liveText = !string.IsNullOrEmpty(txtInput.Text) ? txtInput.Text : txtInput.CompositionText;
            int targetH = minH;

            if (!string.IsNullOrEmpty(liveText))
            {
                float maxTextW = Math.Max(80f, Width - 36f * s);
                float maxTextH = Math.Max(24f, maxH - 52f * s);
                try
                {
                    using (Graphics g = CreateGraphics())
                    using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
                    {
                        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                        sf.FormatFlags = StringFormatFlags.LineLimit;
                        SizeF measured = g.MeasureString(liveText, bodyFont, new SizeF(maxTextW, maxTextH), sf);
                        int desired = (int)Math.Ceiling(40f * s + measured.Height + 16f * s);
                        if (desired > targetH) targetH = desired;
                        if (targetH > maxH) targetH = maxH;
                    }
                }
                catch
                {
                }
            }

            if (targetH != Height)
            {
                int bottom = anchorBottomY > 0 ? anchorBottomY : (Top + Height);
                int nextTop = bottom - targetH;
                if (anchorMinTopY > 0 && nextTop < anchorMinTopY)
                {
                    nextTop = anchorMinTopY;
                }
                int w = anchorWidth > 0 ? anchorWidth : Width;
                int x = anchorWidth > 0 ? anchorLeftX : Left;
                SetPhysicalBounds(x, nextTop, w, targetH, true);
            }
        }

        /// <summary>
        /// 终极兜底通道：若豆包因焦点竞态或输入法状态回退为“已复制，粘贴即可使用”写入剪贴板，
        /// 且当前语音输入板正处于松手等待上屏空窗期，自动接管并走 VoiceText 传入云桌面粘贴。
        /// </summary>
        public bool TryConsumeFallbackClipboardText(string text)
        {
            if (IsDisposed || !padActive || !Visible || leftAltDown)
            {
                return false;
            }
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(text.Trim()))
            {
                return false;
            }
            // 若输入框已有文字（或正在组合态上屏），交由正常输入框通道处理，不重复抢占
            if (txtInput.IsComposing || !string.IsNullOrEmpty(txtInput.Text.Trim()))
            {
                return false;
            }
            if (leftAltReleasedUtcTicks <= 0 ||
                (DateTime.UtcNow.Ticks - leftAltReleasedUtcTicks) > TimeSpan.FromMilliseconds(FallbackClipboardWindowMs).Ticks)
            {
                return false;
            }

            string cleanText = text.Trim();
            if (logCallback != null)
            {
                logCallback("INFO", "语音增强: 检测到语音结果已写入剪贴板（" + cleanText.Length + " 字），自动接管并传入云桌面粘贴");
            }
            ScheduleCommitAndDismiss(cleanText);
            return true;
        }

        public bool StartHook(out int win32Error)
        {
            win32Error = 0;
            if (hookHandle != IntPtr.Zero)
            {
                return true;
            }

            IntPtr moduleHandle = IntPtr.Zero;
            try
            {
                using (Process curProcess = Process.GetCurrentProcess())
                using (ProcessModule curModule = curProcess.MainModule)
                {
                    if (curModule != null)
                    {
                        moduleHandle = GetModuleHandle(curModule.ModuleName);
                    }
                }
            }
            catch
            {
            }

            hookHandle = SetWindowsHookEx(WH_KEYBOARD_LL, hookProc, moduleHandle, 0);
            if (hookHandle == IntPtr.Zero)
            {
                win32Error = Marshal.GetLastWin32Error();
                return false;
            }
            return true;
        }

        public void StopHook()
        {
            if (hookHandle != IntPtr.Zero)
            {
                UnhookWindowsHookEx(hookHandle);
                hookHandle = IntPtr.Zero;
            }
            leftAltDown = false;
            otherKeyPressed = false;
            dispatchTimer.Stop();
            pendingDispatchText = null;
            DismissPad(false);
        }

        private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                KBDLLHOOKSTRUCT info = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                bool injected = (info.flags & LLKHF_INJECTED) != 0;

                if (!injected)
                {
                    bool isDown = (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN);
                    bool isUp = (msg == WM_KEYUP || msg == WM_SYSKEYUP);

                    if (info.vkCode == VK_LMENU)
                    {
                        if (isDown && !leftAltDown)
                        {
                            leftAltDown = true;
                            otherKeyPressed = false;
                            SafeBeginInvoke(OnLeftAltPressedOnUi);
                        }
                        else if (isUp && leftAltDown)
                        {
                            leftAltDown = false;
                            SafeBeginInvoke(OnLeftAltReleasedOnUi);
                        }
                    }
                    else if (isDown && leftAltDown)
                    {
                        // 期间按了其他物理键（如 Alt+Tab / Alt+F4），立即取消长按语音触发，绝不干扰快捷键
                        otherKeyPressed = true;
                        SafeBeginInvoke(CancelHoldOrEmptyPadOnUi);
                    }
                }
            }

            return CallNextHookEx(hookHandle, nCode, wParam, lParam);
        }

        private void SafeBeginInvoke(MethodInvoker action)
        {
            if (IsDisposed || !IsHandleCreated)
            {
                return;
            }
            try
            {
                BeginInvoke(action);
            }
            catch
            {
            }
        }

        private void OnLeftAltPressedOnUi()
        {
            if (IsDisposed)
            {
                return;
            }
            idleCloseTimer.Stop();
            leftAltReleasedUtcTicks = 0;

            if (padActive && Visible)
            {
                SetStatusIndicator(Color.FromArgb(96, 165, 250), "正在语音输入 · 松开左 Alt 自动粘贴到云桌面（Esc 取消）");
                return;
            }

            // 仅当当前焦点位于 Citrix 云桌面窗口时才触发语音输入板，避免干扰本地其他软件正常使用豆包语音
            IntPtr fg = GetForegroundWindow();
            if (!IsCitrixDesktopWindow(fg))
            {
                holdTimer.Stop();
                return;
            }

            previousForegroundHwnd = fg;
            holdTimer.Stop();
            holdTimer.Start();
        }

        private void CancelHoldOrEmptyPadOnUi()
        {
            if (IsDisposed)
            {
                return;
            }
            holdTimer.Stop();
            // 若浮窗刚因长按左 Alt 闪出但用户紧接着按了其他键（如慢速 Alt+Tab），立刻静默撤回且不抢焦点
            if (padActive && Visible && !txtInput.IsComposing && string.IsNullOrEmpty(txtInput.Text))
            {
                DismissPad(false);
            }
        }

        private void OnHoldTimerTick(object sender, EventArgs e)
        {
            holdTimer.Stop();
            if (!leftAltDown || otherKeyPressed || IsDisposed)
            {
                return;
            }
            if (!IsCitrixDesktopWindow(GetForegroundWindow()))
            {
                return;
            }
            ShowPadForVoice();
        }

        private void OnLeftAltReleasedOnUi()
        {
            if (IsDisposed)
            {
                return;
            }
            holdTimer.Stop();

            if (!padActive || !Visible)
            {
                return;
            }

            leftAltReleasedUtcTicks = DateTime.UtcNow.Ticks;

            if (GetForegroundWindow() == Handle && !txtInput.Focused)
            {
                txtInput.Focus();
            }

            if (txtInput.IsComposing)
            {
                SetStatusIndicator(Color.FromArgb(251, 191, 36), "正在识别优化，完成后自动粘贴...（Esc 取消）");
                commitTimer.Stop();
                commitTimer.Interval = CommitComposingFallbackMs;
                commitTimer.Start();
            }
            else if (!string.IsNullOrEmpty(txtInput.Text.Trim()))
            {
                commitTimer.Stop();
                commitTimer.Interval = CommitDebounceMs;
                commitTimer.Start();
            }
            else
            {
                SetStatusIndicator(Color.FromArgb(251, 191, 36), "等待语音文字上屏...（Esc 取消）");
                idleCloseTimer.Stop();
                idleCloseTimer.Start();
            }
        }

        private void ShowPadForVoice()
        {
            commitTimer.Stop();
            idleCloseTimer.Stop();
            leftAltReleasedUtcTicks = 0;

            suppressTextEvents = true;
            txtInput.ResetCompositionState();
            txtInput.Clear();
            suppressTextEvents = false;

            caretVisible = true;
            SetStatusIndicator(Color.FromArgb(96, 165, 250), "正在语音输入 · 松开左 Alt 自动粘贴到云桌面（Esc 取消）");

            // 继承原前台窗口的输入法布局（避免新进程默认英文键盘导致豆包退回剪贴板模式）
            try
            {
                IntPtr prevFg = GetForegroundWindow();
                if (prevFg != IntPtr.Zero)
                {
                    uint prevPid;
                    uint prevThread = GetWindowThreadProcessId(prevFg, out prevPid);
                    if (prevThread != 0)
                    {
                        IntPtr prevHkl = GetKeyboardLayout(prevThread);
                        if (prevHkl != IntPtr.Zero)
                        {
                            ActivateKeyboardLayout(prevHkl, 0);
                        }
                    }
                }
            }
            catch
            {
            }

            Rectangle area;
            float monScale;
            ResolveTargetMonitorMetrics(previousForegroundHwnd, out area, out monScale);
            dpiScale = monScale;
            EnsureFontsForCurrentDpi();

            int targetW = (int)Math.Round(LogicalWidth * dpiScale);
            int minH = (int)Math.Round(MinLogicalHeight * dpiScale);
            anchorWidth = targetW;
            anchorLeftX = area.Left + (area.Width - targetW) / 2;
            anchorBottomY = area.Bottom - (int)Math.Round(82f * dpiScale);
            anchorMinTopY = area.Top + (int)Math.Round(20f * dpiScale);
            int y = anchorBottomY - minH;
            if (y < anchorMinTopY) y = anchorMinTopY;

            padActive = true;
            SetPhysicalBounds(anchorLeftX, y, targetW, minH, false);
            if (!Visible)
            {
                Show();
                SetPhysicalBounds(anchorLeftX, y, targetW, minH, false);
            }
            TopMost = true;
            bool fgOk = ForceForegroundWindow(Handle, txtInput.Handle);
            txtInput.Focus();
            caretBlinkTimer.Start();
            Invalidate();

            if (logCallback != null)
            {
                bool focused = (GetForegroundWindow() == Handle);
                if (focused)
                {
                    logCallback("INFO", "语音增强: 检测到长按左 Alt，已弹出并聚焦语音输入板");
                }
                else
                {
                    logCallback("WARN", "语音增强: 检测到长按左 Alt，已弹出输入板但未能切到前台焦点（SetForeground=" + fgOk + "，当前前台: " + DescribeWindow(GetForegroundWindow()) + "）");
                }
            }
        }

        private void OnImeCompositionChanged(object sender, bool composing)
        {
            if (!padActive || IsDisposed)
            {
                return;
            }
            if (composing)
            {
                idleCloseTimer.Stop();
                if (!leftAltDown)
                {
                    SetStatusIndicator(Color.FromArgb(251, 191, 36), "正在识别优化，完成后自动粘贴...（Esc 取消）");
                    commitTimer.Stop();
                    commitTimer.Interval = CommitComposingFallbackMs;
                    commitTimer.Start();
                }
            }
            else if (!leftAltDown && !string.IsNullOrEmpty(txtInput.Text.Trim()))
            {
                commitTimer.Stop();
                commitTimer.Interval = CommitAfterImeMs;
                commitTimer.Start();
            }
            UpdateAutoHeight();
            Invalidate();
        }

        private void OnInputTextChanged(object sender, EventArgs e)
        {
            if (suppressTextEvents || !padActive || IsDisposed)
            {
                return;
            }
            idleCloseTimer.Stop();
            UpdateAutoHeight();
            Invalidate();

            if (string.IsNullOrEmpty(txtInput.Text.Trim()))
            {
                commitTimer.Stop();
                return;
            }

            // 豆包松手上屏后：若处于下划线组合态（识别优化中）则等待定稿，否则走短防抖自动粘贴
            if (!leftAltDown)
            {
                commitTimer.Stop();
                commitTimer.Interval = txtInput.IsComposing ? CommitComposingFallbackMs : CommitDebounceMs;
                commitTimer.Start();
            }
        }

        private void OnInputKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                if (logCallback != null)
                {
                    logCallback("INFO", "语音增强: 已手动取消本次输入");
                }
                DismissPad(true);
            }
            else if (e.KeyCode == Keys.Enter && !e.Shift)
            {
                e.SuppressKeyPress = true;
                CommitCurrentText();
            }
        }

        private void OnCommitTimerTick(object sender, EventArgs e)
        {
            commitTimer.Stop();
            if (leftAltDown || !padActive || IsDisposed)
            {
                return;
            }
            CommitCurrentText();
        }

        private void CommitCurrentText()
        {
            commitTimer.Stop();
            idleCloseTimer.Stop();

            string text = !string.IsNullOrEmpty(txtInput.Text.Trim())
                ? txtInput.Text.Trim()
                : (txtInput.CompositionText ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(text))
            {
                DismissPad(true);
                return;
            }

            if (logCallback != null)
            {
                logCallback("INFO", "语音增强: 已接收语音文字（" + text.Length + " 字），正在归还焦点并传入云桌面自动粘贴");
            }
            ScheduleCommitAndDismiss(text);
        }

        private void ScheduleCommitAndDismiss(string text)
        {
            // 先立刻隐藏浮窗并将前台焦点还给 Citrix 云桌面，稍等焦点稳定后再发 VoiceText，
            // 确保云桌面接收端执行自动粘贴时输入框已恢复激活。
            DismissPad(true);

            if (dispatchTimer.Enabled && !string.IsNullOrEmpty(pendingDispatchText))
            {
                string prev = pendingDispatchText;
                pendingDispatchText = null;
                dispatchTimer.Stop();
                DispatchVoiceText(prev);
            }

            pendingDispatchText = text;
            dispatchTimer.Start();
        }

        private void OnDispatchTimerTick(object sender, EventArgs e)
        {
            dispatchTimer.Stop();
            string text = pendingDispatchText;
            pendingDispatchText = null;
            if (!string.IsNullOrEmpty(text))
            {
                DispatchVoiceText(text);
            }
        }

        private void DispatchVoiceText(string text)
        {
            try
            {
                if (commitCallback != null)
                {
                    commitCallback(text);
                }
                else
                {
                    Clipboard.SetDataObject(text, true, 5, 40);
                }
            }
            catch (Exception ex)
            {
                if (logCallback != null)
                {
                    logCallback("WARN", "语音文字发送失败: " + ex.Message);
                }
            }
        }

        private void OnIdleCloseTimerTick(object sender, EventArgs e)
        {
            idleCloseTimer.Stop();
            if (logCallback != null)
            {
                logCallback("INFO", "语音增强: 等待超时未收到文字，已自动收起输入板");
            }
            DismissPad(true);
        }

        private void DismissPad(bool restorePreviousFocus)
        {
            holdTimer.Stop();
            commitTimer.Stop();
            idleCloseTimer.Stop();
            caretBlinkTimer.Stop();
            padActive = false;
            leftAltReleasedUtcTicks = 0;

            // 先趁自身仍在前台时把焦点稳稳交还给原窗口（Citrix），再隐藏自己，避免 Hide 后焦点乱跳
            if (restorePreviousFocus && previousForegroundHwnd != IntPtr.Zero && IsWindow(previousForegroundHwnd))
            {
                try
                {
                    ForceForegroundWindow(previousForegroundHwnd, IntPtr.Zero);
                }
                catch
                {
                }
            }

            if (!IsDisposed)
            {
                suppressTextEvents = true;
                txtInput.ResetCompositionState();
                txtInput.Clear();
                suppressTextEvents = false;
                if (Visible)
                {
                    Hide();
                }
            }
        }

        private static bool ForceForegroundWindow(IntPtr targetHwnd, IntPtr focusChildHwnd)
        {
            if (targetHwnd == IntPtr.Zero || !IsWindow(targetHwnd))
            {
                return false;
            }

            IntPtr fgHwnd = GetForegroundWindow();
            uint curThread = GetCurrentThreadId();
            uint fgPid;
            uint fgThread = fgHwnd != IntPtr.Zero ? GetWindowThreadProcessId(fgHwnd, out fgPid) : 0;
            uint targetPid;
            uint targetThread = GetWindowThreadProcessId(targetHwnd, out targetPid);

            bool attachedFg = false;
            bool attachedTarget = false;
            bool setOk = false;
            try
            {
                if (fgThread != 0 && fgThread != curThread)
                {
                    attachedFg = AttachThreadInput(fgThread, curThread, true);
                }
                if (targetThread != 0 && targetThread != curThread && targetThread != fgThread)
                {
                    attachedTarget = AttachThreadInput(targetThread, curThread, true);
                }

                BringWindowToTop(targetHwnd);
                setOk = SetForegroundWindow(targetHwnd);
                if (targetThread == curThread)
                {
                    SetActiveWindow(targetHwnd);
                    if (focusChildHwnd != IntPtr.Zero)
                    {
                        SetFocus(focusChildHwnd);
                    }
                }
            }
            finally
            {
                if (attachedTarget)
                {
                    AttachThreadInput(targetThread, curThread, false);
                }
                if (attachedFg)
                {
                    AttachThreadInput(fgThread, curThread, false);
                }
            }

            return setOk || GetForegroundWindow() == targetHwnd;
        }

        private static string DescribeWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
            {
                return "无";
            }
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            string procName = "pid=" + pid;
            try
            {
                using (Process proc = Process.GetProcessById((int)pid))
                {
                    if (!string.IsNullOrEmpty(proc.ProcessName))
                    {
                        procName = proc.ProcessName;
                    }
                }
            }
            catch
            {
            }
            return procName;
        }

        private bool IsCitrixDesktopWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
            {
                return false;
            }

            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0 || (int)pid == selfProcessId)
            {
                return false;
            }

            string procName = string.Empty;
            try
            {
                using (Process proc = Process.GetProcessById((int)pid))
                {
                    procName = proc.ProcessName ?? string.Empty;
                }
            }
            catch
            {
            }

            string title = string.Empty;
            try
            {
                StringBuilder sb = new StringBuilder(256);
                int len = GetWindowText(hwnd, sb, sb.Capacity);
                if (len > 0)
                {
                    title = sb.ToString();
                }
            }
            catch
            {
            }

            return IsCitrixTarget(procName, title);
        }

        internal static bool IsCitrixTarget(string processName, string windowTitle)
        {
            if (!string.IsNullOrEmpty(processName))
            {
                if (processName.StartsWith("wfica", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(processName, "CDViewer", StringComparison.OrdinalIgnoreCase) ||
                    processName.StartsWith("Citrix.", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(processName, "CitrixViewer", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            if (!string.IsNullOrEmpty(windowTitle))
            {
                if (windowTitle.IndexOf("Desktop Viewer", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    windowTitle.IndexOf("Citrix Viewer", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        protected override void WndProc(ref Message m)
        {
            // 阻止单独按下/松开 Alt 时 WinForms 激活系统菜单并把光标移出文本框
            if (m.Msg == WM_SYSCOMMAND && ((int)m.WParam & 0xFFF0) == SC_KEYMENU)
            {
                return;
            }
            // 尺寸和字体已按目标显示器真实 DPI 自行精确计算，忽略系统默认跨屏重缩放建议
            if (m.Msg == WM_DPICHANGED)
            {
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                StopHook();
                holdTimer.Dispose();
                commitTimer.Dispose();
                dispatchTimer.Dispose();
                idleCloseTimer.Dispose();
                caretBlinkTimer.Dispose();
                if (statusFont != null) statusFont.Dispose();
                if (bodyFont != null) bodyFont.Dispose();
            }
            else if (hookHandle != IntPtr.Zero)
            {
                UnhookWindowsHookEx(hookHandle);
                hookHandle = IntPtr.Zero;
            }
            base.Dispose(disposing);
        }
    }
}
