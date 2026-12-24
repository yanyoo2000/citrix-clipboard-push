using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace CitrixSyncClipboard
{
    internal sealed class BufferedListView : ListView
    {
        private const int LVM_SETEXTENDEDLISTVIEWSTYLE = 0x1036;
        private const int LVS_EX_DOUBLEBUFFER = 0x00010000;

        public BufferedListView()
        {
            DoubleBuffered = true;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeMethods.SendMessage(Handle, LVM_SETEXTENDEDLISTVIEWSTYLE, (IntPtr)LVS_EX_DOUBLEBUFFER, (IntPtr)LVS_EX_DOUBLEBUFFER);
        }
    }

    public sealed class MainForm : Form
    {
        private const int LVM_GETTOPINDEX = 0x1027;
        private const int LVM_GETCOUNTPERPAGE = 0x1028;
        private const int LVM_SETITEMCOUNT = 0x102F;
        private const int SYSMENU_ABOUT_ID = 0x1001;

        private sealed class LogEntry
        {
            public string TimeText;
            public string LevelText;
            public string Message;
            public Color LevelColor;
            public Color MessageColor;
            public bool IsTruncated;

            public string ToFullText()
            {
                return TimeText + LevelText + Message;
            }
        }

        private readonly bool startHidden;
        private readonly SyncEngine engine;
        private readonly List<LogEntry> logEntries = new List<LogEntry>();

        private AppConfig config;
        private bool allowExit;
        private bool suppressUiEvents;
        private bool initialHideApplied;
        private bool engineBootstrapped;
        private bool hasLastSync;
        private Icon currentTrayIcon;
        private Icon windowIcon;
        private ImageList logRowHeightImageList;
        private ColumnHeader logColumn;
        private int hoveredLogIndex = -1;
        private ToolTip helpToolTip;
        private System.Windows.Forms.Timer bootTimer;
        private System.Windows.Forms.Timer applyDebounceTimer;
        private System.Windows.Forms.Timer hintHideTimer;
        private System.Windows.Forms.Timer configGuardTimer;

        // 顶部状态栏与总开关
        private Panel statusDot;
        private Label lblStatusTitle;
        private Label lblLastSync;
        private Button btnToggleRun;

        // 配置区控件
        private RadioButton rbHost;
        private RadioButton rbCitrix;
        private TextBox txtSyncFile;
        private Button btnBrowse;
        private Button btnResetPath;
        private TableLayoutPanel pnlClientHintRow;
        private Label lblClientHint;
        private Button btnCopyClientPath;

        // 发送端专属选项
        private Label lblVoiceOpt;
        private FlowLayoutPanel pnlVoiceOptions;
        private CheckBox chkVoicePad;
        private VoiceInputPad voiceInputPad;

        // 接收端专属选项
        private Label lblCitrixOpt;
        private FlowLayoutPanel pnlCitrixOptions;
        private NumericUpDown numPollMs;

        // 通用开关与提示
        private CheckBox chkLaunchAtLogin;
        private Label lblSaveHint;

        // 日志区
        private Label lblLogTitle;
        private BufferedListView txtLogs;
        private Button btnClearLogs;

        // 系统托盘
        private NotifyIcon trayIcon;
        private ToolStripMenuItem menuStatusItem;
        private ToolStripMenuItem menuToggleItem;
        private ToolStripMenuItem menuAutoStartItem;

        // 底部关于入口与版本更新提示
        private Label lblAboutLink;
        private Panel pnlAboutUpdateBadge;
        private bool aboutAreaHovered;
        private UpdateCheckResult latestUpdateResult;

        public MainForm(AppConfig initialConfig, bool startHiddenFlag)
        {
            config = initialConfig;
            startHidden = startHiddenFlag;

            InitializeUi();
            InitializeTray();

            engine = new SyncEngine(this);
            engine.LogEmitted += OnEngineLog;
            engine.LastSyncUpdated += OnLastSyncUpdated;

            LoadConfigToUi();
            RefreshRuntimeUi();

            applyDebounceTimer = new System.Windows.Forms.Timer();
            applyDebounceTimer.Interval = 450;
            applyDebounceTimer.Tick += delegate
            {
                applyDebounceTimer.Stop();
                ApplySettingsFromUi(false);
            };

            hintHideTimer = new System.Windows.Forms.Timer();
            hintHideTimer.Interval = 3200;
            hintHideTimer.Tick += delegate
            {
                hintHideTimer.Stop();
                if (lblSaveHint != null)
                {
                    lblSaveHint.Visible = false;
                }
            };

            // 每 5 秒极轻检测 config.ini 是否在运行期间被误删，并同步外部快捷方式自启状态
            configGuardTimer = new System.Windows.Forms.Timer();
            configGuardTimer.Interval = 5000;
            configGuardTimer.Tick += delegate
            {
                EnsureConfigFileExists(true);
                SyncAutoStartUiState();
            };
            configGuardTimer.Start();

            // 等消息循环就绪后再启动同步引擎，确保 --hidden 静默启动与跨线程 Invoke 都安全
            bootTimer = new System.Windows.Forms.Timer();
            bootTimer.Interval = 30;
            bootTimer.Tick += OnBootTimerTick;
            bootTimer.Start();
        }

        private void OnBootTimerTick(object sender, EventArgs e)
        {
            bootTimer.Stop();
            bootTimer.Dispose();
            bootTimer = null;

            if (engineBootstrapped || IsDisposed)
            {
                return;
            }
            engineBootstrapped = true;

            if (config.Enabled)
            {
                engine.Start(config);
            }
            else
            {
                AppendLog("INFO", "同步当前处于暂停状态，可随时开启总开关");
            }
            SyncVoiceInputPadState(false);
            RefreshRuntimeUi();

            if (!NativeMethods.IsTrayIconRegistered(trayIcon))
            {
                AppendLog("WARN", "程序未签名，被电脑安全软件限制无法显示托盘图标：后台运行请点最小化（点关闭将直接退出）；右键以管理员身份运行可恢复全部功能");
                if (!Visible)
                {
                    WindowState = FormWindowState.Minimized;
                    Show();
                }
            }

            if (!config.AutoStartInitialized)
            {
                config.AutoStartInitialized = true;
                try { config.Save(); } catch { }
                if (!StartupHelper.IsEnabled())
                {
                    SetLaunchAtLogin(true, true);
                }
            }

            // 本地发送端启动后静默检查一次 GitHub Releases（不阻塞、不弹错；云桌面无外网跳过）
            if (config.Mode == RunMode.Host)
            {
                StartSilentUpdateCheck();
            }
        }

        private void StartSilentUpdateCheck()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Thread.Sleep(1800);
                    if (IsDisposed)
                    {
                        return;
                    }
                    UpdateCheckResult res = UpdateChecker.CheckLatestRelease(6000);
                    if (IsDisposed || !IsHandleCreated)
                    {
                        return;
                    }
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (!IsDisposed && res != null && res.Success)
                        {
                            ApplyUpdateCheckResult(res);
                        }
                    });
                }
                catch
                {
                }
            });
        }

        private void ApplyUpdateCheckResult(UpdateCheckResult res)
        {
            latestUpdateResult = res;
            bool hasUpdate = res != null && res.Success && res.HasUpdate;
            if (pnlAboutUpdateBadge != null && !pnlAboutUpdateBadge.IsDisposed)
            {
                pnlAboutUpdateBadge.Visible = hasUpdate;
                pnlAboutUpdateBadge.Invalidate();
            }
            if (helpToolTip != null && lblAboutLink != null && !lblAboutLink.IsDisposed)
            {
                string tip = hasUpdate
                    ? "发现新版本 v" + res.LatestVersion + "，点击查看更新"
                    : "项目主页、使用指南与问题反馈";
                helpToolTip.SetToolTip(lblAboutLink, tip);
                if (pnlAboutUpdateBadge != null)
                {
                    helpToolTip.SetToolTip(pnlAboutUpdateBadge, tip);
                }
            }
        }

        private void InitializeUi()
        {
            SuspendLayout();

            Text = "剪贴板传入云桌面";
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);
            BackColor = Color.FromArgb(245, 247, 250);
            ForeColor = Color.FromArgb(30, 36, 48);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.Sizable;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(14, 14, 14, 6);
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            helpToolTip = new ToolTip();
            helpToolTip.InitialDelay = 120;
            helpToolTip.ReshowDelay = 60;
            helpToolTip.AutoPopDelay = 12000;
            helpToolTip.ShowAlways = true;

            // 1. 顶部状态与总开关卡片
            TableLayoutPanel headerCard = new TableLayoutPanel();
            headerCard.Dock = DockStyle.Fill;
            headerCard.AutoSize = true;
            headerCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            headerCard.BackColor = Color.White;
            headerCard.CellBorderStyle = TableLayoutPanelCellBorderStyle.None;
            headerCard.BorderStyle = BorderStyle.FixedSingle;
            headerCard.Padding = new Padding(14, 12, 14, 12);
            headerCard.Margin = new Padding(0, 0, 0, 10);
            headerCard.ColumnCount = 2;
            headerCard.RowCount = 1;
            headerCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            headerCard.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            headerCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            TableLayoutPanel statusLeft = new TableLayoutPanel();
            statusLeft.Dock = DockStyle.Fill;
            statusLeft.AutoSize = true;
            statusLeft.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            statusLeft.Margin = new Padding(0);
            statusLeft.ColumnCount = 1;
            statusLeft.RowCount = 2;
            statusLeft.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            statusLeft.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            statusLeft.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            FlowLayoutPanel statusTitleRow = new FlowLayoutPanel();
            statusTitleRow.AutoSize = true;
            statusTitleRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            statusTitleRow.WrapContents = false;
            statusTitleRow.Margin = new Padding(0, 0, 0, 4);

            statusDot = new Panel();
            statusDot.Size = new Size(12, 12);
            statusDot.BackColor = Color.FromArgb(148, 163, 184);
            statusDot.Anchor = AnchorStyles.None;
            statusDot.Margin = new Padding(0, 6, 8, 0);

            lblStatusTitle = new Label();
            lblStatusTitle.AutoSize = true;
            lblStatusTitle.Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold);
            lblStatusTitle.Text = "状态初始化中...";
            lblStatusTitle.Margin = new Padding(0);

            statusTitleRow.Controls.Add(statusDot);
            statusTitleRow.Controls.Add(lblStatusTitle);

            lblLastSync = new Label();
            lblLastSync.AutoSize = true;
            lblLastSync.ForeColor = Color.FromArgb(100, 116, 139);
            lblLastSync.Text = "最近发送：无";
            lblLastSync.Margin = new Padding(20, 0, 0, 0);

            statusLeft.Controls.Add(statusTitleRow, 0, 0);
            statusLeft.Controls.Add(lblLastSync, 0, 1);

            btnToggleRun = new Button();
            btnToggleRun.AutoSize = true;
            btnToggleRun.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            btnToggleRun.Anchor = AnchorStyles.Right;
            btnToggleRun.Padding = new Padding(14, 6, 14, 6);
            btnToggleRun.Margin = new Padding(12, 2, 0, 2);
            btnToggleRun.FlatStyle = FlatStyle.Flat;
            btnToggleRun.FlatAppearance.BorderSize = 0;
            btnToggleRun.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
            btnToggleRun.ForeColor = Color.White;
            btnToggleRun.Text = "暂停同步";
            btnToggleRun.Click += delegate { ToggleRunningState(); };

            headerCard.Controls.Add(statusLeft, 0, 0);
            headerCard.Controls.Add(btnToggleRun, 1, 0);
            root.Controls.Add(headerCard, 0, 0);

            // 2. 配置卡片（统一双列表单网格：左列标签，右列控件严格左对齐，所有设置即时生效）
            TableLayoutPanel configCard = new TableLayoutPanel();
            configCard.Dock = DockStyle.Fill;
            configCard.AutoSize = true;
            configCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            configCard.BackColor = Color.White;
            configCard.BorderStyle = BorderStyle.FixedSingle;
            configCard.Padding = new Padding(16, 14, 16, 12);
            configCard.Margin = new Padding(0, 0, 0, 10);
            configCard.ColumnCount = 2;
            configCard.RowCount = 7;
            configCard.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            configCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int r = 0; r < 7; r++)
            {
                configCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            }

            Color mutedTextColor = Color.FromArgb(100, 116, 139);
            Color labelColor = Color.FromArgb(71, 85, 105);

            // Row 0: 运行角色
            Label lblRole = new Label();
            lblRole.AutoSize = true;
            lblRole.Anchor = AnchorStyles.Left;
            lblRole.ForeColor = labelColor;
            lblRole.Margin = new Padding(0, 2, 16, 10);
            lblRole.Text = "运行角色";

            FlowLayoutPanel roleRadios = new FlowLayoutPanel();
            roleRadios.AutoSize = true;
            roleRadios.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            roleRadios.WrapContents = false;
            roleRadios.Anchor = AnchorStyles.Left;
            roleRadios.Margin = new Padding(0, 0, 0, 10);

            rbHost = new RadioButton();
            rbHost.AutoSize = true;
            rbHost.Anchor = AnchorStyles.Left;
            rbHost.Margin = new Padding(0, 0, 20, 0);
            rbHost.Text = "发送端";
            rbHost.CheckedChanged += OnModeRadioChanged;

            rbCitrix = new RadioButton();
            rbCitrix.AutoSize = true;
            rbCitrix.Anchor = AnchorStyles.Left;
            rbCitrix.Margin = new Padding(0, 0, 6, 0);
            rbCitrix.Text = "接收端";
            rbCitrix.CheckedChanged += OnModeRadioChanged;

            Control roleHelp = CreateHelpIcon(
                "发送端：监听本机剪贴板变化并写入同步文件\n接收端：只读监听同步文件并写回剪贴板");

            roleRadios.Controls.Add(rbHost);
            roleRadios.Controls.Add(rbCitrix);
            roleRadios.Controls.Add(roleHelp);
            configCard.Controls.Add(lblRole, 0, 0);
            configCard.Controls.Add(roleRadios, 1, 0);

            // Row 1: 同步文件
            Label lblFile = new Label();
            lblFile.AutoSize = true;
            lblFile.Anchor = AnchorStyles.Left;
            lblFile.ForeColor = labelColor;
            lblFile.Margin = new Padding(0, 0, 16, 0);
            lblFile.Text = "同步文件";

            TableLayoutPanel fileInputRow = new TableLayoutPanel();
            fileInputRow.Dock = DockStyle.Fill;
            fileInputRow.AutoSize = true;
            fileInputRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            fileInputRow.Size = new Size(100, 1);
            fileInputRow.Margin = new Padding(0);
            fileInputRow.ColumnCount = 3;
            fileInputRow.RowCount = 1;
            fileInputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            fileInputRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            fileInputRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            fileInputRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            txtSyncFile = new TextBox();
            txtSyncFile.Dock = DockStyle.Fill;
            txtSyncFile.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            txtSyncFile.Margin = new Padding(0, 2, 8, 2);
            txtSyncFile.TextChanged += OnSyncFileTextChanged;
            txtSyncFile.Leave += delegate { FlushPendingSettingsApply(); };
            txtSyncFile.KeyDown += OnSyncFileKeyDown;

            btnBrowse = new Button();
            btnBrowse.AutoSize = true;
            btnBrowse.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            btnBrowse.Padding = new Padding(8, 2, 8, 2);
            btnBrowse.Margin = new Padding(0, 0, 6, 0);
            btnBrowse.Text = "浏览...";
            btnBrowse.Click += OnBrowseClick;

            btnResetPath = new Button();
            btnResetPath.AutoSize = true;
            btnResetPath.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            btnResetPath.Padding = new Padding(8, 2, 8, 2);
            btnResetPath.Margin = new Padding(0);
            btnResetPath.Text = "默认值";
            btnResetPath.Click += OnResetPathClick;

            fileInputRow.Controls.Add(txtSyncFile, 0, 0);
            fileInputRow.Controls.Add(btnBrowse, 1, 0);
            fileInputRow.Controls.Add(btnResetPath, 2, 0);
            configCard.Controls.Add(lblFile, 0, 1);
            configCard.Controls.Add(fileInputRow, 1, 1);

            // Row 2: 映射路径提示（紧贴上方同步文件输入框，单行显示不折行）
            pnlClientHintRow = new TableLayoutPanel();
            pnlClientHintRow.Dock = DockStyle.Fill;
            pnlClientHintRow.AutoSize = true;
            pnlClientHintRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            pnlClientHintRow.Size = new Size(100, 1);
            pnlClientHintRow.Margin = new Padding(0, 2, 0, 8);
            pnlClientHintRow.ColumnCount = 2;
            pnlClientHintRow.RowCount = 1;
            pnlClientHintRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            pnlClientHintRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            pnlClientHintRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            lblClientHint = new Label();
            lblClientHint.AutoSize = false;
            lblClientHint.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            lblClientHint.Height = 18;
            lblClientHint.TextAlign = ContentAlignment.MiddleLeft;
            lblClientHint.ForeColor = mutedTextColor;
            lblClientHint.AutoEllipsis = true;
            lblClientHint.Margin = new Padding(0, 0, 8, 0);

            btnCopyClientPath = new Button();
            btnCopyClientPath.AutoSize = true;
            btnCopyClientPath.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            btnCopyClientPath.Anchor = AnchorStyles.Right;
            btnCopyClientPath.Padding = new Padding(8, 2, 8, 2);
            btnCopyClientPath.Margin = new Padding(0);
            btnCopyClientPath.Text = "复制映射路径";
            btnCopyClientPath.Click += OnCopyClientPathClick;

            pnlClientHintRow.Controls.Add(lblClientHint, 0, 0);
            pnlClientHintRow.Controls.Add(btnCopyClientPath, 1, 0);
            configCard.Controls.Add(pnlClientHintRow, 1, 2);

            // Row 3: 发送端语音辅助选项（配合豆包语音输入法长按左 Alt）
            lblVoiceOpt = new Label();
            lblVoiceOpt.AutoSize = true;
            lblVoiceOpt.Anchor = AnchorStyles.Left;
            lblVoiceOpt.ForeColor = labelColor;
            lblVoiceOpt.Margin = new Padding(0, 2, 16, 10);
            lblVoiceOpt.Text = "语音辅助";

            pnlVoiceOptions = new FlowLayoutPanel();
            pnlVoiceOptions.AutoSize = true;
            pnlVoiceOptions.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            pnlVoiceOptions.WrapContents = false;
            pnlVoiceOptions.Anchor = AnchorStyles.Left;
            pnlVoiceOptions.Margin = new Padding(0, 0, 0, 10);

            chkVoicePad = new CheckBox();
            chkVoicePad.AutoSize = true;
            chkVoicePad.Anchor = AnchorStyles.Left;
            chkVoicePad.Margin = new Padding(0, 0, 4, 0);
            chkVoicePad.Text = "语音输入法交互增强";
            chkVoicePad.CheckedChanged += OnVoicePadCheckedChanged;

            string voiceHelpTip = "适配豆包等长按左 Alt 语音输入法：\n仅在聚焦 Citrix 云桌面时生效——长按左 Alt 说话自动弹出并聚焦输入框，松手后自动传入云桌面并粘贴到当前输入框（同时保留到剪贴板，不影响本地其他软件与 Alt+Tab）。";
            if (NativeMethods.IsLowIntegrityProcess())
            {
                voiceHelpTip += "\n注：当前程序未签名被安全软件降权，系统禁止跨窗口监听按键；右键以管理员身份运行或放行安全限制后可生效。";
            }
            Control voiceHelp = CreateHelpIcon(voiceHelpTip);

            pnlVoiceOptions.Controls.Add(chkVoicePad);
            pnlVoiceOptions.Controls.Add(voiceHelp);
            configCard.Controls.Add(lblVoiceOpt, 0, 3);
            configCard.Controls.Add(pnlVoiceOptions, 1, 3);

            // Row 4: 接收端专属选项（纯白底、同列严格左对齐）
            lblCitrixOpt = new Label();
            lblCitrixOpt.AutoSize = true;
            lblCitrixOpt.Anchor = AnchorStyles.Left;
            lblCitrixOpt.ForeColor = labelColor;
            lblCitrixOpt.Margin = new Padding(0, 8, 16, 10);
            lblCitrixOpt.Text = "轮询间隔";

            pnlCitrixOptions = new FlowLayoutPanel();
            pnlCitrixOptions.AutoSize = true;
            pnlCitrixOptions.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            pnlCitrixOptions.WrapContents = false;
            pnlCitrixOptions.Anchor = AnchorStyles.Left;
            pnlCitrixOptions.Margin = new Padding(0, 6, 0, 10);

            numPollMs = new NumericUpDown();
            numPollMs.Width = 84;
            numPollMs.Minimum = 50;
            numPollMs.Maximum = 5000;
            numPollMs.Increment = 50;
            numPollMs.Value = 200;
            numPollMs.Anchor = AnchorStyles.Left;
            numPollMs.Margin = new Padding(0, 0, 6, 0);
            numPollMs.ValueChanged += OnPollMsChanged;
            numPollMs.Leave += delegate { FlushPendingSettingsApply(); };

            Label lblPollUnit = new Label();
            lblPollUnit.AutoSize = true;
            lblPollUnit.Anchor = AnchorStyles.Left;
            lblPollUnit.Margin = new Padding(0, 0, 4, 0);
            lblPollUnit.ForeColor = mutedTextColor;
            lblPollUnit.Text = "ms";

            Control pollHelp = CreateHelpIcon(
                "仅读取同步文件前 24 字节头比对版本号（约 2ms），\n内容发生变化时才读取正文并同步文本、图片与文件。");

            pnlCitrixOptions.Controls.Add(numPollMs);
            pnlCitrixOptions.Controls.Add(lblPollUnit);
            pnlCitrixOptions.Controls.Add(pollHelp);
            configCard.Controls.Add(lblCitrixOpt, 0, 4);
            configCard.Controls.Add(pnlCitrixOptions, 1, 4);

            // Row 5: 系统启动
            Label lblStartup = new Label();
            lblStartup.AutoSize = true;
            lblStartup.Anchor = AnchorStyles.Left;
            lblStartup.ForeColor = labelColor;
            lblStartup.Margin = new Padding(0, 2, 16, 2);
            lblStartup.Text = "系统启动";

            FlowLayoutPanel startupRow = new FlowLayoutPanel();
            startupRow.AutoSize = true;
            startupRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            startupRow.WrapContents = false;
            startupRow.Anchor = AnchorStyles.Left;
            startupRow.Margin = new Padding(0, 0, 0, 2);

            chkLaunchAtLogin = new CheckBox();
            chkLaunchAtLogin.AutoSize = true;
            chkLaunchAtLogin.Anchor = AnchorStyles.Left;
            chkLaunchAtLogin.Margin = new Padding(0, 0, 4, 0);
            chkLaunchAtLogin.Text = "开机自动启动";
            chkLaunchAtLogin.CheckedChanged += OnLaunchAtLoginChanged;

            Control startupHelp = CreateHelpIcon(
                "随系统登录后静默驻留系统托盘并自动开始同步。");

            startupRow.Controls.Add(chkLaunchAtLogin);
            startupRow.Controls.Add(startupHelp);

            configCard.Controls.Add(lblStartup, 0, 5);
            configCard.Controls.Add(startupRow, 1, 5);

            // Row 6: 按需显示的轻提示行（默认隐藏，不占空间）
            lblSaveHint = new Label();
            lblSaveHint.AutoSize = true;
            lblSaveHint.Anchor = AnchorStyles.Left;
            lblSaveHint.ForeColor = mutedTextColor;
            lblSaveHint.Margin = new Padding(0, 8, 0, 0);
            lblSaveHint.Visible = false;
            configCard.Controls.Add(lblSaveHint, 1, 6);

            root.Controls.Add(configCard, 0, 1);

            // 3. 日志卡片
            TableLayoutPanel logCard = new TableLayoutPanel();
            logCard.Dock = DockStyle.Fill;
            logCard.BackColor = Color.White;
            logCard.BorderStyle = BorderStyle.FixedSingle;
            logCard.Padding = new Padding(12, 10, 12, 12);
            logCard.Margin = new Padding(0);
            logCard.ColumnCount = 1;
            logCard.RowCount = 2;
            logCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            logCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            logCard.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            TableLayoutPanel logHeader = new TableLayoutPanel();
            logHeader.Dock = DockStyle.Fill;
            logHeader.AutoSize = true;
            logHeader.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            logHeader.Margin = new Padding(0, 0, 0, 8);
            logHeader.ColumnCount = 2;
            logHeader.RowCount = 1;
            logHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            logHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            logHeader.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            lblLogTitle = new Label();
            lblLogTitle.AutoSize = true;
            lblLogTitle.Anchor = AnchorStyles.Left;
            lblLogTitle.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
            lblLogTitle.Text = "运行日志（共 0 条）";

            btnClearLogs = new Button();
            btnClearLogs.AutoSize = true;
            btnClearLogs.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            btnClearLogs.Padding = new Padding(8, 2, 8, 2);
            btnClearLogs.Margin = new Padding(0);
            btnClearLogs.Text = "清空日志";
            btnClearLogs.Click += delegate
            {
                hoveredLogIndex = -1;
                helpToolTip.SetToolTip(txtLogs, string.Empty);
                try
                {
                    txtLogs.SelectedIndices.Clear();
                    if (txtLogs.IsHandleCreated && logEntries.Count > 0)
                    {
                        txtLogs.EnsureVisible(0);
                    }
                }
                catch
                {
                }
                logEntries.Clear();
                txtLogs.VirtualListSize = 0;
                if (txtLogs.IsHandleCreated)
                {
                    // 发送不带 LVSICF_NOSCROLL 的 LVM_SETITEMCOUNT，彻底重置 SysListView32 内部滚动原点
                    NativeMethods.SendMessage(txtLogs.Handle, LVM_SETITEMCOUNT, IntPtr.Zero, IntPtr.Zero);
                }
                UpdateLogColumnWidth();
                txtLogs.Invalidate();
                UpdateLogTitle();
            };

            logHeader.Controls.Add(lblLogTitle, 0, 0);
            logHeader.Controls.Add(btnClearLogs, 1, 0);

            txtLogs = new BufferedListView();
            txtLogs.Dock = DockStyle.Fill;
            txtLogs.Margin = new Padding(0);
            txtLogs.View = View.Details;
            txtLogs.HeaderStyle = ColumnHeaderStyle.None;
            txtLogs.FullRowSelect = true;
            txtLogs.HideSelection = false;
            txtLogs.MultiSelect = true;
            txtLogs.VirtualMode = true;
            txtLogs.OwnerDraw = true;
            txtLogs.BorderStyle = BorderStyle.FixedSingle;
            txtLogs.BackColor = Color.FromArgb(15, 23, 42);
            txtLogs.ForeColor = Color.FromArgb(226, 232, 240);
            txtLogs.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);

            logColumn = new ColumnHeader();
            logColumn.Width = 640;
            txtLogs.Columns.Add(logColumn);

            txtLogs.RetrieveVirtualItem += OnRetrieveVirtualLogItem;
            txtLogs.DrawItem += delegate { };
            txtLogs.DrawSubItem += OnDrawLogSubItem;
            txtLogs.SizeChanged += delegate { UpdateLogColumnWidth(); };
            txtLogs.KeyDown += OnLogListKeyDown;
            txtLogs.MouseMove += OnLogListMouseMove;
            txtLogs.MouseLeave += OnLogListMouseLeave;

            logCard.Controls.Add(logHeader, 0, 0);
            logCard.Controls.Add(txtLogs, 0, 1);
            root.Controls.Add(logCard, 0, 2);

            FlowLayoutPanel aboutRow = new FlowLayoutPanel();
            aboutRow.AutoSize = true;
            aboutRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            aboutRow.WrapContents = false;
            aboutRow.Anchor = AnchorStyles.Right;
            aboutRow.Margin = new Padding(0, 4, 0, 0);
            aboutRow.Padding = new Padding(0);

            Color aboutNormalColor = Color.FromArgb(160, 174, 192);
            Color aboutHoverColor = Color.FromArgb(37, 99, 235);

            lblAboutLink = new Label();
            lblAboutLink.AutoSize = true;
            lblAboutLink.Anchor = AnchorStyles.Left;
            lblAboutLink.Font = new Font("Microsoft YaHei UI", 8F, FontStyle.Regular);
            lblAboutLink.ForeColor = aboutNormalColor;
            lblAboutLink.Margin = new Padding(0);
            lblAboutLink.Cursor = Cursors.Hand;
            lblAboutLink.Text = "关于";

            pnlAboutUpdateBadge = new Panel();
            pnlAboutUpdateBadge.Size = new Size(13, 13);
            pnlAboutUpdateBadge.Anchor = AnchorStyles.Left;
            pnlAboutUpdateBadge.Margin = new Padding(3, 1, 0, 0);
            pnlAboutUpdateBadge.Cursor = Cursors.Hand;
            pnlAboutUpdateBadge.BackColor = Color.Transparent;
            pnlAboutUpdateBadge.Visible = false;
            pnlAboutUpdateBadge.Paint += delegate(object sender, PaintEventArgs pe)
            {
                Graphics g = pe.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

                int w = pnlAboutUpdateBadge.ClientSize.Width;
                int h = pnlAboutUpdateBadge.ClientSize.Height;
                int d = (w < h ? w : h) - 2;
                if (d < 8) d = 8;
                float penW = d >= 20 ? 1.8f : 1.1f;
                RectangleF circle = new RectangleF((w - d) / 2f, (h - d) / 2f, d, d);
                Color badgeColor = aboutAreaHovered ? aboutHoverColor : aboutNormalColor;

                using (Pen pen = new Pen(badgeColor, penW))
                using (SolidBrush textBrush = new SolidBrush(badgeColor))
                using (Font exclFont = new Font("Microsoft YaHei UI", 7F, FontStyle.Bold))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawEllipse(pen, circle);
                    g.DrawString("!", exclFont, textBrush, circle, sf);
                }
            };

            Action<bool> setAboutHover = delegate(bool hovered)
            {
                aboutAreaHovered = hovered;
                lblAboutLink.ForeColor = hovered ? aboutHoverColor : aboutNormalColor;
                pnlAboutUpdateBadge.Invalidate();
            };

            lblAboutLink.MouseEnter += delegate { setAboutHover(true); };
            lblAboutLink.MouseLeave += delegate { setAboutHover(false); };
            lblAboutLink.Click += delegate { ShowAboutDialog(); };
            pnlAboutUpdateBadge.MouseEnter += delegate { setAboutHover(true); };
            pnlAboutUpdateBadge.MouseLeave += delegate { setAboutHover(false); };
            pnlAboutUpdateBadge.Click += delegate { ShowAboutDialog(); };

            helpToolTip.SetToolTip(lblAboutLink, "项目主页、使用指南与问题反馈");
            helpToolTip.SetToolTip(pnlAboutUpdateBadge, "发现新版本，点击查看更新");

            aboutRow.Controls.Add(lblAboutLink);
            aboutRow.Controls.Add(pnlAboutUpdateBadge);
            root.Controls.Add(aboutRow, 0, 3);

            Controls.Add(root);

            try
            {
                string selfExe = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(selfExe) && File.Exists(selfExe))
                {
                    windowIcon = Icon.ExtractAssociatedIcon(selfExe);
                }
            }
            catch
            {
            }
            if (windowIcon == null)
            {
                windowIcon = CreateStatusIcon(true);
            }
            Icon = windowIcon;

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(760, 500);
            MinimumSize = new Size(680, 440);

            ResumeLayout(false);
            PerformLayout();

            // 按当前真实 DPI 字体高度设置虚拟列表行高，避免被 AutoScale 二次缩放
            int rowHeight = TextRenderer.MeasureText("测Ag", txtLogs.Font).Height + 8;
            if (rowHeight < 20) rowHeight = 20;
            logRowHeightImageList = new ImageList();
            logRowHeightImageList.ImageSize = new Size(1, rowHeight);
            txtLogs.SmallImageList = logRowHeightImageList;
            UpdateLogColumnWidth();
        }

        private void InitializeTray()
        {
            ContextMenuStrip menu = new ContextMenuStrip();

            ToolStripMenuItem openItem = new ToolStripMenuItem("显示主界面");
            openItem.Click += delegate { RestoreWindow(); };

            menuStatusItem = new ToolStripMenuItem("模式: 初始化中");
            menuStatusItem.Enabled = false;

            menuToggleItem = new ToolStripMenuItem("暂停同步");
            menuToggleItem.Click += delegate { ToggleRunningState(); };

            menuAutoStartItem = new ToolStripMenuItem("开机自动启动");
            menuAutoStartItem.CheckOnClick = false;
            menuAutoStartItem.Click += delegate { SetLaunchAtLogin(!StartupHelper.IsEnabled(), false); };

            ToolStripMenuItem aboutItem = new ToolStripMenuItem("关于 / 反馈");
            aboutItem.Click += delegate
            {
                RestoreWindow();
                ShowAboutDialog();
            };

            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出程序");
            exitItem.Click += delegate
            {
                allowExit = true;
                Close();
            };

            menu.Items.Add(openItem);
            menu.Items.Add(menuStatusItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(menuToggleItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(menuAutoStartItem);
            menu.Items.Add(aboutItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);

            trayIcon = new NotifyIcon();
            trayIcon.ContextMenuStrip = menu;
            trayIcon.Visible = true;
            trayIcon.MouseClick += delegate(object s, MouseEventArgs me)
            {
                if (me.Button == MouseButtons.Left)
                {
                    if (Visible && WindowState != FormWindowState.Minimized)
                    {
                        Hide();
                    }
                    else
                    {
                        RestoreWindow();
                    }
                }
            };
        }

        private void LoadConfigToUi()
        {
            suppressUiEvents = true;
            try
            {
                rbHost.Checked = config.Mode == RunMode.Host;
                rbCitrix.Checked = config.Mode == RunMode.Citrix;
                txtSyncFile.Text = config.SyncFile;
                chkVoicePad.Checked = config.EnableLeftAltVoicePad;
                numPollMs.Value = AppConfig.ClampPollMs(config.PollMs);
                chkLaunchAtLogin.Checked = StartupHelper.IsEnabled();
            }
            finally
            {
                suppressUiEvents = false;
            }

            UpdateModePanelVisibility();
            UpdateClientPathHint();
        }

        private void UpdateModePanelVisibility()
        {
            bool isHost = rbHost.Checked;
            lblVoiceOpt.Visible = isHost;
            pnlVoiceOptions.Visible = isHost;
            lblCitrixOpt.Visible = !isHost;
            pnlCitrixOptions.Visible = !isHost;
            pnlClientHintRow.Visible = isHost;
            PerformLayout();
        }

        private void UpdateClientPathHint()
        {
            if (!rbHost.Checked)
            {
                return;
            }
            string mapped = AppConfig.ToCitrixClientPath(txtSyncFile.Text.Trim());
            lblClientHint.Text = string.IsNullOrEmpty(mapped)
                ? "提示：请使用 C 盘路径以便接收端通过 \\\\Client\\C$ 读取"
                : "接收端对应读取路径：" + mapped;
        }

        private void OnModeRadioChanged(object sender, EventArgs e)
        {
            if (suppressUiEvents)
            {
                return;
            }
            RadioButton rb = sender as RadioButton;
            if (rb == null || !rb.Checked)
            {
                return;
            }

            RunMode selectedMode = rbHost.Checked ? RunMode.Host : RunMode.Citrix;
            string currentPath = txtSyncFile.Text.Trim();
            bool looksLikeDefaultHost = string.Equals(currentPath, AppConfig.GetDefaultSyncFile(RunMode.Host), StringComparison.OrdinalIgnoreCase);
            bool looksLikeDefaultCitrix = currentPath.StartsWith(@"\\Client\", StringComparison.OrdinalIgnoreCase);

            if (selectedMode == RunMode.Citrix && (string.IsNullOrEmpty(currentPath) || looksLikeDefaultHost))
            {
                suppressUiEvents = true;
                txtSyncFile.Text = AppConfig.GetDefaultSyncFile(RunMode.Citrix);
                suppressUiEvents = false;
            }
            else if (selectedMode == RunMode.Host && (string.IsNullOrEmpty(currentPath) || looksLikeDefaultCitrix))
            {
                suppressUiEvents = true;
                txtSyncFile.Text = AppConfig.GetDefaultSyncFile(RunMode.Host);
                suppressUiEvents = false;
            }

            UpdateModePanelVisibility();
            UpdateClientPathHint();
            ApplySettingsFromUi(true);
        }

        private void OnSyncFileTextChanged(object sender, EventArgs e)
        {
            UpdateClientPathHint();
            if (suppressUiEvents || applyDebounceTimer == null)
            {
                return;
            }
            applyDebounceTimer.Stop();
            applyDebounceTimer.Start();
        }

        private void OnSyncFileKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                FlushPendingSettingsApply();
            }
        }

        private void OnVoicePadCheckedChanged(object sender, EventArgs e)
        {
            if (suppressUiEvents)
            {
                return;
            }
            ApplySettingsFromUi(true);
        }

        private bool SyncVoiceInputPadState(bool showUserFeedback)
        {
            bool shouldRun = engineBootstrapped && !IsDisposed && config.Enabled && config.Mode == RunMode.Host && config.EnableLeftAltVoicePad;
            if (!shouldRun)
            {
                if (voiceInputPad != null && voiceInputPad.IsHookActive)
                {
                    voiceInputPad.StopHook();
                    if (showUserFeedback)
                    {
                        AppendLog("INFO", "语音输入法交互增强已关闭");
                    }
                }
                return false;
            }

            if (voiceInputPad == null || voiceInputPad.IsDisposed)
            {
                voiceInputPad = new VoiceInputPad(
                    delegate(string lv, string msg) { AppendLog(lv, msg); },
                    delegate(string text) { engine.SendVoiceText(text); });
                engine.ClipboardTextInterceptor = delegate(string text)
                {
                    return voiceInputPad != null && !voiceInputPad.IsDisposed && voiceInputPad.TryConsumeFallbackClipboardText(text);
                };
            }

            if (!voiceInputPad.IsHookActive)
            {
                int errCode;
                if (voiceInputPad.StartHook(out errCode))
                {
                    if (NativeMethods.IsLowIntegrityProcess())
                    {
                        AppendLog("WARN", "语音输入法交互增强已开启（受限）：程序未签名被安全软件降权，无法在云桌面窗口触发，请右键以管理员身份运行");
                        if (showUserFeedback)
                        {
                            ShowHint("已开启（当前受安全软件限制，右键以管理员身份运行后可在云桌面触发）", false);
                            return true;
                        }
                    }
                    else
                    {
                        AppendLog("INFO", "语音输入法交互增强已开启：聚焦 Citrix 云桌面时，长按左 Alt 说话将自动弹出输入框并自动粘贴到云桌面");
                    }
                }
                else
                {
                    config.EnableLeftAltVoicePad = false;
                    try { config.Save(); } catch { }
                    suppressUiEvents = true;
                    chkVoicePad.Checked = false;
                    suppressUiEvents = false;
                    AppendLog("WARN", "开启语音输入法交互增强失败（可能被安全软件拦截，错误码: " + errCode + "）");
                    if (showUserFeedback)
                    {
                        ShowHint("语音输入法交互增强开启失败（可能被安全软件拦截）", true);
                        return true;
                    }
                }
            }
            return false;
        }

        private void OnPollMsChanged(object sender, EventArgs e)
        {
            if (suppressUiEvents || applyDebounceTimer == null)
            {
                return;
            }
            applyDebounceTimer.Stop();
            applyDebounceTimer.Start();
        }

        private void FlushPendingSettingsApply()
        {
            if (applyDebounceTimer != null && applyDebounceTimer.Enabled)
            {
                applyDebounceTimer.Stop();
            }
            ApplySettingsFromUi(false);
        }

        private void OnBrowseClick(object sender, EventArgs e)
        {
            if (rbHost.Checked)
            {
                using (SaveFileDialog dlg = new SaveFileDialog())
                {
                    dlg.Title = "选择发送端写入的同步文件";
                    dlg.Filter = "剪贴板同步文件 (*.cscb)|*.cscb|所有文件 (*.*)|*.*";
                    dlg.OverwritePrompt = false;
                    string cur = txtSyncFile.Text.Trim();
                    if (!string.IsNullOrEmpty(cur))
                    {
                        try
                        {
                            string dir = Path.GetDirectoryName(cur);
                            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                            {
                                dlg.InitialDirectory = dir;
                            }
                            dlg.FileName = Path.GetFileName(cur);
                        }
                        catch { }
                    }
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        suppressUiEvents = true;
                        txtSyncFile.Text = dlg.FileName;
                        suppressUiEvents = false;
                        UpdateClientPathHint();
                        ApplySettingsFromUi(true);
                    }
                }
            }
            else
            {
                using (OpenFileDialog dlg = new OpenFileDialog())
                {
                    dlg.Title = "选择接收端监听的同步文件";
                    dlg.Filter = "剪贴板同步文件 (*.cscb)|*.cscb|所有文件 (*.*)|*.*";
                    dlg.CheckFileExists = false;
                    string cur = txtSyncFile.Text.Trim();
                    if (!string.IsNullOrEmpty(cur))
                    {
                        try
                        {
                            string dir = Path.GetDirectoryName(cur);
                            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                            {
                                dlg.InitialDirectory = dir;
                            }
                            dlg.FileName = Path.GetFileName(cur);
                        }
                        catch { }
                    }
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        suppressUiEvents = true;
                        txtSyncFile.Text = dlg.FileName;
                        suppressUiEvents = false;
                        ApplySettingsFromUi(true);
                    }
                }
            }
        }

        private void OnResetPathClick(object sender, EventArgs e)
        {
            RunMode mode = rbHost.Checked ? RunMode.Host : RunMode.Citrix;
            suppressUiEvents = true;
            txtSyncFile.Text = AppConfig.GetDefaultSyncFile(mode);
            suppressUiEvents = false;
            UpdateClientPathHint();
            ApplySettingsFromUi(true);
        }

        private void OnCopyClientPathClick(object sender, EventArgs e)
        {
            string mapped = AppConfig.ToCitrixClientPath(txtSyncFile.Text.Trim());
            if (string.IsNullOrEmpty(mapped))
            {
                return;
            }
            try
            {
                Clipboard.SetText(mapped);
                ShowHint("已复制接收端读取路径到剪贴板", false);
            }
            catch (Exception ex)
            {
                ShowHint("复制失败: " + ex.Message, true);
            }
        }

        private void OnLaunchAtLoginChanged(object sender, EventArgs e)
        {
            if (suppressUiEvents)
            {
                return;
            }
            SetLaunchAtLogin(chkLaunchAtLogin.Checked, false);
        }

        private void SetLaunchAtLogin(bool enabled, bool isFirstRunAttempt)
        {
            try
            {
                string exePath = Application.ExecutablePath;
                string extra = string.Empty;

                // 若当前直接从 \\Client\... 映射盘启动，开启自启时自动缓存到本地，避免登录时映射盘未就绪或 UNC 弹窗
                if (enabled && exePath.StartsWith(@"\\", StringComparison.Ordinal))
                {
                    string localDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "citrix-sync-clipboard");
                    Directory.CreateDirectory(localDir);
                    string localExe = Path.Combine(localDir, Path.GetFileName(exePath));
                    File.Copy(exePath, localExe, true);
                    exePath = localExe;
                    try { config.Save(); } catch { }
                    extra = "（已自动缓存本地副本用于稳定自启）";
                }

                StartupHelper.SetEnabled(enabled, exePath);
                suppressUiEvents = true;
                chkLaunchAtLogin.Checked = enabled;
                suppressUiEvents = false;
                menuAutoStartItem.Checked = enabled;

                if (isFirstRunAttempt)
                {
                    AppendLog("INFO", "首次启动已自动开启开机自启动" + extra);
                }
                else
                {
                    AppendLog("INFO", "开机自动启动已" + (enabled ? "开启" : "关闭") + extra);
                    ShowHint("开机自启动已" + (enabled ? "开启" : "关闭"), false);
                }
            }
            catch (UnauthorizedAccessException ex)
            {
                SyncAutoStartUiState();
                if (isFirstRunAttempt)
                {
                    AppendLog("WARN", "首次自动设置开机自启动被安全软件拦截；如需开启，请勾选上方「开机自动启动」按两步引导操作");
                }
                else
                {
                    AppendLog("WARN", "安全软件限制了自动" + (enabled ? "开启" : "关闭") + "开机自启动（" + ex.Message + "），已打开手动引导窗口");
                    ShowManualAutoStartDialog(enabled);
                }
            }
            catch (Exception ex)
            {
                suppressUiEvents = true;
                chkLaunchAtLogin.Checked = StartupHelper.IsEnabled();
                suppressUiEvents = false;
                if (isFirstRunAttempt)
                {
                    AppendLog("WARN", "首次自动设置开机自启动失败: " + ex.Message);
                }
                else
                {
                    ShowHint("设置开机自启动失败: " + ex.Message, true);
                    AppendLog("ERROR", "设置开机自启动失败: " + ex.Message);
                }
            }
        }

        private void ApplySettingsFromUi(bool showSuccessHint)
        {
            if (suppressUiEvents)
            {
                return;
            }

            string syncPath = txtSyncFile.Text.Trim();
            if (string.IsNullOrEmpty(syncPath))
            {
                ShowHint("同步文件路径不能为空", true);
                return;
            }

            RunMode nextMode = rbHost.Checked ? RunMode.Host : RunMode.Citrix;
            bool nextVoicePad = chkVoicePad.Checked;
            int nextPollMs = AppConfig.ClampPollMs((int)numPollMs.Value);

            bool changed = nextMode != config.Mode
                || !string.Equals(syncPath, config.SyncFile, StringComparison.OrdinalIgnoreCase)
                || nextVoicePad != config.EnableLeftAltVoicePad
                || nextPollMs != config.PollMs;

            if (!changed)
            {
                return;
            }

            bool voiceChanged = nextVoicePad != config.EnableLeftAltVoicePad;
            bool engineChanged = nextMode != config.Mode
                || !string.Equals(syncPath, config.SyncFile, StringComparison.OrdinalIgnoreCase)
                || nextPollMs != config.PollMs;

            if (nextMode != config.Mode)
            {
                hasLastSync = false;
            }
            config.Mode = nextMode;
            config.SyncFile = syncPath;
            config.EnableLeftAltVoicePad = nextVoicePad;
            config.PollMs = nextPollMs;

            try
            {
                config.Save();
                if (engineChanged)
                {
                    if (config.Enabled)
                    {
                        engine.Start(config);
                    }
                    else
                    {
                        engine.Stop(true);
                    }
                }
                bool customHintShown = SyncVoiceInputPadState(voiceChanged);
                RefreshRuntimeUi();
                if (showSuccessHint && !customHintShown)
                {
                    ShowHint("设置已自动保存并生效", false);
                }
            }
            catch (Exception ex)
            {
                ShowHint("保存配置失败: " + ex.Message, true);
                AppendLog("ERROR", "保存配置失败: " + ex.Message);
            }
        }

        private void ToggleRunningState()
        {
            config.Enabled = !engine.IsRunning;
            try
            {
                config.Save();
            }
            catch
            {
            }

            if (config.Enabled)
            {
                engine.Start(config);
            }
            else
            {
                engine.Stop(false);
            }
            SyncVoiceInputPadState(false);
            RefreshRuntimeUi();
        }

        private void RefreshRuntimeUi()
        {
            bool running = engine.IsRunning;
            bool isHost = config.Mode == RunMode.Host;
            string roleText = isHost ? "发送端" : "接收端";

            statusDot.BackColor = running ? Color.FromArgb(22, 163, 74) : Color.FromArgb(148, 163, 184);
            lblStatusTitle.Text = roleText + " · " + (running ? "运行中" : "已暂停");
            if (!hasLastSync)
            {
                lblLastSync.Text = isHost ? "最近发送：无" : "最近接收：无";
            }

            btnToggleRun.Text = running ? "暂停同步" : "开启同步";
            btnToggleRun.BackColor = running ? Color.FromArgb(220, 38, 38) : Color.FromArgb(22, 163, 74);

            menuStatusItem.Text = "当前: " + roleText + " (" + (running ? "运行中" : "已暂停") + ")";
            menuToggleItem.Text = running ? "暂停同步" : "开启同步";
            menuAutoStartItem.Checked = StartupHelper.IsEnabled();

            Icon nextIcon = CreateStatusIcon(running);
            Icon oldIcon = currentTrayIcon;
            currentTrayIcon = nextIcon;
            trayIcon.Icon = nextIcon;
            trayIcon.Text = TruncateTrayText("剪贴板传入云桌面 | " + roleText + " | " + (running ? "运行中" : "已暂停"));
            if (oldIcon != null)
            {
                oldIcon.Dispose();
            }
        }

        private static string TruncateTrayText(string text)
        {
            // NotifyIcon.Text 最长 63 个字符
            if (text.Length <= 63)
            {
                return text;
            }
            return text.Substring(0, 63);
        }

        private void ShowHint(string message, bool isError)
        {
            lblSaveHint.Text = message;
            lblSaveHint.ForeColor = isError ? Color.FromArgb(220, 38, 38) : Color.FromArgb(22, 163, 74);
            lblSaveHint.Visible = true;
            if (hintHideTimer != null)
            {
                hintHideTimer.Stop();
                if (!isError)
                {
                    hintHideTimer.Start();
                }
            }
        }

        private void OnEngineLog(object sender, SyncLogEventArgs e)
        {
            if (IsDisposed)
            {
                return;
            }
            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke((MethodInvoker)delegate { AppendLog(e.Level, e.Message, e.Timestamp); });
                }
                catch
                {
                }
                return;
            }
            AppendLog(e.Level, e.Message, e.Timestamp);
        }

        private void EnsureConfigFileExists(bool logWhenRestored)
        {
            if (config == null || IsDisposed)
            {
                return;
            }
            try
            {
                if (config.EnsureSaved() && logWhenRestored)
                {
                    AppendLog("INFO", "检测到配置文件缺失，已自动恢复 config.ini");
                }
            }
            catch
            {
            }
        }

        private void OnLastSyncUpdated(object sender, string text)
        {
            if (IsDisposed)
            {
                return;
            }
            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        hasLastSync = true;
                        lblLastSync.Text = text;
                        EnsureConfigFileExists(true);
                    });
                }
                catch
                {
                }
                return;
            }
            hasLastSync = true;
            lblLastSync.Text = text;
            EnsureConfigFileExists(true);
        }

        private void AppendLog(string level, string message)
        {
            AppendLog(level, message, DateTime.Now);
        }

        private void AppendLog(string level, string message, DateTime ts)
        {
            if (txtLogs == null || txtLogs.IsDisposed)
            {
                return;
            }

            string cleanMsg = (message ?? string.Empty).Replace("\r", " ").Replace("\n", " ");
            Color levelColor;
            Color msgColor;

            if (string.Equals(level, "ERROR", StringComparison.OrdinalIgnoreCase))
            {
                levelColor = Color.FromArgb(248, 113, 113);
                msgColor = Color.FromArgb(254, 202, 202);
            }
            else if (string.Equals(level, "WARN", StringComparison.OrdinalIgnoreCase))
            {
                levelColor = Color.FromArgb(251, 191, 36);
                msgColor = Color.FromArgb(254, 240, 138);
            }
            else if (cleanMsg.IndexOf("已同步", StringComparison.Ordinal) >= 0)
            {
                levelColor = Color.FromArgb(74, 222, 128);
                msgColor = Color.FromArgb(220, 252, 231);
            }
            else
            {
                levelColor = Color.FromArgb(56, 189, 248);
                msgColor = Color.FromArgb(226, 232, 240);
            }

            LogEntry entry = new LogEntry();
            entry.TimeText = "[" + ts.ToString("HH:mm:ss") + "] ";
            entry.LevelText = "[" + (level ?? "INFO") + "] ";
            entry.Message = cleanMsg;
            entry.LevelColor = levelColor;
            entry.MessageColor = msgColor;

            int prevCount = logEntries.Count;
            bool stickToBottom = IsLogAtBottom(prevCount);

            logEntries.Add(entry);
            txtLogs.VirtualListSize = logEntries.Count;
            UpdateLogColumnWidth();
            UpdateLogTitle();

            if (prevCount == 0 && txtLogs.IsHandleCreated)
            {
                txtLogs.Invalidate();
            }

            if (stickToBottom && txtLogs.IsHandleCreated && logEntries.Count > 0)
            {
                try
                {
                    txtLogs.EnsureVisible(logEntries.Count - 1);
                }
                catch
                {
                }
            }
        }

        private bool IsLogAtBottom(int currentCount)
        {
            if (currentCount == 0 || !txtLogs.IsHandleCreated)
            {
                return true;
            }
            int topIndex = NativeMethods.SendMessage(txtLogs.Handle, LVM_GETTOPINDEX, IntPtr.Zero, IntPtr.Zero).ToInt32();
            int perPage = NativeMethods.SendMessage(txtLogs.Handle, LVM_GETCOUNTPERPAGE, IntPtr.Zero, IntPtr.Zero).ToInt32();
            return topIndex + perPage >= currentCount - 1;
        }

        private void UpdateLogTitle()
        {
            if (lblLogTitle != null)
            {
                lblLogTitle.Text = "运行日志（共 " + logEntries.Count + " 条）";
            }
        }

        private void UpdateLogColumnWidth()
        {
            if (logColumn == null || txtLogs == null || txtLogs.IsDisposed)
            {
                return;
            }
            int desired = txtLogs.ClientSize.Width - 2;
            if (desired < 100) desired = 100;
            if (logColumn.Width != desired)
            {
                logColumn.Width = desired;
            }
        }

        private void OnRetrieveVirtualLogItem(object sender, RetrieveVirtualItemEventArgs e)
        {
            if (e.ItemIndex >= 0 && e.ItemIndex < logEntries.Count)
            {
                e.Item = new ListViewItem(logEntries[e.ItemIndex].ToFullText());
            }
            else
            {
                e.Item = new ListViewItem(string.Empty);
            }
        }

        private void OnDrawLogSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            if (e.ItemIndex < 0 || e.ItemIndex >= logEntries.Count)
            {
                return;
            }

            e.DrawDefault = false;
            LogEntry entry = logEntries[e.ItemIndex];

            bool selected = txtLogs.SelectedIndices.Contains(e.ItemIndex);
            Color bgColor = selected ? Color.FromArgb(30, 58, 95) : txtLogs.BackColor;
            using (SolidBrush bgBrush = new SolidBrush(bgColor))
            {
                e.Graphics.FillRectangle(bgBrush, e.Bounds);
            }

            TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            Size proposed = new Size(int.MaxValue, e.Bounds.Height);
            Font font = txtLogs.Font;

            int x = e.Bounds.Left + 8;
            Color timeColor = Color.FromArgb(148, 163, 184);

            Size timeSize = TextRenderer.MeasureText(e.Graphics, entry.TimeText, font, proposed, flags);
            TextRenderer.DrawText(e.Graphics, entry.TimeText, font, new Rectangle(x, e.Bounds.Top, timeSize.Width, e.Bounds.Height), timeColor, flags);
            x += timeSize.Width;

            Size levelSize = TextRenderer.MeasureText(e.Graphics, entry.LevelText, font, proposed, flags);
            TextRenderer.DrawText(e.Graphics, entry.LevelText, font, new Rectangle(x, e.Bounds.Top, levelSize.Width, e.Bounds.Height), entry.LevelColor, flags);
            x += levelSize.Width;

            int msgMaxWidth = e.Bounds.Right - x - 10;
            if (msgMaxWidth > 0)
            {
                Size fullMsgSize = TextRenderer.MeasureText(e.Graphics, entry.Message, font, proposed, flags);
                entry.IsTruncated = fullMsgSize.Width > msgMaxWidth;
                TextRenderer.DrawText(
                    e.Graphics,
                    entry.Message,
                    font,
                    new Rectangle(x, e.Bounds.Top, msgMaxWidth, e.Bounds.Height),
                    entry.MessageColor,
                    flags | TextFormatFlags.EndEllipsis);
            }
            else
            {
                entry.IsTruncated = true;
            }
        }

        private void OnLogListMouseMove(object sender, MouseEventArgs e)
        {
            if (logEntries.Count == 0 || helpToolTip == null)
            {
                return;
            }
            ListViewHitTestInfo hit = txtLogs.HitTest(e.Location);
            int idx = hit.Item != null ? hit.Item.Index : -1;
            if (idx == hoveredLogIndex)
            {
                return;
            }

            hoveredLogIndex = idx;
            if (idx >= 0 && idx < logEntries.Count && logEntries[idx].IsTruncated)
            {
                helpToolTip.SetToolTip(txtLogs, logEntries[idx].ToFullText());
            }
            else
            {
                helpToolTip.SetToolTip(txtLogs, string.Empty);
            }
        }

        private void OnLogListMouseLeave(object sender, EventArgs e)
        {
            hoveredLogIndex = -1;
            if (helpToolTip != null)
            {
                helpToolTip.SetToolTip(txtLogs, string.Empty);
            }
        }

        private void OnLogListKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.C && txtLogs.SelectedIndices.Count > 0)
            {
                List<string> selectedLines = new List<string>();
                for (int i = 0; i < txtLogs.SelectedIndices.Count; i++)
                {
                    int idx = txtLogs.SelectedIndices[i];
                    if (idx >= 0 && idx < logEntries.Count)
                    {
                        selectedLines.Add(logEntries[idx].ToFullText());
                    }
                }
                if (selectedLines.Count > 0)
                {
                    try
                    {
                        Clipboard.SetText(string.Join(Environment.NewLine, selectedLines.ToArray()));
                    }
                    catch
                    {
                    }
                }
                e.Handled = true;
            }
        }

        public void RestoreWindow()
        {
            if (IsDisposed)
            {
                return;
            }
            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke((MethodInvoker)delegate { RestoreWindow(); });
                }
                catch
                {
                }
                return;
            }

            if (!Visible)
            {
                Show();
            }
            if (WindowState == FormWindowState.Minimized)
            {
                WindowState = FormWindowState.Normal;
            }
            Activate();
        }

        protected override void SetVisibleCore(bool value)
        {
            if (startHidden && !initialHideApplied)
            {
                initialHideApplied = true;
                if (!IsHandleCreated)
                {
                    CreateHandle();
                }
                base.SetVisibleCore(false);
                return;
            }
            base.SetVisibleCore(value);
        }

        private void SyncAutoStartUiState()
        {
            if (IsDisposed || chkLaunchAtLogin == null)
            {
                return;
            }
            bool actual = StartupHelper.IsEnabled();
            if (chkLaunchAtLogin.Checked != actual)
            {
                suppressUiEvents = true;
                chkLaunchAtLogin.Checked = actual;
                suppressUiEvents = false;
            }
            if (menuAutoStartItem != null && menuAutoStartItem.Checked != actual)
            {
                menuAutoStartItem.Checked = actual;
            }
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            SyncAutoStartUiState();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                IntPtr sysMenu = NativeMethods.GetSystemMenu(Handle, false);
                if (sysMenu != IntPtr.Zero)
                {
                    NativeMethods.AppendMenu(sysMenu, NativeMethods.MF_SEPARATOR, UIntPtr.Zero, string.Empty);
                    NativeMethods.AppendMenu(sysMenu, NativeMethods.MF_STRING, new UIntPtr((uint)SYSMENU_ABOUT_ID), "关于 / 反馈...");
                }
            }
            catch
            {
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_SYSCOMMAND && ((int)m.WParam & 0xFFF0) == SYSMENU_ABOUT_ID)
            {
                ShowAboutDialog();
                return;
            }
            if (engine != null)
            {
                engine.HandleWindowMessage(ref m);
            }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            FlushPendingSettingsApply();
            EnsureConfigFileExists(false);

            if (!allowExit && e.CloseReason == CloseReason.UserClosing && NativeMethods.IsTrayIconRegistered(trayIcon))
            {
                e.Cancel = true;
                Hide();
                return;
            }

            if (bootTimer != null)
            {
                bootTimer.Stop();
                bootTimer.Dispose();
                bootTimer = null;
            }
            if (applyDebounceTimer != null)
            {
                applyDebounceTimer.Stop();
                applyDebounceTimer.Dispose();
                applyDebounceTimer = null;
            }
            if (hintHideTimer != null)
            {
                hintHideTimer.Stop();
                hintHideTimer.Dispose();
                hintHideTimer = null;
            }
            if (configGuardTimer != null)
            {
                configGuardTimer.Stop();
                configGuardTimer.Dispose();
                configGuardTimer = null;
            }
            if (voiceInputPad != null)
            {
                voiceInputPad.Dispose();
                voiceInputPad = null;
            }
            engine.Dispose();
            if (trayIcon != null)
            {
                trayIcon.Visible = false;
                trayIcon.Dispose();
            }
            if (currentTrayIcon != null)
            {
                currentTrayIcon.Dispose();
                currentTrayIcon = null;
            }
            if (windowIcon != null)
            {
                windowIcon.Dispose();
                windowIcon = null;
            }
            if (logRowHeightImageList != null)
            {
                logRowHeightImageList.Dispose();
                logRowHeightImageList = null;
            }
            if (helpToolTip != null)
            {
                helpToolTip.Dispose();
                helpToolTip = null;
            }
            base.OnFormClosing(e);
        }

        private Control CreateHelpIcon(string tipText)
        {
            Panel badge = new Panel();
            badge.Size = new Size(16, 16);
            badge.Anchor = AnchorStyles.Left;
            badge.Margin = new Padding(2, 1, 0, 0);
            badge.Cursor = Cursors.Hand;
            badge.BackColor = Color.Transparent;

            bool hovered = false;
            badge.MouseEnter += delegate { hovered = true; badge.Invalidate(); };
            badge.MouseLeave += delegate { hovered = false; badge.Invalidate(); };
            badge.Paint += delegate(object sender, PaintEventArgs pe)
            {
                Graphics g = pe.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

                int w = badge.ClientSize.Width;
                int h = badge.ClientSize.Height;
                int d = (w < h ? w : h) - 2;
                if (d < 8) d = 8;
                float penWidth = d >= 24 ? 2.0f : 1.3f;
                RectangleF circle = new RectangleF((w - d) / 2f, (h - d) / 2f, d, d);

                Color ringColor = hovered ? Color.FromArgb(37, 99, 235) : Color.FromArgb(148, 163, 184);
                Color fillColor = hovered ? Color.FromArgb(239, 246, 255) : Color.White;

                using (SolidBrush fill = new SolidBrush(fillColor))
                using (Pen pen = new Pen(ringColor, penWidth))
                using (SolidBrush textBrush = new SolidBrush(ringColor))
                using (Font qFont = new Font("Microsoft YaHei UI", 7.5F, FontStyle.Bold))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.FillEllipse(fill, circle);
                    g.DrawEllipse(pen, circle);
                    g.DrawString("?", qFont, textBrush, circle, sf);
                }
            };

            helpToolTip.SetToolTip(badge, tipText);
            return badge;
        }

        private void ShowAboutDialog()
        {
            using (AboutDialog dlg = new AboutDialog(windowIcon, latestUpdateResult, ApplyUpdateCheckResult))
            {
                dlg.ShowDialog(this);
            }
        }

        private void ShowManualAutoStartDialog(bool wantEnable)
        {
            using (AutoStartGuideDialog dlg = new AutoStartGuideDialog(
                windowIcon,
                wantEnable,
                SyncAutoStartUiState,
                delegate(string msg) { AppendLog("INFO", msg); }))
            {
                dlg.ShowDialog(this);
            }
        }

        private static GraphicsPath CreateRoundedRectPath(float x, float y, float w, float h, float r)
        {
            GraphicsPath path = new GraphicsPath();
            float d = r * 2f;
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static Icon CreateStatusIcon(bool running)
        {
            const float s = 32f;
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                float pad = s * 0.04f;
                float bgW = s - pad * 2f;
                using (GraphicsPath bgPath = CreateRoundedRectPath(pad, pad, bgW, bgW, bgW * 0.22f))
                using (LinearGradientBrush bgBrush = new LinearGradientBrush(
                    new PointF(pad, pad),
                    new PointF(pad + bgW, pad + bgW),
                    Color.FromArgb(255, 30, 58, 138),
                    Color.FromArgb(255, 15, 23, 42)))
                using (Pen borderPen = new Pen(Color.FromArgb(55, 255, 255, 255), 1f))
                {
                    g.FillPath(bgBrush, bgPath);
                    g.DrawPath(borderPen, bgPath);
                }

                // 白色简洁剪贴板主体 + 顶部小夹子
                float cbX = s * 0.20f;
                float cbY = s * 0.24f;
                float cbW = s * 0.50f;
                float cbH = s * 0.56f;
                using (GraphicsPath cbPath = CreateRoundedRectPath(cbX, cbY, cbW, cbH, s * 0.07f))
                using (SolidBrush cbBrush = new SolidBrush(Color.FromArgb(245, 248, 250, 252)))
                {
                    g.FillPath(cbBrush, cbPath);
                }

                float clipW = s * 0.24f;
                float clipH = s * 0.11f;
                float clipX = cbX + (cbW - clipW) / 2f;
                float clipY = cbY - clipH * 0.50f;
                using (GraphicsPath clipPath = CreateRoundedRectPath(clipX, clipY, clipW, clipH, clipH * 0.42f))
                using (SolidBrush clipBrush = new SolidBrush(Color.FromArgb(255, 147, 197, 253)))
                {
                    g.FillPath(clipBrush, clipPath);
                }

                using (Pen linePen = new Pen(Color.FromArgb(215, 51, 65, 85), 1.6f))
                {
                    linePen.StartCap = LineCap.Round;
                    linePen.EndCap = LineCap.Round;
                    float lx1 = cbX + cbW * 0.20f;
                    g.DrawLine(linePen, lx1, cbY + cbH * 0.34f, cbX + cbW * 0.80f, cbY + cbH * 0.34f);
                    g.DrawLine(linePen, lx1, cbY + cbH * 0.56f, cbX + cbW * 0.56f, cbY + cbH * 0.56f);
                    g.DrawLine(linePen, lx1, cbY + cbH * 0.76f, cbX + cbW * 0.44f, cbY + cbH * 0.76f);
                }

                // 右下角圆形徽章（运行中翠绿，已暂停浅灰）+ 白色向右箭头
                float badgeD = s * 0.37f;
                float badgeX = s * 0.50f;
                float badgeY = s * 0.50f;
                float ringPad = 1.3f;
                Color badgeTop = running ? Color.FromArgb(255, 34, 197, 94) : Color.FromArgb(255, 148, 163, 184);
                Color badgeBot = running ? Color.FromArgb(255, 22, 163, 74) : Color.FromArgb(255, 100, 116, 139);

                using (SolidBrush ringBrush = new SolidBrush(Color.FromArgb(255, 15, 23, 42)))
                using (LinearGradientBrush badgeBrush = new LinearGradientBrush(
                    new PointF(badgeX, badgeY),
                    new PointF(badgeX + badgeD, badgeY + badgeD),
                    badgeTop,
                    badgeBot))
                using (Pen arrowPen = new Pen(Color.White, 1.8f))
                {
                    g.FillEllipse(ringBrush, badgeX - ringPad, badgeY - ringPad, badgeD + ringPad * 2f, badgeD + ringPad * 2f);
                    g.FillEllipse(badgeBrush, badgeX, badgeY, badgeD, badgeD);

                    arrowPen.StartCap = LineCap.Round;
                    arrowPen.EndCap = LineCap.Round;
                    arrowPen.LineJoin = LineJoin.Round;
                    float cx = badgeX + badgeD / 2f;
                    float cy = badgeY + badgeD / 2f;
                    float axLeft = cx - badgeD * 0.24f;
                    float axRight = cx + badgeD * 0.24f;
                    float head = badgeD * 0.18f;
                    g.DrawLine(arrowPen, axLeft, cy, axRight, cy);
                    g.DrawLine(arrowPen, axRight - head, cy - head, axRight, cy);
                    g.DrawLine(arrowPen, axRight - head, cy + head, axRight, cy);
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    NativeMethods.DestroyIcon(hIcon);
                }
            }
        }
    }
}
