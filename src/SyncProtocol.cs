using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace CitrixSyncClipboard
{
    public enum RunMode
    {
        Host = 0,
        Citrix = 1
    }

    public enum PayloadType : byte
    {
        Init = 0,
        Text = 1,
        ImagePng = 2,
        FileDropList = 3,
        VoiceText = 4
    }

    public sealed class SyncPacket
    {
        public PayloadType Type;
        public long Seq;
        public uint Crc32;
        public byte[] Payload;
    }

    public sealed class AppConfig
    {
        public RunMode Mode;
        public string SyncFile;
        public bool Enabled;
        public int PollMs;
        public bool AutoStartInitialized;
        public bool EnableLeftAltVoicePad;

        public AppConfig()
            : this(true)
        {
        }

        private AppConfig(bool detectDefaults)
        {
            Enabled = true;
            PollMs = 200;
            AutoStartInitialized = false;
            EnableLeftAltVoicePad = true;
            if (detectDefaults)
            {
                Mode = DetectDefaultMode();
                SyncFile = GetDefaultSyncFile(Mode);
            }
            else
            {
                Mode = RunMode.Host;
                SyncFile = string.Empty;
            }
        }

        public AppConfig Clone()
        {
            AppConfig copy = new AppConfig(false);
            copy.Mode = Mode;
            copy.SyncFile = SyncFile;
            copy.Enabled = Enabled;
            copy.PollMs = PollMs;
            copy.AutoStartInitialized = AutoStartInitialized;
            copy.EnableLeftAltVoicePad = EnableLeftAltVoicePad;
            return copy;
        }

        private static readonly Guid FolderIdLocalAppDataLow = new Guid("A520A1A4-1780-4FF6-BD18-167343C5AF16");

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderPath(
            [MarshalAs(UnmanagedType.LPStruct)] Guid rfid,
            uint dwFlags,
            IntPtr hToken,
            out IntPtr ppszPath);

        public static string GetLocalLowAppDir()
        {
            string localLow = null;
            IntPtr ptr = IntPtr.Zero;
            try
            {
                if (SHGetKnownFolderPath(FolderIdLocalAppDataLow, 0, IntPtr.Zero, out ptr) == 0 && ptr != IntPtr.Zero)
                {
                    localLow = Marshal.PtrToStringUni(ptr);
                }
            }
            catch
            {
            }
            finally
            {
                if (ptr != IntPtr.Zero)
                {
                    Marshal.FreeCoTaskMem(ptr);
                }
            }

            if (string.IsNullOrEmpty(localLow))
            {
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                localLow = Path.Combine(profile, @"AppData\LocalLow");
            }

            return Path.Combine(localLow, "citrix-sync-clipboard");
        }

        public static string GetConfigPath()
        {
            return Path.Combine(GetLocalLowAppDir(), "config.ini");
        }

        public static bool IsCitrixSessionEnvironment()
        {
            try
            {
                // 纯本地零网络开销检测：仅在 Citrix VDA 环境下才存在 PICAClientNetwork / VDA 注册表项
                using (RegistryKey orderKey = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Control\NetworkProvider\Order", false))
                {
                    if (orderKey != null)
                    {
                        object providerOrder = orderKey.GetValue("ProviderOrder");
                        if (providerOrder != null &&
                            providerOrder.ToString().IndexOf("PICA", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            return true;
                        }
                    }
                }

                using (RegistryKey vdaKey = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Citrix\VirtualDesktopAgent", false))
                {
                    if (vdaKey != null)
                    {
                        return true;
                    }
                }

                string sessionName = Environment.GetEnvironmentVariable("SESSIONNAME");
                if (!string.IsNullOrEmpty(sessionName) &&
                    sessionName.IndexOf("ICA", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            catch
            {
            }
            return false;
        }

        public static RunMode DetectDefaultMode()
        {
            // 先做 0ms 本地注册表判断，避免宿主机探测 \\Client\C$ 触发长达 10 秒的 SMB DNS 超时
            if (!IsCitrixSessionEnvironment())
            {
                return RunMode.Host;
            }

            try
            {
                if (Directory.Exists(@"\\Client\C$"))
                {
                    return RunMode.Citrix;
                }
            }
            catch
            {
            }
            return RunMode.Citrix;
        }

        public static string GetDefaultSyncFile(RunMode mode)
        {
            if (mode == RunMode.Host)
            {
                return Path.Combine(GetLocalLowAppDir(), "clipboard.cscb");
            }

            // 接收端：自动扫描宿主机 \\Client\C$\Users\*\AppData\LocalLow\citrix-sync-clipboard\clipboard.cscb
            if (IsCitrixSessionEnvironment())
            {
                try
                {
                    string usersRoot = @"\\Client\C$\Users";
                    if (Directory.Exists(usersRoot))
                    {
                        string[] userDirs = Directory.GetDirectories(usersRoot);
                        string bestFileMatch = null;
                        DateTime bestFileTime = DateTime.MinValue;
                        string dirMatch = null;
                        string sameUserMatch = null;
                        string singleUserCandidate = null;
                        int realUserCount = 0;

                        for (int i = 0; i < userDirs.Length; i++)
                        {
                            string dirName = Path.GetFileName(userDirs[i]);
                            if (string.IsNullOrEmpty(dirName) ||
                                string.Equals(dirName, "Public", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(dirName, "Default", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(dirName, "Default User", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(dirName, "All Users", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(dirName, "defaultuser0", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            string localLowDir = Path.Combine(userDirs[i], @"AppData\LocalLow");
                            if (!Directory.Exists(localLowDir))
                            {
                                continue;
                            }

                            realUserCount++;
                            string syncDir = Path.Combine(localLowDir, "citrix-sync-clipboard");
                            string candidateFile = Path.Combine(syncDir, "clipboard.cscb");

                            if (File.Exists(candidateFile))
                            {
                                DateTime mtime = File.GetLastWriteTimeUtc(candidateFile);
                                if (bestFileMatch == null || mtime > bestFileTime)
                                {
                                    bestFileMatch = candidateFile;
                                    bestFileTime = mtime;
                                }
                            }
                            else if (dirMatch == null && Directory.Exists(syncDir))
                            {
                                dirMatch = candidateFile;
                            }

                            if (string.Equals(dirName, Environment.UserName, StringComparison.OrdinalIgnoreCase))
                            {
                                sameUserMatch = candidateFile;
                            }
                            if (singleUserCandidate == null)
                            {
                                singleUserCandidate = candidateFile;
                            }
                        }

                        if (bestFileMatch != null) return bestFileMatch;
                        if (dirMatch != null) return dirMatch;
                        if (sameUserMatch != null) return sameUserMatch;
                        if (realUserCount == 1 && singleUserCandidate != null) return singleUserCandidate;
                    }
                }
                catch
                {
                }
            }

            return string.Format(
                @"\\Client\C$\Users\{0}\AppData\LocalLow\citrix-sync-clipboard\clipboard.cscb",
                Environment.UserName);
        }

        public static string ToCitrixClientPath(string hostLocalPath)
        {
            if (string.IsNullOrEmpty(hostLocalPath) || hostLocalPath.Length < 3)
            {
                return string.Empty;
            }
            if (hostLocalPath[1] == ':' && (hostLocalPath[2] == '\\' || hostLocalPath[2] == '/'))
            {
                char drive = char.ToUpperInvariant(hostLocalPath[0]);
                string rest = hostLocalPath.Substring(3).Replace('/', '\\');
                return string.Format(@"\\Client\{0}$\{1}", drive, rest);
            }
            return hostLocalPath;
        }

        public static AppConfig Load()
        {
            string path = GetConfigPath();
            if (!File.Exists(path))
            {
                return new AppConfig(true);
            }

            AppConfig cfg = new AppConfig(false);
            bool modeLoaded = false;

            bool needRepair = false;
            try
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";"))
                    {
                        continue;
                    }

                    int eq = line.IndexOf('=');
                    if (eq <= 0)
                    {
                        continue;
                    }

                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();

                    if (string.Equals(key, "Mode", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.Equals(val, "Citrix", StringComparison.OrdinalIgnoreCase))
                        {
                            cfg.Mode = RunMode.Citrix;
                            modeLoaded = true;
                        }
                        else if (string.Equals(val, "Host", StringComparison.OrdinalIgnoreCase))
                        {
                            cfg.Mode = RunMode.Host;
                            modeLoaded = true;
                        }
                    }
                    else if (string.Equals(key, "SyncFile", StringComparison.OrdinalIgnoreCase))
                    {
                        if (val.Length > 0)
                        {
                            cfg.SyncFile = val;
                        }
                    }
                    else if (string.Equals(key, "Enabled", StringComparison.OrdinalIgnoreCase))
                    {
                        cfg.Enabled = ParseBool(val, true);
                    }
                    else if (string.Equals(key, "PollMs", StringComparison.OrdinalIgnoreCase))
                    {
                        int parsed;
                        if (int.TryParse(val, out parsed))
                        {
                            cfg.PollMs = ClampPollMs(parsed);
                        }
                    }
                    else if (string.Equals(key, "AutoStartInitialized", StringComparison.OrdinalIgnoreCase))
                    {
                        cfg.AutoStartInitialized = ParseBool(val, false);
                    }
                    else if (string.Equals(key, "EnableLeftAltVoicePad", StringComparison.OrdinalIgnoreCase))
                    {
                        cfg.EnableLeftAltVoicePad = ParseBool(val, true);
                    }
                }
            }
            catch
            {
                needRepair = true;
            }

            if (!modeLoaded)
            {
                cfg.Mode = DetectDefaultMode();
                needRepair = true;
            }
            if (string.IsNullOrEmpty(cfg.SyncFile))
            {
                cfg.SyncFile = GetDefaultSyncFile(cfg.Mode);
                needRepair = true;
            }
            cfg.PollMs = ClampPollMs(cfg.PollMs);
            if (needRepair)
            {
                try { cfg.Save(); } catch { }
            }
            return cfg;
        }

        public bool EnsureSaved()
        {
            if (File.Exists(GetConfigPath()))
            {
                return false;
            }
            Save();
            return true;
        }

        public void Save()
        {
            string path = GetConfigPath();
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            List<string> lines = new List<string>();
            lines.Add("# citrix-sync-clipboard configuration");
            lines.Add("Mode=" + (Mode == RunMode.Citrix ? "Citrix" : "Host"));
            lines.Add("SyncFile=" + (SyncFile ?? string.Empty).Trim());
            lines.Add("Enabled=" + (Enabled ? "1" : "0"));
            lines.Add("PollMs=" + ClampPollMs(PollMs).ToString());
            lines.Add("AutoStartInitialized=" + (AutoStartInitialized ? "1" : "0"));
            lines.Add("EnableLeftAltVoicePad=" + (EnableLeftAltVoicePad ? "1" : "0"));

            string tmpPath = path + ".tmp";
            File.WriteAllLines(tmpPath, lines.ToArray(), Encoding.UTF8);
            try
            {
                if (File.Exists(path))
                {
                    File.Replace(tmpPath, path, null, true);
                }
                else
                {
                    File.Move(tmpPath, path);
                }
            }
            catch
            {
                File.WriteAllLines(path, lines.ToArray(), Encoding.UTF8);
                try { File.Delete(tmpPath); } catch { }
            }
        }

        public static int ClampPollMs(int value)
        {
            if (value < 50) return 50;
            if (value > 5000) return 5000;
            return value;
        }

        private static bool ParseBool(string val, bool fallback)
        {
            if (val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (val == "0" || string.Equals(val, "false", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return fallback;
        }
    }

    public static class StartupHelper
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "CitrixSyncClipboard";
        public const string ShortcutFileName = "剪贴板传入云桌面.lnk";

        public static string GetStartupFolderPath()
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        }

        public static bool IsRegistryEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null)
                    {
                        return false;
                    }
                    object val = key.GetValue(ValueName);
                    return val != null && !string.IsNullOrEmpty(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool HasStartupFolderShortcut()
        {
            try
            {
                string dir = GetStartupFolderPath();
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                {
                    return false;
                }
                if (File.Exists(Path.Combine(dir, ShortcutFileName)))
                {
                    return true;
                }
                string[] files = Directory.GetFiles(dir, "*.lnk");
                for (int i = 0; i < files.Length; i++)
                {
                    string name = Path.GetFileName(files[i]);
                    if (name.IndexOf("剪贴板传入云桌面", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("citrix-clipboard-push", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("CitrixSyncClipboard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("Citrix 剪贴板同步", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        public static bool IsEnabled()
        {
            return IsRegistryEnabled() || HasStartupFolderShortcut();
        }

        public static void SetEnabled(bool enabled, string exePath)
        {
            if (enabled)
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (key == null)
                    {
                        throw new IOException("无法打开当前用户的开机启动注册表项");
                    }
                    string cmd = string.Format("\"{0}\" --hidden", exePath);
                    key.SetValue(ValueName, cmd, RegistryValueKind.String);
                }
                return;
            }

            if (IsRegistryEnabled())
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (key != null && key.GetValue(ValueName) != null)
                    {
                        key.DeleteValue(ValueName, false);
                    }
                }
            }

            if (HasStartupFolderShortcut())
            {
                string dir = GetStartupFolderPath();
                string[] files = Directory.GetFiles(dir, "*.lnk");
                for (int i = 0; i < files.Length; i++)
                {
                    string name = Path.GetFileName(files[i]);
                    if (string.Equals(name, ShortcutFileName, StringComparison.OrdinalIgnoreCase) ||
                        name.IndexOf("剪贴板传入云桌面", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("citrix-clipboard-push", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("CitrixSyncClipboard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("Citrix 剪贴板同步", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        File.Delete(files[i]);
                    }
                }
            }
        }

        /// <summary>
        /// 在当前程序有写入权限的数据目录中生成配置好最小化启动的快捷方式文件，供用户复制粘贴到系统启动目录。
        /// </summary>
        public static string PrepareLocalShortcut(string exePath)
        {
            string dataDir = AppConfig.GetLocalLowAppDir();
            Directory.CreateDirectory(dataDir);
            string lnkPath = Path.Combine(dataDir, ShortcutFileName);

            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
            {
                throw new InvalidOperationException("当前系统缺少快捷方式组件");
            }

            object shell = Activator.CreateInstance(shellType);
            object shortcut = null;
            try
            {
                shortcut = shellType.InvokeMember(
                    "CreateShortcut",
                    System.Reflection.BindingFlags.InvokeMethod,
                    null,
                    shell,
                    new object[] { lnkPath });

                Type scType = shortcut.GetType();
                scType.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { exePath });
                scType.InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { "--hidden" });
                string workDir = Path.GetDirectoryName(exePath);
                if (!string.IsNullOrEmpty(workDir))
                {
                    scType.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { workDir });
                }
                scType.InvokeMember("WindowStyle", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { 7 });
                scType.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { "剪贴板传入云桌面" });
                scType.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, shortcut, new object[] { exePath + ",0" });
                scType.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, shortcut, null);
            }
            finally
            {
                if (shortcut != null && Marshal.IsComObject(shortcut))
                {
                    Marshal.ReleaseComObject(shortcut);
                }
                if (shell != null && Marshal.IsComObject(shell))
                {
                    Marshal.ReleaseComObject(shell);
                }
            }

            return lnkPath;
        }
    }

    public static class SyncProtocol
    {
        public const int HeaderSize = 24;
        public const int MaxPayloadBytes = 20 * 1024 * 1024; // 20 MB 安全上限
        private static readonly byte[] Magic = new byte[] { 0x43, 0x53, 0x43, 0x42 }; // "CSCB"
        private const byte CurrentVersion = 1;
        private static readonly uint[] CrcTable = BuildCrcTable();

        private static uint[] BuildCrcTable()
        {
            uint[] table = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int bit = 0; bit < 8; bit++)
                {
                    if ((c & 1) != 0)
                    {
                        c = 0xEDB88320u ^ (c >> 1);
                    }
                    else
                    {
                        c >>= 1;
                    }
                }
                table[i] = c;
            }
            return table;
        }

        public static uint ComputeCrc32(byte[] data, int offset, int count)
        {
            uint crc = 0xFFFFFFFFu;
            int end = offset + count;
            for (int i = offset; i < end; i++)
            {
                crc = CrcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            }
            return crc ^ 0xFFFFFFFFu;
        }

        public static byte[] Encode(PayloadType type, long seq, byte[] payload)
        {
            if (payload == null)
            {
                payload = new byte[0];
            }
            if (payload.Length > MaxPayloadBytes)
            {
                throw new InvalidOperationException("同步内容超过 20 MB 上限");
            }

            uint crc = ComputeCrc32(payload, 0, payload.Length);
            byte[] buffer = new byte[HeaderSize + payload.Length];

            Buffer.BlockCopy(Magic, 0, buffer, 0, 4);
            buffer[4] = CurrentVersion;
            buffer[5] = (byte)type;
            buffer[6] = 0;
            buffer[7] = 0;

            WriteInt64LE(buffer, 8, seq);
            WriteInt32LE(buffer, 16, payload.Length);
            WriteUInt32LE(buffer, 20, crc);

            if (payload.Length > 0)
            {
                Buffer.BlockCopy(payload, 0, buffer, HeaderSize, payload.Length);
            }

            return buffer;
        }

        public static bool TryParseHeader(
            byte[] header,
            int length,
            out PayloadType type,
            out long seq,
            out int payloadLen,
            out uint expectedCrc,
            out string error)
        {
            type = PayloadType.Init;
            seq = 0;
            payloadLen = 0;
            expectedCrc = 0;
            error = null;

            if (header == null || length < HeaderSize)
            {
                error = "文件头不完整";
                return false;
            }

            if (header[0] != Magic[0] || header[1] != Magic[1] || header[2] != Magic[2] || header[3] != Magic[3])
            {
                error = "非有效的同步文件格式";
                return false;
            }

            byte version = header[4];
            if (version != CurrentVersion)
            {
                error = "不支持的协议版本: " + version;
                return false;
            }

            byte typeByte = header[5];
            if (typeByte != (byte)PayloadType.Init &&
                typeByte != (byte)PayloadType.Text &&
                typeByte != (byte)PayloadType.ImagePng &&
                typeByte != (byte)PayloadType.FileDropList &&
                typeByte != (byte)PayloadType.VoiceText)
            {
                error = "未知的数据类型: " + typeByte;
                return false;
            }

            type = (PayloadType)typeByte;
            seq = ReadInt64LE(header, 8);
            payloadLen = ReadInt32LE(header, 16);
            expectedCrc = ReadUInt32LE(header, 20);

            if (payloadLen < 0 || payloadLen > MaxPayloadBytes)
            {
                error = "报文长度超出范围";
                return false;
            }
            return true;
        }

        public static bool TryDecode(byte[] raw, out SyncPacket packet, out string error)
        {
            packet = null;
            PayloadType type;
            long seq;
            int payloadLen;
            uint expectedCrc;

            if (!TryParseHeader(raw, raw == null ? 0 : raw.Length, out type, out seq, out payloadLen, out expectedCrc, out error))
            {
                return false;
            }

            if (raw.Length != HeaderSize + payloadLen)
            {
                error = "文件长度与报文头不匹配（可能正在写入中）";
                return false;
            }

            uint actualCrc = ComputeCrc32(raw, HeaderSize, payloadLen);
            if (actualCrc != expectedCrc)
            {
                error = "数据 CRC32 校验失败";
                return false;
            }

            byte[] payload = new byte[payloadLen];
            if (payloadLen > 0)
            {
                Buffer.BlockCopy(raw, HeaderSize, payload, 0, payloadLen);
            }

            packet = new SyncPacket();
            packet.Type = type;
            packet.Seq = seq;
            packet.Crc32 = expectedCrc;
            packet.Payload = payload;
            return true;
        }

        private static void WriteInt32LE(byte[] buf, int offset, int value)
        {
            buf[offset] = (byte)(value & 0xFF);
            buf[offset + 1] = (byte)((value >> 8) & 0xFF);
            buf[offset + 2] = (byte)((value >> 16) & 0xFF);
            buf[offset + 3] = (byte)((value >> 24) & 0xFF);
        }

        private static void WriteUInt32LE(byte[] buf, int offset, uint value)
        {
            buf[offset] = (byte)(value & 0xFF);
            buf[offset + 1] = (byte)((value >> 8) & 0xFF);
            buf[offset + 2] = (byte)((value >> 16) & 0xFF);
            buf[offset + 3] = (byte)((value >> 24) & 0xFF);
        }

        private static void WriteInt64LE(byte[] buf, int offset, long value)
        {
            for (int i = 0; i < 8; i++)
            {
                buf[offset + i] = (byte)((value >> (i * 8)) & 0xFF);
            }
        }

        private static int ReadInt32LE(byte[] buf, int offset)
        {
            return buf[offset]
                | (buf[offset + 1] << 8)
                | (buf[offset + 2] << 16)
                | (buf[offset + 3] << 24);
        }

        private static uint ReadUInt32LE(byte[] buf, int offset)
        {
            return (uint)buf[offset]
                | ((uint)buf[offset + 1] << 8)
                | ((uint)buf[offset + 2] << 16)
                | ((uint)buf[offset + 3] << 24);
        }

        private static long ReadInt64LE(byte[] buf, int offset)
        {
            long val = 0;
            for (int i = 0; i < 8; i++)
            {
                val |= ((long)buf[offset + i]) << (i * 8);
            }
            return val;
        }
    }
}
