using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace CitrixSyncClipboard
{
    public sealed class SyncLogEventArgs : EventArgs
    {
        public string Level;
        public string Message;
        public DateTime Timestamp;

        public SyncLogEventArgs(string level, string message)
        {
            Level = level;
            Message = message;
            Timestamp = DateTime.Now;
        }
    }

    public static class NativeMethods
    {
        public const int WM_CLIPBOARDUPDATE = 0x031D;
        public const int WM_SYSCOMMAND = 0x0112;
        public const uint MF_SEPARATOR = 0x00000800;
        public const uint MF_STRING = 0x00000000;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool AddClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern IntPtr GetSystemMenu(IntPtr hWnd, bool bRevert);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool AppendMenu(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string lpNewItem);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKey(uint uCode, uint uMapType);

        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const ushort VK_CONTROL = 0x11;
        private const ushort VK_V = 0x56;

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)]
            public MOUSEINPUT mi;
            [FieldOffset(0)]
            public KEYBDINPUT ki;
            [FieldOffset(0)]
            public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        public static int GetInputStructSize()
        {
            return Marshal.SizeOf(typeof(INPUT));
        }

        public static bool IsCurrentProcessForeground()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero)
            {
                return false;
            }
            uint pid;
            GetWindowThreadProcessId(fg, out pid);
            return pid != 0 && (int)pid == System.Diagnostics.Process.GetCurrentProcess().Id;
        }

        private static INPUT CreateKeyInput(ushort vk, bool keyUp)
        {
            INPUT input = new INPUT();
            input.type = INPUT_KEYBOARD;
            input.u.ki.wVk = vk;
            input.u.ki.wScan = (ushort)MapVirtualKey(vk, 0);
            input.u.ki.dwFlags = keyUp ? KEYEVENTF_KEYUP : 0;
            input.u.ki.time = 0;
            input.u.ki.dwExtraInfo = IntPtr.Zero;
            return input;
        }

        /// <summary>
        /// 使用 Win32 SendInput 模拟 Ctrl+V，将剪贴板中的语音文字自动粘贴到当前前台输入框。
        /// </summary>
        public static bool SimulateCtrlV()
        {
            int cbSize = Marshal.SizeOf(typeof(INPUT));
            INPUT[] ctrlDown = new INPUT[] { CreateKeyInput(VK_CONTROL, false) };
            INPUT[] vDown = new INPUT[] { CreateKeyInput(VK_V, false) };
            INPUT[] vUp = new INPUT[] { CreateKeyInput(VK_V, true) };
            INPUT[] ctrlUp = new INPUT[] { CreateKeyInput(VK_CONTROL, true) };

            bool ok = true;
            if (SendInput(1, ctrlDown, cbSize) != 1)
            {
                return false;
            }
            try
            {
                Thread.Sleep(15);
                if (SendInput(1, vDown, cbSize) != 1) ok = false;
                Thread.Sleep(15);
                if (SendInput(1, vUp, cbSize) != 1) ok = false;
                Thread.Sleep(10);
            }
            finally
            {
                if (SendInput(1, ctrlUp, cbSize) != 1) ok = false;
            }
            return ok;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NOTIFYICONIDENTIFIER
        {
            public uint cbSize;
            public IntPtr hWnd;
            public uint uID;
            public Guid guidItem;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("shell32.dll")]
        private static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER identifier, out RECT iconLocation);

        [DllImport("kernel32.dll")]
        public static extern bool AttachConsole(int dwProcessId);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(
            IntPtr tokenHandle,
            int tokenInformationClass,
            IntPtr tokenInformation,
            int tokenInformationLength,
            out int returnLength);

        [DllImport("advapi32.dll")]
        private static extern IntPtr GetSidSubAuthorityCount(IntPtr pSid);

        [DllImport("advapi32.dll")]
        private static extern IntPtr GetSidSubAuthority(IntPtr pSid, uint nSubAuthority);

        [StructLayout(LayoutKind.Sequential)]
        private struct SID_AND_ATTRIBUTES
        {
            public IntPtr Sid;
            public uint Attributes;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TOKEN_MANDATORY_LABEL
        {
            public SID_AND_ATTRIBUTES Label;
        }

        /// <summary>
        /// 只读检测当前进程是否被降权到低完整性级别（Low IL, RID &lt; 0x2000）。
        /// </summary>
        public static bool IsLowIntegrityProcess()
        {
            const uint TOKEN_QUERY = 0x0008;
            const int TokenIntegrityLevel = 25;
            const int SECURITY_MANDATORY_MEDIUM_RID = 0x2000;

            IntPtr hToken = IntPtr.Zero;
            IntPtr buffer = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, out hToken))
                {
                    return false;
                }

                int needed = 0;
                GetTokenInformation(hToken, TokenIntegrityLevel, IntPtr.Zero, 0, out needed);
                if (needed <= 0)
                {
                    return false;
                }

                buffer = Marshal.AllocHGlobal(needed);
                if (!GetTokenInformation(hToken, TokenIntegrityLevel, buffer, needed, out needed))
                {
                    return false;
                }

                TOKEN_MANDATORY_LABEL tml = (TOKEN_MANDATORY_LABEL)Marshal.PtrToStructure(buffer, typeof(TOKEN_MANDATORY_LABEL));
                if (tml.Label.Sid == IntPtr.Zero)
                {
                    return false;
                }

                IntPtr countPtr = GetSidSubAuthorityCount(tml.Label.Sid);
                if (countPtr == IntPtr.Zero)
                {
                    return false;
                }
                byte subCount = Marshal.ReadByte(countPtr);
                if (subCount == 0)
                {
                    return false;
                }

                IntPtr ridPtr = GetSidSubAuthority(tml.Label.Sid, (uint)(subCount - 1));
                if (ridPtr == IntPtr.Zero)
                {
                    return false;
                }
                int rid = Marshal.ReadInt32(ridPtr);
                return rid < SECURITY_MANDATORY_MEDIUM_RID;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (buffer != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(buffer);
                }
                if (hToken != IntPtr.Zero)
                {
                    CloseHandle(hToken);
                }
            }
        }

        public static bool IsTrayIconRegistered(NotifyIcon trayIcon)
        {
            if (trayIcon == null || !trayIcon.Visible)
            {
                return false;
            }

            try
            {
                BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                FieldInfo winField = typeof(NotifyIcon).GetField("window", flags);
                FieldInfo idField = typeof(NotifyIcon).GetField("id", flags);
                if (winField == null || idField == null)
                {
                    return true;
                }

                NativeWindow nw = winField.GetValue(trayIcon) as NativeWindow;
                if (nw == null || nw.Handle == IntPtr.Zero)
                {
                    return false;
                }

                int uid = (int)idField.GetValue(trayIcon);
                NOTIFYICONIDENTIFIER ident = new NOTIFYICONIDENTIFIER();
                ident.cbSize = (uint)Marshal.SizeOf(typeof(NOTIFYICONIDENTIFIER));
                ident.hWnd = nw.Handle;
                ident.uID = (uint)uid;
                RECT rect;
                return Shell_NotifyIconGetRect(ref ident, out rect) >= 0;
            }
            catch
            {
                return false;
            }
        }
    }

    public sealed class SyncEngine : IDisposable
    {
        private readonly Control uiControl;
        private readonly System.Windows.Forms.Timer debounceTimer;
        private readonly object writeLock = new object();

        private AppConfig config;
        private bool isRunning;
        private bool clipboardListenerAdded;

        // 发送端状态
        private long lastSeq;
        private PayloadType lastSentType;
        private int lastSentLength = -1;
        private uint lastSentCrc;
        private int suppressClipboardTextLen = -1;
        private uint suppressClipboardTextCrc;
        private long suppressClipboardUntilUtcTicks;
        private byte[] pendingWriteBytes;
        private string pendingWriteSummary;
        private int writerScheduled;
        private bool writeErrorShown;

        // 接收端状态
        private Thread pollThread;
        private ManualResetEventSlim stopEvent;
        private string lastPolledPath;
        private long lastAppliedSeq = -1;
        private bool readErrorShown;
        private bool suppressAutoPasteOnInitialRead;

        public event EventHandler<SyncLogEventArgs> LogEmitted;
        public event EventHandler<string> LastSyncUpdated;
        public Func<string, bool> ClipboardTextInterceptor;

        public SyncEngine(Control ownerControl)
        {
            uiControl = ownerControl;
            debounceTimer = new System.Windows.Forms.Timer();
            debounceTimer.Interval = 70;
            debounceTimer.Tick += OnDebounceTick;
        }

        public bool IsRunning
        {
            get { return isRunning; }
        }

        public void Start(AppConfig cfg)
        {
            Stop(true);
            config = cfg.Clone();

            if (string.IsNullOrEmpty(config.SyncFile))
            {
                EmitLog("ERROR", "同步文件路径为空，无法启动");
                return;
            }

            if (config.Mode == RunMode.Host)
            {
                StartHost();
            }
            else
            {
                StartCitrix();
            }
        }

        public void Stop(bool silent)
        {
            bool wasRunning = isRunning;
            isRunning = false;

            debounceTimer.Stop();

            if (clipboardListenerAdded)
            {
                try
                {
                    NativeMethods.RemoveClipboardFormatListener(uiControl.Handle);
                }
                catch
                {
                }
                clipboardListenerAdded = false;
            }

            if (stopEvent != null)
            {
                stopEvent.Set();
            }

            if (pollThread != null)
            {
                try
                {
                    pollThread.Join(1200);
                }
                catch
                {
                }
                pollThread = null;
            }

            if (stopEvent != null)
            {
                stopEvent.Dispose();
                stopEvent = null;
            }

            if (wasRunning && !silent)
            {
                EmitLog("INFO", "同步服务已暂停");
            }
        }

        public void HandleWindowMessage(ref Message m)
        {
            if (!isRunning || config == null || config.Mode != RunMode.Host)
            {
                return;
            }

            if (m.Msg == NativeMethods.WM_CLIPBOARDUPDATE)
            {
                debounceTimer.Stop();
                debounceTimer.Start();
            }
        }

        private void StartHost()
        {
            writeErrorShown = false;
            // 若同步文件尚不存在，先写入 24 字节初始化占位包，避免接收端命中 Citrix 30 秒 FileNotFound 负缓存
            EnsureHostPlaceholderFile();

            // 初始化指纹避免刚启动就盲目覆盖旧内容，启动后的新变化才写入
            SnapshotCurrentClipboardFingerprint();

            if (NativeMethods.AddClipboardFormatListener(uiControl.Handle))
            {
                clipboardListenerAdded = true;
            }
            else
            {
                EmitLog("ERROR", "注册 Windows 剪贴板监听失败，错误码: " + Marshal.GetLastWin32Error());
            }

            isRunning = true;
            EmitLog("INFO", "发送端已启动 | 输出: " + config.SyncFile);
        }

        private void EnsureHostPlaceholderFile()
        {
            try
            {
                if (!File.Exists(config.SyncFile))
                {
                    long nowTicks = DateTime.UtcNow.Ticks;
                    lastSeq = nowTicks > lastSeq ? nowTicks : lastSeq + 1;
                    byte[] initPacket = SyncProtocol.Encode(PayloadType.Init, lastSeq, new byte[0]);
                    WritePacketAtomically(config.SyncFile, initPacket);
                }
            }
            catch
            {
            }
        }

        private void StartCitrix()
        {
            if (!string.Equals(lastPolledPath, config.SyncFile, StringComparison.OrdinalIgnoreCase))
            {
                lastAppliedSeq = -1;
                lastPolledPath = config.SyncFile;
            }
            readErrorShown = false;
            suppressAutoPasteOnInitialRead = (lastAppliedSeq < 0);

            stopEvent = new ManualResetEventSlim(false);
            isRunning = true;

            pollThread = new Thread(CitrixPollLoop);
            pollThread.IsBackground = true;
            pollThread.Name = "CitrixSyncPollThread";
            pollThread.Start();

            EmitLog("INFO", string.Format(
                "接收端已启动 | 轮询: {0}ms | 源文件: {1}",
                config.PollMs,
                config.SyncFile));
        }

        private void OnDebounceTick(object sender, EventArgs e)
        {
            debounceTimer.Stop();
            if (!isRunning || config == null || config.Mode != RunMode.Host)
            {
                return;
            }
            CaptureAndQueueClipboard();
        }

        private void SnapshotCurrentClipboardFingerprint()
        {
            PayloadType type;
            byte[] payload;
            string summary;
            if (TryReadClipboard(out type, out payload, out summary))
            {
                lastSentType = type;
                lastSentLength = payload.Length;
                lastSentCrc = SyncProtocol.ComputeCrc32(payload, 0, payload.Length);
            }
        }

        /// <summary>
        /// 语音输入增强专用发送通道：发送 VoiceText 报文使接收端自动粘贴，并同步保留到本地剪贴板（不触发二次普通文本重发）。
        /// </summary>
        public void SendVoiceText(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            byte[] payload = Encoding.UTF8.GetBytes(text);
            if (payload.Length > SyncProtocol.MaxPayloadBytes)
            {
                EmitLog("WARN", string.Format("语音文本过大（{0}），超过 20 MB 上限，已跳过", FormatBytes(payload.Length)));
                return;
            }

            uint crc = SyncProtocol.ComputeCrc32(payload, 0, payload.Length);

            // 提前设置短期抑制指纹，避免随后写本地剪贴板触发 WM_CLIPBOARDUPDATE 覆盖发送普通 Text 包
            suppressClipboardTextLen = payload.Length;
            suppressClipboardTextCrc = crc;
            suppressClipboardUntilUtcTicks = DateTime.UtcNow.AddSeconds(2).Ticks;

            try
            {
                Clipboard.SetDataObject(text, true, 5, 40);
            }
            catch (Exception ex)
            {
                EmitLog("WARN", "语音文字写入本地剪贴板备份失败: " + ex.Message);
            }

            if (!isRunning || config == null || config.Mode != RunMode.Host)
            {
                return;
            }

            lastSentType = PayloadType.VoiceText;
            lastSentLength = payload.Length;
            lastSentCrc = crc;

            long nowTicks = DateTime.UtcNow.Ticks;
            lastSeq = nowTicks > lastSeq ? nowTicks : lastSeq + 1;

            byte[] packetBytes = SyncProtocol.Encode(PayloadType.VoiceText, lastSeq, payload);
            string summary = BuildVoiceTextSummary(text, payload.Length);

            lock (writeLock)
            {
                pendingWriteBytes = packetBytes;
                pendingWriteSummary = summary;
            }

            if (Interlocked.CompareExchange(ref writerScheduled, 1, 0) == 0)
            {
                ThreadPool.QueueUserWorkItem(FlushPendingWrite);
            }
        }

        private void CaptureAndQueueClipboard()
        {
            PayloadType type;
            byte[] payload;
            string summary;
            string skipReason;

            if (!TryReadClipboardInternal(out type, out payload, out summary, out skipReason))
            {
                if (!string.IsNullOrEmpty(skipReason))
                {
                    EmitLog("WARN", skipReason);
                }
                return;
            }

            if (payload.Length > SyncProtocol.MaxPayloadBytes)
            {
                EmitLog("WARN", string.Format("内容过大（{0}），超过 20 MB 上限，已跳过", FormatBytes(payload.Length)));
                return;
            }

            uint crc = SyncProtocol.ComputeCrc32(payload, 0, payload.Length);
            if (type == PayloadType.Text &&
                DateTime.UtcNow.Ticks <= suppressClipboardUntilUtcTicks &&
                payload.Length == suppressClipboardTextLen &&
                crc == suppressClipboardTextCrc)
            {
                suppressClipboardUntilUtcTicks = 0;
                return;
            }

            if (type == PayloadType.Text && ClipboardTextInterceptor != null)
            {
                string clipText = Encoding.UTF8.GetString(payload);
                if (ClipboardTextInterceptor(clipText))
                {
                    return;
                }
            }

            if (type == lastSentType &&
                payload.Length == lastSentLength &&
                crc == lastSentCrc &&
                File.Exists(config.SyncFile))
            {
                return;
            }

            lastSentType = type;
            lastSentLength = payload.Length;
            lastSentCrc = crc;

            long nowTicks = DateTime.UtcNow.Ticks;
            lastSeq = nowTicks > lastSeq ? nowTicks : lastSeq + 1;

            byte[] packetBytes = SyncProtocol.Encode(type, lastSeq, payload);

            lock (writeLock)
            {
                pendingWriteBytes = packetBytes;
                pendingWriteSummary = summary;
            }

            if (Interlocked.CompareExchange(ref writerScheduled, 1, 0) == 0)
            {
                ThreadPool.QueueUserWorkItem(FlushPendingWrite);
            }
        }

        private void FlushPendingWrite(object state)
        {
            try
            {
                while (true)
                {
                    byte[] dataToWrite;
                    string summary;
                    lock (writeLock)
                    {
                        dataToWrite = pendingWriteBytes;
                        summary = pendingWriteSummary;
                        pendingWriteBytes = null;
                        pendingWriteSummary = null;
                        if (dataToWrite == null)
                        {
                            Interlocked.Exchange(ref writerScheduled, 0);
                            return;
                        }
                    }

                    try
                    {
                        WritePacketAtomically(config.SyncFile, dataToWrite);
                        if (writeErrorShown)
                        {
                            EmitLog("INFO", "文件写入已恢复正常");
                            writeErrorShown = false;
                        }
                        EmitLog("INFO", "已同步 -> " + summary);
                        NotifyLastSync("最近发送：" + DateTime.Now.ToString("HH:mm:ss") + " | " + summary);
                    }
                    catch (Exception ex)
                    {
                        if (!writeErrorShown)
                        {
                            EmitLog("ERROR", "写入同步文件失败: " + ex.Message);
                            writeErrorShown = true;
                        }
                    }
                }
            }
            catch
            {
                Interlocked.Exchange(ref writerScheduled, 0);
            }
        }

        public static void WritePacketAtomically(string targetPath, byte[] bytes)
        {
            string dir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string tmpPath = targetPath + ".tmp";
            File.WriteAllBytes(tmpPath, bytes);

            Exception lastErr = null;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    if (File.Exists(targetPath))
                    {
                        File.Replace(tmpPath, targetPath, null, true);
                    }
                    else
                    {
                        File.Move(tmpPath, targetPath);
                    }
                    return;
                }
                catch (Exception ex)
                {
                    lastErr = ex;
                    Thread.Sleep(30);
                }
            }

            // 极少数情况被云桌面短暂持锁，降级直接覆盖写并清理临时文件
            try
            {
                File.Copy(tmpPath, targetPath, true);
                try { File.Delete(tmpPath); } catch { }
                return;
            }
            catch
            {
                try { File.Delete(tmpPath); } catch { }
                if (lastErr != null)
                {
                    throw lastErr;
                }
                throw;
            }
        }

        private bool TryReadClipboard(out PayloadType type, out byte[] payload, out string summary)
        {
            string ignoredReason;
            return TryReadClipboardInternal(out type, out payload, out summary, out ignoredReason);
        }

        private bool TryReadClipboardInternal(out PayloadType type, out byte[] payload, out string summary, out string skipReason)
        {
            type = PayloadType.Text;
            payload = null;
            summary = null;
            skipReason = null;

            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    // 顺序：文本 -> 图片 -> 文件路径（避免微信等软件复制图片时附带的临时文件覆盖位图格式；
                    // 资源管理器复制文件/文件夹时剪贴板不含文本或位图，会直接命中 FileDropList）
                    if (Clipboard.ContainsText(TextDataFormat.UnicodeText))
                    {
                        string text = Clipboard.GetText(TextDataFormat.UnicodeText);
                        if (!string.IsNullOrEmpty(text))
                        {
                            type = PayloadType.Text;
                            payload = Encoding.UTF8.GetBytes(text);
                            summary = BuildTextSummary(text, payload.Length);
                            return true;
                        }
                    }

                    if (Clipboard.ContainsImage())
                    {
                        byte[] pngBytes = ExtractClipboardPng(out summary);
                        if (pngBytes != null && pngBytes.Length > 0)
                        {
                            type = PayloadType.ImagePng;
                            payload = pngBytes;
                            return true;
                        }
                    }

                    if (Clipboard.ContainsFileDropList())
                    {
                        StringCollection files = Clipboard.GetFileDropList();
                        if (files != null && files.Count > 0)
                        {
                            string selfShortcut = Path.Combine(AppConfig.GetLocalLowAppDir(), StartupHelper.ShortcutFileName);
                            List<string> mappedPaths = new List<string>();
                            for (int i = 0; i < files.Count; i++)
                            {
                                string rawPath = files[i];
                                if (string.IsNullOrEmpty(rawPath))
                                {
                                    continue;
                                }
                                if (string.Equals(rawPath, selfShortcut, StringComparison.OrdinalIgnoreCase))
                                {
                                    continue;
                                }
                                // 仅同步本地盘符文件（X:\...），排除 UNC 网络路径
                                if (rawPath.Length >= 3 && rawPath[1] == ':' && (rawPath[2] == '\\' || rawPath[2] == '/'))
                                {
                                    string clientPath = AppConfig.ToCitrixClientPath(rawPath);
                                    if (!string.IsNullOrEmpty(clientPath))
                                    {
                                        mappedPaths.Add(clientPath);
                                    }
                                }
                            }

                            if (mappedPaths.Count > 0)
                            {
                                type = PayloadType.FileDropList;
                                payload = Encoding.UTF8.GetBytes(string.Join("\n", mappedPaths.ToArray()));
                                summary = BuildFileListSummary(mappedPaths);
                                return true;
                            }

                            // 若仅为本程序自启引导复制的快捷方式，静默忽略不刷警告
                            if (!(files.Count == 1 && string.Equals(files[0], selfShortcut, StringComparison.OrdinalIgnoreCase)))
                            {
                                skipReason = "复制的文件不在本地磁盘（不支持同步网络路径），已跳过";
                            }
                            return false;
                        }
                    }

                    return false;
                }
                catch (ExternalException)
                {
                    Thread.Sleep(35);
                }
                catch (Exception ex)
                {
                    EmitLog("WARN", "读取剪贴板失败: " + ex.Message);
                    return false;
                }
            }

            return false;
        }

        private static byte[] ExtractClipboardPng(out string summary)
        {
            summary = null;
            // 优先直接拿原始 PNG 流以保留透明通道，拿不到再从 Image 编码为 PNG
            if (Clipboard.ContainsData("PNG"))
            {
                object rawObj = Clipboard.GetData("PNG");
                MemoryStream pngStream = rawObj as MemoryStream;
                if (pngStream != null && pngStream.Length > 0)
                {
                    byte[] rawBytes = pngStream.ToArray();
                    using (MemoryStream checkMs = new MemoryStream(rawBytes))
                    using (Image img = Image.FromStream(checkMs))
                    {
                        summary = string.Format("图片 {0}x{1} ({2})", img.Width, img.Height, FormatBytes(rawBytes.Length));
                    }
                    return rawBytes;
                }
            }

            using (Image img = Clipboard.GetImage())
            {
                if (img == null)
                {
                    return null;
                }
                using (MemoryStream ms = new MemoryStream())
                {
                    img.Save(ms, ImageFormat.Png);
                    byte[] bytes = ms.ToArray();
                    summary = string.Format("图片 {0}x{1} ({2})", img.Width, img.Height, FormatBytes(bytes.Length));
                    return bytes;
                }
            }
        }

        private void CitrixPollLoop()
        {
            while (stopEvent != null && !stopEvent.IsSet)
            {
                try
                {
                    PollOnce();
                }
                catch (Exception ex)
                {
                    if (!readErrorShown)
                    {
                        EmitLog("ERROR", "轮询异常: " + ex.Message);
                        readErrorShown = true;
                    }
                }

                if (stopEvent != null)
                {
                    stopEvent.Wait(config.PollMs);
                }
            }
        }

        private void PollOnce()
        {
            // 直接用 CreateFile (FileStream.Open) 穿透 Citrix/SMB 的 FileInfo 30 秒负缓存和属性缓存；
            // 未变化时仅读取 24 字节头部，避免大图片重复传输。
            SyncPacket packet = null;
            bool notFound = false;
            bool unchanged = false;
            string lastErr = null;

            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    using (FileStream fs = new FileStream(config.SyncFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        byte[] header = new byte[SyncProtocol.HeaderSize];
                        int headerRead = ReadExact(fs, header, 0, SyncProtocol.HeaderSize);
                        if (headerRead < SyncProtocol.HeaderSize)
                        {
                            lastErr = "文件头不完整（可能正在写入中）";
                        }
                        else
                        {
                            PayloadType type;
                            long seq;
                            int payloadLen;
                            uint expectedCrc;
                            if (!SyncProtocol.TryParseHeader(header, headerRead, out type, out seq, out payloadLen, out expectedCrc, out lastErr))
                            {
                                // 头部校验失败则短重试
                            }
                            else if (seq == lastAppliedSeq)
                            {
                                unchanged = true;
                                break;
                            }
                            else
                            {
                                byte[] payload = new byte[payloadLen];
                                int bodyRead = payloadLen > 0 ? ReadExact(fs, payload, 0, payloadLen) : 0;
                                if (bodyRead != payloadLen)
                                {
                                    lastErr = "文件内容不完整（可能正在写入中）";
                                }
                                else
                                {
                                    uint actualCrc = SyncProtocol.ComputeCrc32(payload, 0, payloadLen);
                                    if (actualCrc != expectedCrc)
                                    {
                                        lastErr = "数据 CRC32 校验失败";
                                    }
                                    else
                                    {
                                        packet = new SyncPacket();
                                        packet.Type = type;
                                        packet.Seq = seq;
                                        packet.Crc32 = expectedCrc;
                                        packet.Payload = payload;
                                        break;
                                    }
                                }
                            }
                        }
                    }
                }
                catch (FileNotFoundException)
                {
                    notFound = true;
                    break;
                }
                catch (DirectoryNotFoundException)
                {
                    notFound = true;
                    break;
                }
                catch (IOException ioEx)
                {
                    lastErr = ioEx.Message;
                }
                catch (UnauthorizedAccessException authEx)
                {
                    lastErr = authEx.Message;
                }

                Thread.Sleep(35);
            }

            if (notFound)
            {
                suppressAutoPasteOnInitialRead = false;
                if (!readErrorShown)
                {
                    EmitLog("WARN", "等待同步文件出现: " + config.SyncFile);
                    readErrorShown = true;
                }
                return;
            }

            if (unchanged)
            {
                suppressAutoPasteOnInitialRead = false;
                if (readErrorShown)
                {
                    EmitLog("INFO", "已恢复读取同步文件");
                    readErrorShown = false;
                }
                return;
            }

            if (packet == null)
            {
                if (!readErrorShown)
                {
                    EmitLog("WARN", "读取同步文件失败，将继续重试: " + (lastErr ?? "未知错误"));
                    readErrorShown = true;
                }
                return;
            }

            if (readErrorShown)
            {
                EmitLog("INFO", "已连接到同步文件");
                readErrorShown = false;
            }

            bool isInitialRead = suppressAutoPasteOnInitialRead;
            suppressAutoPasteOnInitialRead = false;

            if (packet.Type == PayloadType.Init)
            {
                lastAppliedSeq = packet.Seq;
                return;
            }

            ApplyPacketToClipboard(packet, isInitialRead);
        }

        private static int ReadExact(FileStream fs, byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int read = fs.Read(buffer, offset + total, count - total);
                if (read <= 0)
                {
                    break;
                }
                total += read;
            }
            return total;
        }

        public static byte[] ReadAllBytesShared(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (fs.Length > SyncProtocol.HeaderSize + SyncProtocol.MaxPayloadBytes)
                {
                    throw new IOException("同步文件体积超出允许上限");
                }
                int count = (int)fs.Length;
                byte[] buffer = new byte[count];
                int offset = 0;
                while (offset < count)
                {
                    int read = fs.Read(buffer, offset, count - offset);
                    if (read <= 0)
                    {
                        break;
                    }
                    offset += read;
                }
                if (offset != count)
                {
                    Array.Resize(ref buffer, offset);
                }
                return buffer;
            }
        }

        private void ApplyPacketToClipboard(SyncPacket packet, bool isInitialRead)
        {
            if (uiControl.IsDisposed || !uiControl.IsHandleCreated)
            {
                return;
            }

            List<string> validFilePaths = null;
            if (packet.Type == PayloadType.FileDropList)
            {
                // 在后台线程过滤已映射盘根，避免阻塞 UI 或向剪贴板写入云桌面无法访问的盘符
                string rawList = Encoding.UTF8.GetString(packet.Payload);
                string[] lines = rawList.Split(new char[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                Dictionary<string, bool> driveRootAvailable = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                validFilePaths = new List<string>();
                string firstBlockedDrive = null;

                for (int i = 0; i < lines.Length; i++)
                {
                    string path = lines[i].Trim();
                    if (path.Length == 0)
                    {
                        continue;
                    }
                    string driveRoot = TryExtractCitrixDriveRoot(path);
                    if (!string.IsNullOrEmpty(driveRoot))
                    {
                        bool exists;
                        if (!driveRootAvailable.TryGetValue(driveRoot, out exists))
                        {
                            try
                            {
                                exists = Directory.Exists(driveRoot);
                            }
                            catch
                            {
                                exists = false;
                            }
                            driveRootAvailable[driveRoot] = exists;
                        }
                        if (!exists)
                        {
                            if (firstBlockedDrive == null)
                            {
                                firstBlockedDrive = driveRoot;
                            }
                            continue;
                        }
                    }
                    validFilePaths.Add(path);
                }

                if (validFilePaths.Count == 0)
                {
                    lastAppliedSeq = packet.Seq;
                    EmitLog("WARN", "已跳过文件同步：云桌面未映射对应磁盘（" + (firstBlockedDrive ?? "未知路径") + "），仅支持已映射的本地盘（如 C 盘）");
                    return;
                }
            }

            Exception applyErr = null;
            string summary = null;

            uiControl.Invoke((MethodInvoker)delegate
            {
                try
                {
                    if (packet.Type == PayloadType.Text || packet.Type == PayloadType.VoiceText)
                    {
                        string text = Encoding.UTF8.GetString(packet.Payload);
                        Clipboard.SetDataObject(text, true, 5, 40);
                        summary = packet.Type == PayloadType.VoiceText
                            ? BuildVoiceTextSummary(text, packet.Payload.Length)
                            : BuildTextSummary(text, packet.Payload.Length);
                    }
                    else if (packet.Type == PayloadType.ImagePng)
                    {
                        using (MemoryStream readMs = new MemoryStream(packet.Payload))
                        using (Image srcImg = Image.FromStream(readMs))
                        using (Bitmap bmp = new Bitmap(srcImg))
                        {
                            DataObject data = new DataObject();
                            data.SetImage(bmp);
                            data.SetData("PNG", false, new MemoryStream(packet.Payload, false));
                            Clipboard.SetDataObject(data, true, 5, 40);
                            summary = string.Format("图片 {0}x{1} ({2})", bmp.Width, bmp.Height, FormatBytes(packet.Payload.Length));
                        }
                    }
                    else if (packet.Type == PayloadType.FileDropList && validFilePaths != null)
                    {
                        StringCollection dropList = new StringCollection();
                        for (int i = 0; i < validFilePaths.Count; i++)
                        {
                            dropList.Add(validFilePaths[i]);
                        }
                        DataObject data = new DataObject();
                        data.SetFileDropList(dropList);
                        // 显式标记为 DROPEFFECT_COPY(1)，确保粘贴始终为安全复制而非剪切移动
                        data.SetData("Preferred DropEffect", new MemoryStream(new byte[] { 1, 0, 0, 0 }));
                        Clipboard.SetDataObject(data, true, 5, 40);
                        summary = BuildFileListSummary(validFilePaths);
                    }
                }
                catch (Exception ex)
                {
                    applyErr = ex;
                }
            });

            if (applyErr != null)
            {
                EmitLog("ERROR", "写入剪贴板失败: " + applyErr.Message);
                return;
            }

            lastAppliedSeq = packet.Seq;

            if (packet.Type == PayloadType.VoiceText)
            {
                if (isInitialRead)
                {
                    EmitLog("INFO", "已同步到剪贴板 <- " + summary + "（启动时已有记录，跳过自动粘贴）");
                }
                else if (NativeMethods.IsCurrentProcessForeground())
                {
                    EmitLog("INFO", "已同步到剪贴板 <- " + summary + "（当前聚焦本程序窗口，跳过自动粘贴）");
                }
                else
                {
                    // 稍等剪贴板句柄释放后再模拟 Ctrl+V，确保目标输入框能顺利读取剪贴板
                    Thread.Sleep(35);
                    if (NativeMethods.SimulateCtrlV())
                    {
                        EmitLog("INFO", "已同步并自动粘贴 <- " + summary);
                    }
                    else
                    {
                        EmitLog("WARN", "已同步到剪贴板 <- " + summary + "（自动粘贴失败，请手动按 Ctrl+V）");
                    }
                }
            }
            else
            {
                EmitLog("INFO", "已同步到剪贴板 <- " + summary);
            }

            NotifyLastSync("最近接收：" + DateTime.Now.ToString("HH:mm:ss") + " | " + summary);
        }

        private static string TryExtractCitrixDriveRoot(string path)
        {
            const string prefix = @"\\Client\";
            if (string.IsNullOrEmpty(path) || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            // 形如 \\Client\C$\... -> 返回 \\Client\C$\
            if (path.Length >= prefix.Length + 2 && path[prefix.Length + 1] == '$')
            {
                return path.Substring(0, prefix.Length + 2) + "\\";
            }
            return null;
        }

        private static string BuildFileListSummary(List<string> paths)
        {
            if (paths == null || paths.Count == 0)
            {
                return "文件 (0 项)";
            }
            string first = paths[0].TrimEnd('\\', '/');
            int slash = first.LastIndexOfAny(new char[] { '\\', '/' });
            string firstName = slash >= 0 && slash + 1 < first.Length ? first.Substring(slash + 1) : first;
            if (firstName.Length > 45)
            {
                firstName = firstName.Substring(0, 45) + "...";
            }
            if (paths.Count == 1)
            {
                return "文件: " + firstName;
            }
            return string.Format("文件 ({0} 项): {1} 等", paths.Count, firstName);
        }

        private static string BuildTextSummary(string text, int byteCount)
        {
            string singleLine = text.Replace("\r", "").Replace("\n", "\\n");
            if (singleLine.Length > 55)
            {
                singleLine = singleLine.Substring(0, 55) + "...";
            }
            return string.Format("文本 ({0}): {1}", FormatBytes(byteCount), singleLine);
        }

        private static string BuildVoiceTextSummary(string text, int byteCount)
        {
            string singleLine = text.Replace("\r", "").Replace("\n", "\\n");
            if (singleLine.Length > 55)
            {
                singleLine = singleLine.Substring(0, 55) + "...";
            }
            return string.Format("语音文本 ({0}): {1}", FormatBytes(byteCount), singleLine);
        }

        public static string FormatBytes(int bytes)
        {
            if (bytes < 1024)
            {
                return bytes + " B";
            }
            if (bytes < 1024 * 1024)
            {
                return string.Format("{0:0.0} KB", bytes / 1024.0);
            }
            return string.Format("{0:0.00} MB", bytes / (1024.0 * 1024.0));
        }

        private void EmitLog(string level, string message)
        {
            EventHandler<SyncLogEventArgs> handler = LogEmitted;
            if (handler != null)
            {
                handler(this, new SyncLogEventArgs(level, message));
            }
        }

        private void NotifyLastSync(string text)
        {
            EventHandler<string> handler = LastSyncUpdated;
            if (handler != null)
            {
                handler(this, text);
            }
        }

        public void Dispose()
        {
            Stop(true);
            debounceTimer.Dispose();
        }
    }
}
