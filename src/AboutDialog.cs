using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace CitrixSyncClipboard
{
    internal sealed class AboutDialog : Form
    {
        private const string RepoUrl = "https://github.com/yanyoo2000/citrix-clipboard-push";
        private const string IssuesUrl = "https://github.com/yanyoo2000/citrix-clipboard-push/issues";

        private sealed class GuideSection
        {
            public string Title;
            public List<string> Lines = new List<string>();
        }

        public AboutDialog(Icon icon, UpdateCheckResult initialUpdateResult, Action<UpdateCheckResult> onUpdateResult)
        {
            List<string> introLines;
            List<GuideSection> sections;
            ParseUsageGuide(LoadEmbeddedUsageGuide(), out introLines, out sections);

            SuspendLayout();
            Text = "关于与使用指南";
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);
            BackColor = Color.FromArgb(245, 247, 250);
            ForeColor = Color.FromArgb(30, 36, 48);
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            Icon = icon;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(14, 14, 14, 12);
            root.ColumnCount = 1;
            root.RowCount = 3;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // 1. 顶部项目简介、版本检查与反馈卡片（固定）
            TableLayoutPanel infoCard = new TableLayoutPanel();
            infoCard.Dock = DockStyle.Fill;
            infoCard.AutoSize = true;
            infoCard.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            infoCard.BackColor = Color.White;
            infoCard.BorderStyle = BorderStyle.FixedSingle;
            infoCard.Padding = new Padding(16, 12, 16, 10);
            infoCard.Margin = new Padding(0, 0, 0, 10);
            infoCard.ColumnCount = 2;
            infoCard.RowCount = 5;
            infoCard.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            infoCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            infoCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            infoCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            infoCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            infoCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            infoCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            TableLayoutPanel titleBar = new TableLayoutPanel();
            titleBar.Dock = DockStyle.Fill;
            titleBar.AutoSize = true;
            titleBar.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            titleBar.Margin = new Padding(0, 0, 0, 4);
            titleBar.Padding = new Padding(0);
            titleBar.ColumnCount = 2;
            titleBar.RowCount = 1;
            titleBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            titleBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            titleBar.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            FlowLayoutPanel titleLeft = new FlowLayoutPanel();
            titleLeft.AutoSize = true;
            titleLeft.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            titleLeft.WrapContents = false;
            titleLeft.Margin = new Padding(0);
            titleLeft.Padding = new Padding(0);

            Font titleFont = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold);
            Font verFont = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Regular);
            Font bannerTitleFont = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);

            Label lblTitle = new Label();
            lblTitle.AutoSize = true;
            lblTitle.Font = titleFont;
            lblTitle.Text = "剪贴板传入云桌面";
            lblTitle.Margin = new Padding(0, 0, 8, 0);

            Label lblVersion = new Label();
            lblVersion.AutoSize = true;
            lblVersion.Font = verFont;
            lblVersion.ForeColor = Color.FromArgb(100, 116, 139);
            lblVersion.BackColor = Color.FromArgb(241, 245, 249);
            lblVersion.Padding = new Padding(5, 1, 5, 1);
            lblVersion.Margin = new Padding(0, 4, 0, 0);
            lblVersion.Text = "v" + UpdateChecker.CurrentVersion;

            titleLeft.Controls.Add(lblTitle);
            titleLeft.Controls.Add(lblVersion);

            FlowLayoutPanel titleRight = new FlowLayoutPanel();
            titleRight.AutoSize = true;
            titleRight.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            titleRight.WrapContents = false;
            titleRight.Anchor = AnchorStyles.Right;
            titleRight.Margin = new Padding(8, 3, 0, 0);
            titleRight.Padding = new Padding(0);

            Label lblCheckStatus = new Label();
            lblCheckStatus.AutoSize = true;
            lblCheckStatus.Font = verFont;
            lblCheckStatus.ForeColor = Color.FromArgb(100, 116, 139);
            lblCheckStatus.Margin = new Padding(0, 1, 8, 0);
            lblCheckStatus.Text = string.Empty;

            LinkLabel lnkCheckUpdate = new LinkLabel();
            lnkCheckUpdate.AutoSize = true;
            lnkCheckUpdate.Font = verFont;
            lnkCheckUpdate.LinkColor = Color.FromArgb(37, 99, 235);
            lnkCheckUpdate.ActiveLinkColor = Color.FromArgb(29, 78, 216);
            lnkCheckUpdate.LinkBehavior = LinkBehavior.HoverUnderline;
            lnkCheckUpdate.Margin = new Padding(0, 1, 0, 0);
            lnkCheckUpdate.Text = "检查更新";

            titleRight.Controls.Add(lblCheckStatus);
            titleRight.Controls.Add(lnkCheckUpdate);

            titleBar.Controls.Add(titleLeft, 0, 0);
            titleBar.Controls.Add(titleRight, 1, 0);
            infoCard.Controls.Add(titleBar, 0, 0);
            infoCard.SetColumnSpan(titleBar, 2);

            Label lblIntro = new Label();
            lblIntro.AutoSize = true;
            lblIntro.ForeColor = Color.FromArgb(71, 85, 105);
            lblIntro.Text = introLines.Count > 0
                ? string.Join(Environment.NewLine, introLines.ToArray())
                : "仅支持本地电脑向 Citrix 云桌面单向传入剪贴板（文本 / 截图 / 文件）";
            lblIntro.Margin = new Padding(0, 0, 0, 10);
            infoCard.Controls.Add(lblIntro, 0, 1);
            infoCard.SetColumnSpan(lblIntro, 2);

            Label lblRepoKey = new Label();
            lblRepoKey.AutoSize = true;
            lblRepoKey.Anchor = AnchorStyles.Left;
            lblRepoKey.ForeColor = Color.FromArgb(100, 116, 139);
            lblRepoKey.Margin = new Padding(0, 2, 14, 5);
            lblRepoKey.Text = "GitHub 仓库";

            ToolTip dlgTip = new ToolTip();
            dlgTip.InitialDelay = 120;
            dlgTip.ReshowDelay = 60;
            dlgTip.AutoPopDelay = 10000;
            dlgTip.ShowAlways = true;

            Label lblDialogHint = new Label();
            lblDialogHint.AutoSize = false;
            lblDialogHint.Height = 24;
            lblDialogHint.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            lblDialogHint.TextAlign = ContentAlignment.MiddleLeft;
            lblDialogHint.AutoEllipsis = true;
            lblDialogHint.ForeColor = Color.FromArgb(22, 163, 74);
            lblDialogHint.Margin = new Padding(0, 0, 12, 0);
            lblDialogHint.Text = string.Empty;

            Action<string, bool> showDialogHint = delegate(string msg, bool isErr)
            {
                lblDialogHint.ForeColor = isErr ? Color.FromArgb(220, 38, 38) : Color.FromArgb(22, 163, 74);
                lblDialogHint.Text = msg;
                dlgTip.SetToolTip(lblDialogHint, msg);
            };

            LinkLabel lnkRepo = new LinkLabel();
            lnkRepo.AutoSize = true;
            lnkRepo.Anchor = AnchorStyles.Left;
            lnkRepo.LinkColor = Color.FromArgb(37, 99, 235);
            lnkRepo.ActiveLinkColor = Color.FromArgb(29, 78, 216);
            lnkRepo.LinkBehavior = LinkBehavior.HoverUnderline;
            lnkRepo.Margin = new Padding(0, 2, 0, 5);
            lnkRepo.Text = "github.com/yanyoo2000/citrix-clipboard-push";
            lnkRepo.LinkClicked += delegate { OpenExternalUrl(RepoUrl, showDialogHint); };
            dlgTip.SetToolTip(lnkRepo, RepoUrl);

            infoCard.Controls.Add(lblRepoKey, 0, 2);
            infoCard.Controls.Add(lnkRepo, 1, 2);

            Label lblIssuesKey = new Label();
            lblIssuesKey.AutoSize = true;
            lblIssuesKey.Anchor = AnchorStyles.Left;
            lblIssuesKey.ForeColor = Color.FromArgb(100, 116, 139);
            lblIssuesKey.Margin = new Padding(0, 2, 14, 2);
            lblIssuesKey.Text = "问题反馈";

            LinkLabel lnkIssues = new LinkLabel();
            lnkIssues.AutoSize = true;
            lnkIssues.Anchor = AnchorStyles.Left;
            lnkIssues.LinkColor = Color.FromArgb(37, 99, 235);
            lnkIssues.ActiveLinkColor = Color.FromArgb(29, 78, 216);
            lnkIssues.LinkBehavior = LinkBehavior.HoverUnderline;
            lnkIssues.Margin = new Padding(0, 2, 0, 2);
            lnkIssues.Text = "前往 GitHub Issues 提交问题或建议";
            lnkIssues.LinkClicked += delegate { OpenExternalUrl(IssuesUrl, showDialogHint); };
            dlgTip.SetToolTip(lnkIssues, IssuesUrl);

            infoCard.Controls.Add(lblIssuesKey, 0, 3);
            infoCard.Controls.Add(lnkIssues, 1, 3);

            // 新版本更新提示横幅（检测到新版本时展示，无更新时隐藏不占高度）
            TableLayoutPanel pnlUpdateBanner = new TableLayoutPanel();
            pnlUpdateBanner.Dock = DockStyle.Fill;
            pnlUpdateBanner.AutoSize = true;
            pnlUpdateBanner.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            pnlUpdateBanner.BackColor = Color.FromArgb(239, 246, 255);
            pnlUpdateBanner.Padding = new Padding(12, 8, 12, 8);
            pnlUpdateBanner.Margin = new Padding(0, 8, 0, 2);
            pnlUpdateBanner.ColumnCount = 2;
            pnlUpdateBanner.RowCount = 2;
            pnlUpdateBanner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            pnlUpdateBanner.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            pnlUpdateBanner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            pnlUpdateBanner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            pnlUpdateBanner.Visible = false;
            pnlUpdateBanner.Paint += delegate(object s, PaintEventArgs pe)
            {
                using (Pen borderPen = new Pen(Color.FromArgb(191, 219, 254), 1f))
                {
                    pe.Graphics.DrawRectangle(borderPen, 0, 0, pnlUpdateBanner.Width - 1, pnlUpdateBanner.Height - 1);
                }
            };

            Label lblUpdateHeadline = new Label();
            lblUpdateHeadline.AutoSize = true;
            lblUpdateHeadline.Anchor = AnchorStyles.Left;
            lblUpdateHeadline.Font = bannerTitleFont;
            lblUpdateHeadline.ForeColor = Color.FromArgb(30, 64, 175);
            lblUpdateHeadline.Margin = new Padding(0);
            lblUpdateHeadline.Text = string.Empty;

            string currentDownloadUrl = UpdateChecker.ReleasesPageUrl;
            LinkLabel lnkDownloadRelease = new LinkLabel();
            lnkDownloadRelease.AutoSize = true;
            lnkDownloadRelease.Anchor = AnchorStyles.Right;
            lnkDownloadRelease.Font = bannerTitleFont;
            lnkDownloadRelease.LinkColor = Color.FromArgb(37, 99, 235);
            lnkDownloadRelease.ActiveLinkColor = Color.FromArgb(29, 78, 216);
            lnkDownloadRelease.LinkBehavior = LinkBehavior.HoverUnderline;
            lnkDownloadRelease.Margin = new Padding(12, 0, 0, 0);
            lnkDownloadRelease.Text = "前往下载新版";
            lnkDownloadRelease.LinkClicked += delegate { OpenExternalUrl(currentDownloadUrl, showDialogHint); };

            Label lblReleaseNotes = new Label();
            lblReleaseNotes.AutoSize = true;
            lblReleaseNotes.ForeColor = Color.FromArgb(51, 65, 85);
            lblReleaseNotes.Margin = new Padding(0, 5, 0, 0);
            lblReleaseNotes.Visible = false;

            pnlUpdateBanner.Controls.Add(lblUpdateHeadline, 0, 0);
            pnlUpdateBanner.Controls.Add(lnkDownloadRelease, 1, 0);
            pnlUpdateBanner.Controls.Add(lblReleaseNotes, 0, 1);
            pnlUpdateBanner.SetColumnSpan(lblReleaseNotes, 2);

            infoCard.Controls.Add(pnlUpdateBanner, 0, 4);
            infoCard.SetColumnSpan(pnlUpdateBanner, 2);

            root.Controls.Add(infoCard, 0, 0);

            // 2. 中部结构化分段卡片（按章节标签页清晰切换，每页一屏清爽可读，小窗口时自动滚动）
            TableLayoutPanel guideCard = new TableLayoutPanel();
            guideCard.Dock = DockStyle.Fill;
            guideCard.BackColor = Color.White;
            guideCard.BorderStyle = BorderStyle.FixedSingle;
            guideCard.Padding = new Padding(0);
            guideCard.Margin = new Padding(0, 0, 0, 10);
            guideCard.ColumnCount = 1;
            guideCard.RowCount = 2;
            guideCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            guideCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            guideCard.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            FlowLayoutPanel tabBar = new FlowLayoutPanel();
            tabBar.Dock = DockStyle.Fill;
            tabBar.AutoSize = true;
            tabBar.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            tabBar.WrapContents = false;
            tabBar.BackColor = Color.FromArgb(248, 250, 252);
            tabBar.Padding = new Padding(12, 0, 12, 0);
            tabBar.Margin = new Padding(0);
            tabBar.Paint += delegate(object s, PaintEventArgs pe)
            {
                using (Pen borderPen = new Pen(Color.FromArgb(226, 232, 240), 1f))
                {
                    pe.Graphics.DrawLine(borderPen, 0, tabBar.Height - 1, tabBar.Width, tabBar.Height - 1);
                }
            };

            Panel pageHost = new Panel();
            pageHost.Dock = DockStyle.Fill;
            pageHost.BackColor = Color.White;
            pageHost.Margin = new Padding(0);

            Font tabFontRegular = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);
            Font tabFontActive = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            Font itemTitleFont = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            Font bodyFont = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);
            Font codeFont = new Font("Consolas", 8.5F, FontStyle.Regular);

            List<Label> tabButtons = new List<Label>();
            List<Panel> tabPages = new List<Panel>();
            List<Action> wrapUpdaters = new List<Action>();
            int activeTabIndex = 0;

            Action<int> selectTab = delegate(int index)
            {
                if (index < 0 || index >= tabPages.Count)
                {
                    return;
                }
                activeTabIndex = index;
                for (int i = 0; i < tabButtons.Count; i++)
                {
                    bool selected = (i == index);
                    tabButtons[i].Font = selected ? tabFontActive : tabFontRegular;
                    tabButtons[i].ForeColor = selected ? Color.FromArgb(29, 78, 216) : Color.FromArgb(100, 116, 139);
                    tabButtons[i].Invalidate();
                    tabPages[i].Visible = selected;
                }
                wrapUpdaters[index]();
            };

            for (int sIdx = 0; sIdx < sections.Count; sIdx++)
            {
                int capturedIdx = sIdx;
                GuideSection sec = sections[sIdx];

                Label tabBtn = new Label();
                tabBtn.AutoSize = true;
                tabBtn.Cursor = Cursors.Hand;
                tabBtn.Padding = new Padding(8, 10, 8, 10);
                tabBtn.Margin = new Padding(0, 0, 8, 0);
                tabBtn.Text = sec.Title;
                tabBtn.BackColor = Color.Transparent;
                tabBtn.Click += delegate { selectTab(capturedIdx); };
                tabBtn.MouseEnter += delegate
                {
                    if (activeTabIndex != capturedIdx)
                    {
                        tabBtn.ForeColor = Color.FromArgb(30, 41, 59);
                    }
                };
                tabBtn.MouseLeave += delegate
                {
                    if (activeTabIndex != capturedIdx)
                    {
                        tabBtn.ForeColor = Color.FromArgb(100, 116, 139);
                    }
                };
                tabBtn.Paint += delegate(object sender, PaintEventArgs pe)
                {
                    if (activeTabIndex == capturedIdx)
                    {
                        int barHeight = tabBtn.Height >= 48 ? 4 : 2;
                        using (SolidBrush br = new SolidBrush(Color.FromArgb(37, 99, 235)))
                        {
                            pe.Graphics.FillRectangle(br, 6, tabBtn.Height - barHeight, tabBtn.Width - 12, barHeight);
                        }
                    }
                };
                tabBar.Controls.Add(tabBtn);
                tabButtons.Add(tabBtn);

                Panel scrollPanel = new Panel();
                scrollPanel.Dock = DockStyle.Fill;
                scrollPanel.AutoScroll = true;
                scrollPanel.BackColor = Color.White;
                scrollPanel.Padding = new Padding(16, 12, 16, 12);
                scrollPanel.Visible = (sIdx == 0);

                TableLayoutPanel body = new TableLayoutPanel();
                body.AutoSize = true;
                body.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                body.Location = new Point(16, 12);
                body.Padding = new Padding(0, 0, 0, 14);
                body.Margin = new Padding(0);
                body.BackColor = Color.White;
                body.ColumnCount = 1;
                body.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

                List<Label> pageWrapLabels = new List<Label>();
                int rowIdx = 0;

                for (int lIdx = 0; lIdx < sec.Lines.Count; lIdx++)
                {
                    string raw = sec.Lines[lIdx];
                    string trimmed = raw.Trim();
                    bool isIndented = raw.Length > 0 && (raw[0] == ' ' || raw[0] == '\t');
                    bool isBullet = isIndented && trimmed.StartsWith("- ", StringComparison.Ordinal);
                    bool isNumbered = !isIndented && IsNumberedItemLine(trimmed);
                    bool isShortHeading = isNumbered && trimmed.Length <= 32 && (trimmed.EndsWith("：", StringComparison.Ordinal) || trimmed.EndsWith("？", StringComparison.Ordinal) || trimmed.EndsWith(":", StringComparison.Ordinal) || trimmed.EndsWith("?", StringComparison.Ordinal));
                    bool isPathLine = isIndented && (trimmed.StartsWith("C:\\", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("\\\\Client\\", StringComparison.OrdinalIgnoreCase));
                    bool isCalloutLine = !isIndented && !isNumbered && lIdx == sec.Lines.Count - 1 && lIdx > 0;

                    if (isPathLine)
                    {
                        Panel codeBox = new Panel();
                        codeBox.AutoSize = true;
                        codeBox.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                        codeBox.BackColor = Color.FromArgb(241, 245, 249);
                        codeBox.Padding = new Padding(10, 5, 10, 5);
                        codeBox.Margin = new Padding(16, 4, 0, 6);

                        Label codeLbl = new Label();
                        codeLbl.AutoSize = true;
                        codeLbl.Font = codeFont;
                        codeLbl.ForeColor = Color.FromArgb(30, 64, 175);
                        codeLbl.Text = trimmed;
                        codeLbl.Location = new Point(10, 5);
                        codeBox.Controls.Add(codeLbl);

                        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                        body.Controls.Add(codeBox, 0, rowIdx++);
                        pageWrapLabels.Add(codeLbl);
                        continue;
                    }

                    if (isCalloutLine)
                    {
                        Panel callout = new Panel();
                        callout.AutoSize = true;
                        callout.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                        callout.BackColor = Color.FromArgb(239, 246, 255);
                        callout.Padding = new Padding(12, 8, 12, 8);
                        callout.Margin = new Padding(0, 12, 0, 2);

                        Label calloutLbl = new Label();
                        calloutLbl.AutoSize = true;
                        calloutLbl.Font = bodyFont;
                        calloutLbl.ForeColor = Color.FromArgb(30, 64, 175);
                        calloutLbl.Text = trimmed;
                        calloutLbl.Location = new Point(12, 8);
                        callout.Controls.Add(calloutLbl);

                        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                        body.Controls.Add(callout, 0, rowIdx++);
                        pageWrapLabels.Add(calloutLbl);
                        continue;
                    }

                    Label lineLbl = new Label();
                    lineLbl.AutoSize = true;

                    if (isShortHeading)
                    {
                        lineLbl.Font = itemTitleFont;
                        lineLbl.ForeColor = Color.FromArgb(15, 23, 42);
                        lineLbl.Margin = new Padding(0, rowIdx == 0 ? 0 : 12, 0, 3);
                        lineLbl.Text = trimmed;
                    }
                    else if (isBullet)
                    {
                        lineLbl.Font = bodyFont;
                        lineLbl.ForeColor = Color.FromArgb(51, 65, 85);
                        lineLbl.Margin = new Padding(18, 3, 0, 2);
                        lineLbl.Text = "• " + trimmed.Substring(2);
                    }
                    else if (isIndented)
                    {
                        lineLbl.Font = bodyFont;
                        lineLbl.ForeColor = (trimmed.StartsWith("注：", StringComparison.Ordinal) || trimmed.StartsWith("（", StringComparison.Ordinal))
                            ? Color.FromArgb(100, 116, 139)
                            : Color.FromArgb(51, 65, 85);
                        lineLbl.Margin = new Padding(18, 2, 0, 2);
                        lineLbl.Text = trimmed;
                    }
                    else if (isNumbered)
                    {
                        lineLbl.Font = bodyFont;
                        lineLbl.ForeColor = Color.FromArgb(15, 23, 42);
                        lineLbl.Margin = new Padding(0, rowIdx == 0 ? 0 : 8, 0, 2);
                        lineLbl.Text = trimmed;
                    }
                    else
                    {
                        lineLbl.Font = bodyFont;
                        lineLbl.ForeColor = Color.FromArgb(51, 65, 85);
                        lineLbl.Margin = new Padding(0, rowIdx == 0 ? 0 : 6, 0, 2);
                        lineLbl.Text = trimmed;
                    }

                    body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    body.Controls.Add(lineLbl, 0, rowIdx++);
                    pageWrapLabels.Add(lineLbl);
                }

                body.RowCount = rowIdx;
                scrollPanel.Controls.Add(body);
                pageHost.Controls.Add(scrollPanel);
                tabPages.Add(scrollPanel);

                Action updater = delegate
                {
                    int padL = scrollPanel.Padding.Left;
                    int padR = scrollPanel.Padding.Right;
                    body.Location = new Point(padL, scrollPanel.Padding.Top);
                    int innerWidth = scrollPanel.ClientSize.Width - padL - padR - 4;
                    if (innerWidth < 200) innerWidth = 200;

                    body.SuspendLayout();
                    for (int i = 0; i < pageWrapLabels.Count; i++)
                    {
                        Label lb = pageWrapLabels[i];
                        Control host = lb.Parent;
                        if (host != null && host != body)
                        {
                            int boxMaxW = innerWidth - host.Margin.Left - host.Padding.Left - host.Padding.Right;
                            if (boxMaxW < 160) boxMaxW = 160;
                            lb.Location = new Point(host.Padding.Left, host.Padding.Top);
                            lb.MaximumSize = new Size(boxMaxW, 0);
                            host.MinimumSize = new Size(innerWidth - host.Margin.Left, 0);
                        }
                        else
                        {
                            int maxW = innerWidth - lb.Margin.Left;
                            if (maxW < 160) maxW = 160;
                            lb.MaximumSize = new Size(maxW, 0);
                        }
                    }
                    body.ResumeLayout(true);
                };

                scrollPanel.SizeChanged += delegate { updater(); };
                wrapUpdaters.Add(updater);
            }

            guideCard.Controls.Add(tabBar, 0, 0);
            guideCard.Controls.Add(pageHost, 0, 1);
            root.Controls.Add(guideCard, 0, 1);

            // 3. 底部提示与关闭按钮（固定）
            TableLayoutPanel footerRow = new TableLayoutPanel();
            footerRow.Dock = DockStyle.Top;
            footerRow.AutoSize = true;
            footerRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            footerRow.Margin = new Padding(0);
            footerRow.Padding = new Padding(0);
            footerRow.ColumnCount = 2;
            footerRow.RowCount = 1;
            footerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            footerRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footerRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Button btnClose = new Button();
            btnClose.AutoSize = true;
            btnClose.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            btnClose.Anchor = AnchorStyles.Right;
            btnClose.Padding = new Padding(16, 5, 16, 5);
            btnClose.Margin = new Padding(0);
            btnClose.Text = "关闭";
            btnClose.DialogResult = DialogResult.Cancel;

            footerRow.Controls.Add(lblDialogHint, 0, 0);
            footerRow.Controls.Add(btnClose, 1, 0);
            root.Controls.Add(footerRow, 0, 2);

            Action updateIntroWrap = delegate
            {
                int introW = infoCard.ClientSize.Width - infoCard.Padding.Left - infoCard.Padding.Right - 4;
                if (introW > 180)
                {
                    lblIntro.MaximumSize = new Size(introW, 0);
                    int notesW = introW - pnlUpdateBanner.Padding.Left - pnlUpdateBanner.Padding.Right - 4;
                    if (notesW > 160)
                    {
                        lblReleaseNotes.MaximumSize = new Size(notesW, 0);
                    }
                }
            };
            infoCard.SizeChanged += delegate { updateIntroWrap(); };

            Action<UpdateCheckResult, bool> renderUpdateState = delegate(UpdateCheckResult res, bool fromManualCheck)
            {
                if (res == null)
                {
                    pnlUpdateBanner.Visible = false;
                    lblCheckStatus.Text = string.Empty;
                    return;
                }
                if (!res.Success)
                {
                    pnlUpdateBanner.Visible = false;
                    if (fromManualCheck)
                    {
                        lblCheckStatus.ForeColor = Color.FromArgb(220, 38, 38);
                        lblCheckStatus.Text = res.ErrorMessage ?? "检查更新失败";
                    }
                    return;
                }

                if (onUpdateResult != null)
                {
                    onUpdateResult(res);
                }
                if (res.HasUpdate)
                {
                    lblCheckStatus.Text = string.Empty;
                    lblUpdateHeadline.Text = "发现新版本 v" + res.LatestVersion;
                    currentDownloadUrl = !string.IsNullOrEmpty(res.DownloadUrl) ? res.DownloadUrl : UpdateChecker.ReleasesPageUrl;
                    dlgTip.SetToolTip(lnkDownloadRelease, currentDownloadUrl);
                    if (!string.IsNullOrEmpty(res.ReleaseNotes))
                    {
                        lblReleaseNotes.Text = res.ReleaseNotes;
                        lblReleaseNotes.Visible = true;
                    }
                    else
                    {
                        lblReleaseNotes.Visible = false;
                    }
                    pnlUpdateBanner.Visible = true;
                    updateIntroWrap();
                    root.PerformLayout();
                }
                else
                {
                    pnlUpdateBanner.Visible = false;
                    if (fromManualCheck)
                    {
                        lblCheckStatus.ForeColor = Color.FromArgb(22, 163, 74);
                        lblCheckStatus.Text = "当前已是最新版本";
                    }
                }
            };

            bool checkingNow = false;
            lnkCheckUpdate.LinkClicked += delegate
            {
                if (checkingNow)
                {
                    return;
                }
                checkingNow = true;
                lnkCheckUpdate.Enabled = false;
                lblCheckStatus.ForeColor = Color.FromArgb(100, 116, 139);
                lblCheckStatus.Text = "正在检查更新...";

                ThreadPool.QueueUserWorkItem(delegate
                {
                    UpdateCheckResult res = UpdateChecker.CheckLatestRelease(8000);
                    if (IsDisposed || !IsHandleCreated)
                    {
                        return;
                    }
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            if (IsDisposed)
                            {
                                return;
                            }
                            checkingNow = false;
                            lnkCheckUpdate.Enabled = true;
                            renderUpdateState(res, true);
                        });
                    }
                    catch
                    {
                    }
                });
            };

            // 若后台已检测到新版本，打开弹窗时直接显示更新提示
            if (initialUpdateResult != null && initialUpdateResult.Success && initialUpdateResult.HasUpdate)
            {
                renderUpdateState(initialUpdateResult, false);
            }

            CancelButton = btnClose;
            Controls.Add(root);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(640, 610);
            MinimumSize = new Size(500, 420);
            FormClosed += delegate
            {
                dlgTip.Dispose();
                titleFont.Dispose();
                verFont.Dispose();
                bannerTitleFont.Dispose();
                tabFontRegular.Dispose();
                tabFontActive.Dispose();
                itemTitleFont.Dispose();
                bodyFont.Dispose();
                codeFont.Dispose();
            };
            Shown += delegate
            {
                updateIntroWrap();
                selectTab(0);
            };
            ResumeLayout(false);
            PerformLayout();
            updateIntroWrap();
            if (tabPages.Count > 0)
            {
                selectTab(0);
            }
        }

        private static string LoadEmbeddedUsageGuide()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream stream = asm.GetManifestResourceStream("CitrixSyncClipboard.UsageGuide.txt"))
                {
                    if (stream != null)
                    {
                        using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                        {
                            return reader.ReadToEnd();
                        }
                    }
                }
            }
            catch
            {
            }
            return string.Empty;
        }

        private static bool IsNumberedItemLine(string trimmed)
        {
            int dotIdx = trimmed.IndexOf('.');
            if (dotIdx <= 0 || dotIdx > 3 || dotIdx + 1 >= trimmed.Length || trimmed[dotIdx + 1] != ' ')
            {
                return false;
            }
            for (int i = 0; i < dotIdx; i++)
            {
                if (trimmed[i] < '0' || trimmed[i] > '9')
                {
                    return false;
                }
            }
            return true;
        }

        private static void ParseUsageGuide(string guideText, out List<string> introLines, out List<GuideSection> sections)
        {
            introLines = new List<string>();
            sections = new List<GuideSection>();
            if (string.IsNullOrEmpty(guideText))
            {
                return;
            }

            string[] rawLines = guideText.Replace("\r\n", "\n").Split('\n');
            GuideSection current = null;

            for (int i = 0; i < rawLines.Length; i++)
            {
                string raw = rawLines[i];
                string trimmed = raw.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }
                if (trimmed.Replace("=", string.Empty).Length == 0)
                {
                    continue;
                }
                if (i == 0 && trimmed.IndexOf("使用指南", StringComparison.Ordinal) >= 0)
                {
                    continue;
                }

                if (trimmed.StartsWith("【", StringComparison.Ordinal) && trimmed.EndsWith("】", StringComparison.Ordinal) && trimmed.Length > 2)
                {
                    current = new GuideSection();
                    current.Title = trimmed.Substring(1, trimmed.Length - 2);
                    sections.Add(current);
                    continue;
                }

                if (current == null)
                {
                    introLines.Add(trimmed);
                }
                else
                {
                    bool isContinuation = raw.Length >= 5
                        && raw.StartsWith("     ", StringComparison.Ordinal)
                        && !trimmed.StartsWith("- ", StringComparison.Ordinal)
                        && !trimmed.StartsWith("（", StringComparison.Ordinal)
                        && !trimmed.StartsWith("注：", StringComparison.Ordinal)
                        && current.Lines.Count > 0
                        && current.Lines[current.Lines.Count - 1].TrimStart().StartsWith("- ", StringComparison.Ordinal);

                    if (isContinuation)
                    {
                        current.Lines[current.Lines.Count - 1] = current.Lines[current.Lines.Count - 1].TrimEnd() + trimmed;
                    }
                    else
                    {
                        current.Lines.Add(raw);
                    }
                }
            }
        }

        private static void OpenExternalUrl(string url, Action<string, bool> notify)
        {
            if (NativeMethods.IsLowIntegrityProcess())
            {
                CopyUrlWithNotice(url, "受安全软件限制无法直开浏览器，已复制链接，请粘贴到浏览器打开", notify);
                return;
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(url);
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch
            {
                CopyUrlWithNotice(url, "无法自动打开浏览器，已复制链接，请粘贴到浏览器打开", notify);
            }
        }

        private static void CopyUrlWithNotice(string url, string successMessage, Action<string, bool> notify)
        {
            try
            {
                Clipboard.SetText(url);
                if (notify != null)
                {
                    notify(successMessage, false);
                }
            }
            catch
            {
                if (notify != null)
                {
                    notify("请手动访问：" + url, true);
                }
            }
        }
    }
}
