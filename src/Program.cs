using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("剪贴板传入云桌面")]
[assembly: AssemblyDescription("本地电脑向 Citrix 云桌面单向传入剪贴板工具")]
[assembly: AssemblyProduct("剪贴板传入云桌面")]
[assembly: AssemblyVersion(CitrixSyncClipboard.UpdateChecker.CurrentVersion + ".0")]
[assembly: AssemblyFileVersion(CitrixSyncClipboard.UpdateChecker.CurrentVersion + ".0")]
[assembly: AssemblyInformationalVersion(CitrixSyncClipboard.UpdateChecker.CurrentVersion)]

namespace CitrixSyncClipboard
{
    public static class Program
    {
        private const string MutexName = @"Local\CitrixSyncClipboard_SingleInstance_v2";
        private const string WakeEventName = @"Local\CitrixSyncClipboard_WakeEvent_v2";

        [STAThread]
        public static int Main(string[] args)
        {
            bool startHidden = false;
            bool runSelfTest = false;
            RunMode? modeOverride = null;
            string syncFileOverride = null;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (string.Equals(a, "--hidden", StringComparison.OrdinalIgnoreCase))
                    {
                        startHidden = true;
                    }
                    else if (string.Equals(a, "--self-test", StringComparison.OrdinalIgnoreCase))
                    {
                        runSelfTest = true;
                    }
                    else if (string.Equals(a, "--mode", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        string next = args[++i];
                        if (string.Equals(next, "host", StringComparison.OrdinalIgnoreCase))
                        {
                            modeOverride = RunMode.Host;
                        }
                        else if (string.Equals(next, "citrix", StringComparison.OrdinalIgnoreCase))
                        {
                            modeOverride = RunMode.Citrix;
                        }
                    }
                    else if (string.Equals(a, "--sync-file", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        string nextPath = args[++i];
                        if (!string.IsNullOrEmpty(nextPath))
                        {
                            syncFileOverride = nextPath.Trim();
                        }
                    }
                }
            }

            if (runSelfTest)
            {
                NativeMethods.AttachConsole(-1);
                return RunSelfTests();
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    try
                    {
                        using (EventWaitHandle wakeEvent = EventWaitHandle.OpenExisting(WakeEventName))
                        {
                            wakeEvent.Set();
                        }
                    }
                    catch
                    {
                    }
                    return 0;
                }

                try
                {
                    NativeMethods.SetProcessDPIAware();
                }
                catch
                {
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                bool hadConfigFile = File.Exists(AppConfig.GetConfigPath());
                AppConfig cfg = AppConfig.Load();
                bool configUpdated = false;
                if (modeOverride.HasValue && cfg.Mode != modeOverride.Value)
                {
                    cfg.Mode = modeOverride.Value;
                    configUpdated = true;
                    if (!hadConfigFile && string.IsNullOrEmpty(syncFileOverride))
                    {
                        cfg.SyncFile = AppConfig.GetDefaultSyncFile(cfg.Mode);
                    }
                }
                if (!string.IsNullOrEmpty(syncFileOverride) &&
                    !string.Equals(cfg.SyncFile, syncFileOverride, StringComparison.OrdinalIgnoreCase))
                {
                    cfg.SyncFile = syncFileOverride;
                    configUpdated = true;
                }
                if (!hadConfigFile || configUpdated)
                {
                    try { cfg.Save(); } catch { }
                }

                using (EventWaitHandle wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName))
                using (MainForm form = new MainForm(cfg, startHidden))
                {
                    RegisteredWaitHandle waitHandle = ThreadPool.RegisterWaitForSingleObject(
                        wakeEvent,
                        delegate { form.RestoreWindow(); },
                        null,
                        -1,
                        false);
                    try
                    {
                        Application.Run(form);
                    }
                    finally
                    {
                        waitHandle.Unregister(null);
                    }
                }
            }

            return 0;
        }

        private static int RunSelfTests()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "citrix-sync-clipboard-selftest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string testFile = Path.Combine(tempDir, "clipboard.cscb");

                // 1. 文本协议编码/原子写入/共享读取/解码校验
                string sampleText = "Hello Citrix 中文测试 🚀\r\n第二行内容 12345";
                byte[] textBytes = Encoding.UTF8.GetBytes(sampleText);
                byte[] encodedText = SyncProtocol.Encode(PayloadType.Text, 1001, textBytes);
                SyncEngine.WritePacketAtomically(testFile, encodedText);

                byte[] readBackText = SyncEngine.ReadAllBytesShared(testFile);
                SyncPacket decodedText;
                string err;
                if (!SyncProtocol.TryDecode(readBackText, out decodedText, out err))
                {
                    Console.WriteLine("FAIL: text decode failed: " + err);
                    return 1;
                }
                string restoredText = Encoding.UTF8.GetString(decodedText.Payload);
                if (decodedText.Type != PayloadType.Text || decodedText.Seq != 1001 || restoredText != sampleText)
                {
                    Console.WriteLine("FAIL: text mismatch");
                    return 1;
                }

                // 2. 图片（PNG）覆盖原子替换 + 解码 + 像素验证
                byte[] pngBytes;
                using (Bitmap bmp = new Bitmap(24, 16))
                {
                    bmp.SetPixel(3, 4, Color.FromArgb(255, 12, 180, 95));
                    using (MemoryStream ms = new MemoryStream())
                    {
                        bmp.Save(ms, ImageFormat.Png);
                        pngBytes = ms.ToArray();
                    }
                }
                byte[] encodedImg = SyncProtocol.Encode(PayloadType.ImagePng, 1002, pngBytes);
                SyncEngine.WritePacketAtomically(testFile, encodedImg);

                byte[] readBackImg = SyncEngine.ReadAllBytesShared(testFile);
                SyncPacket decodedImg;
                if (!SyncProtocol.TryDecode(readBackImg, out decodedImg, out err))
                {
                    Console.WriteLine("FAIL: image decode failed: " + err);
                    return 1;
                }
                if (decodedImg.Type != PayloadType.ImagePng || decodedImg.Seq != 1002)
                {
                    Console.WriteLine("FAIL: image header mismatch");
                    return 1;
                }
                using (MemoryStream verifyMs = new MemoryStream(decodedImg.Payload))
                using (Bitmap verifyBmp = new Bitmap(verifyMs))
                {
                    Color px = verifyBmp.GetPixel(3, 4);
                    if (verifyBmp.Width != 24 || verifyBmp.Height != 16 || px.R != 12 || px.G != 180 || px.B != 95)
                    {
                        Console.WriteLine("FAIL: image pixel mismatch");
                        return 1;
                    }
                }

                // 3. 篡改与截断防撕裂校验
                byte[] truncated = new byte[encodedImg.Length - 5];
                Buffer.BlockCopy(encodedImg, 0, truncated, 0, truncated.Length);
                SyncPacket badPacket;
                if (SyncProtocol.TryDecode(truncated, out badPacket, out err))
                {
                    Console.WriteLine("FAIL: truncated packet should be rejected");
                    return 1;
                }

                byte[] corrupted = (byte[])encodedImg.Clone();
                corrupted[corrupted.Length - 1] ^= 0xFF;
                if (SyncProtocol.TryDecode(corrupted, out badPacket, out err))
                {
                    Console.WriteLine("FAIL: corrupted CRC packet should be rejected");
                    return 1;
                }

                // 4. 路径映射与文件列表协议校验
                string mapped = AppConfig.ToCitrixClientPath(@"C:\Users\demo\AppData\Local\citrix-sync-clipboard\clipboard.cscb");
                if (mapped != @"\\Client\C$\Users\demo\AppData\Local\citrix-sync-clipboard\clipboard.cscb")
                {
                    Console.WriteLine("FAIL: citrix path mapping mismatch: " + mapped);
                    return 1;
                }

                string sampleFiles = mapped + "\n" + AppConfig.ToCitrixClientPath(@"C:\Users\demo\Desktop\测试文档.pdf");
                byte[] encodedFiles = SyncProtocol.Encode(PayloadType.FileDropList, 1003, Encoding.UTF8.GetBytes(sampleFiles));
                SyncEngine.WritePacketAtomically(testFile, encodedFiles);
                SyncPacket decodedFiles;
                if (!SyncProtocol.TryDecode(SyncEngine.ReadAllBytesShared(testFile), out decodedFiles, out err) ||
                    decodedFiles.Type != PayloadType.FileDropList ||
                    decodedFiles.Seq != 1003 ||
                    Encoding.UTF8.GetString(decodedFiles.Payload) != sampleFiles)
                {
                    Console.WriteLine("FAIL: file drop list decode mismatch: " + err);
                    return 1;
                }

                // 5. 版本比较与 GitHub Release JSON 解析校验
                if (UpdateChecker.CompareVersions("v1.10.0", "1.2.0") <= 0 ||
                    UpdateChecker.CompareVersions("v1.0.0", "1.0.0") != 0 ||
                    UpdateChecker.CompareVersions("0.9.9", "1.0.0") >= 0)
                {
                    Console.WriteLine("FAIL: version comparison mismatch");
                    return 1;
                }

                string sampleReleaseJson = "{\"author\":{\"html_url\":\"https://github.com/other\"},\"tag_name\":\"v1.2.0\",\"html_url\":\"https://github.com/yanyoo2000/citrix-clipboard-push/releases/tag/v1.2.0\",\"body\":\"## 更新说明\\r\\n- 优化体验\\r\\n- 修复已知问题\"}";
                UpdateCheckResult parsedRelease = UpdateChecker.ParseReleaseJson(sampleReleaseJson, "1.0.0");
                if (!parsedRelease.Success || !parsedRelease.HasUpdate ||
                    parsedRelease.LatestVersion != "1.2.0" ||
                    parsedRelease.DownloadUrl != "https://github.com/yanyoo2000/citrix-clipboard-push/releases/tag/v1.2.0" ||
                    parsedRelease.ReleaseNotes.IndexOf("优化体验", StringComparison.Ordinal) < 0)
                {
                    Console.WriteLine("FAIL: release json parse mismatch");
                    return 1;
                }

                UpdateCheckResult parsedRedirect = UpdateChecker.ParseReleaseRedirectLocation(
                    "https://github.com/yanyoo2000/citrix-clipboard-push/releases/tag/v1.3.0",
                    "1.0.0");
                if (!parsedRedirect.Success || !parsedRedirect.HasUpdate || parsedRedirect.LatestVersion != "1.3.0")
                {
                    Console.WriteLine("FAIL: release redirect parse mismatch");
                    return 1;
                }

                Console.WriteLine("PASS: all self-tests succeeded (text, image PNG, file list, atomic replace, CRC/truncation guard, path mapping, update parser)");
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("FAIL: unhandled exception: " + ex);
                return 1;
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }
    }
}
