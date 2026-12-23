using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.Windows.Forms;

namespace CitrixSyncClipboard
{
    internal sealed class AutoStartGuideDialog : Form
    {
        public AutoStartGuideDialog(Icon icon, bool wantEnable, Action onStatusChanged, Action<string> onCompletedLog)
        {
            SuspendLayout();
            Text = wantEnable ? "设置开机自动启动" : "取消开机自动启动";
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);
            BackColor = Color.FromArgb(245, 247, 250);
            ForeColor = Color.FromArgb(30, 36, 48);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            Icon = icon;

            Font stepTitleFont = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
            Font btnFont = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            Font statusDoneFont = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
            List<Label> wrapLabels = new List<Label>();

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(16, 14, 16, 12);
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            Label lblIntro = new Label();
            lblIntro.AutoSize = true;
            lblIntro.ForeColor = Color.FromArgb(71, 85, 105);
            lblIntro.Margin = new Padding(0, 0, 0, 10);
            lblIntro.Text = wantEnable
                ? "当前电脑的安全软件限制了程序自动设置开机自启，只需按下面 2 步复制粘贴即可："
                : "当前电脑的安全软件限制了程序自动取消开机自启，请按下面 2 步移除快捷方式：";
            wrapLabels.Add(lblIntro);
            root.Controls.Add(lblIntro, 0, 0);

            // 第 1 步卡片：一键复制 shell:startup
            TableLayoutPanel step1Card = new TableLayoutPanel();
            step1Card.Dock = DockStyle.Fill;
            step1Card.AutoSize = true;
            step1Card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            step1Card.BackColor = Color.White;
            step1Card.BorderStyle = BorderStyle.FixedSingle;
            step1Card.Padding = new Padding(14, 12, 14, 12);
            step1Card.Margin = new Padding(0, 0, 0, 10);
            step1Card.ColumnCount = 1;
            step1Card.RowCount = 3;
            step1Card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            step1Card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            step1Card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            step1Card.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label lblStep1Title = new Label();
            lblStep1Title.AutoSize = true;
            lblStep1Title.Font = stepTitleFont;
            lblStep1Title.ForeColor = Color.FromArgb(15, 23, 42);
            lblStep1Title.Margin = new Padding(0, 0, 0, 4);
            lblStep1Title.Text = "第 1 步：打开系统的「启动」文件夹";

            Label lblStep1Desc = new Label();
            lblStep1Desc.AutoSize = true;
            lblStep1Desc.ForeColor = Color.FromArgb(71, 85, 105);
            lblStep1Desc.Margin = new Padding(0, 0, 0, 10);
            lblStep1Desc.Text = "点击下方按钮复制命令 → 按键盘 Win + R → 按 Ctrl + V 粘贴 → 按回车。";
            wrapLabels.Add(lblStep1Desc);

            FlowLayoutPanel step1ActionRow = new FlowLayoutPanel();
            step1ActionRow.AutoSize = true;
            step1ActionRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            step1ActionRow.WrapContents = false;
            step1ActionRow.Margin = new Padding(0);

            Button btnCopyCmd = new Button();
            btnCopyCmd.AutoSize = true;
            btnCopyCmd.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            btnCopyCmd.FlatStyle = FlatStyle.Flat;
            btnCopyCmd.FlatAppearance.BorderSize = 0;
            btnCopyCmd.BackColor = Color.FromArgb(37, 99, 235);
            btnCopyCmd.ForeColor = Color.White;
            btnCopyCmd.Font = btnFont;
            btnCopyCmd.Cursor = Cursors.Hand;
            btnCopyCmd.Padding = new Padding(12, 5, 12, 5);
            btnCopyCmd.Margin = new Padding(0, 0, 10, 0);
            btnCopyCmd.Text = "复制打开命令";

            Label lblStep1Hint = new Label();
            lblStep1Hint.AutoSize = true;
            lblStep1Hint.Anchor = AnchorStyles.Left;
            lblStep1Hint.ForeColor = Color.FromArgb(148, 163, 184);
            lblStep1Hint.Margin = new Padding(0);
            lblStep1Hint.Text = "将复制：shell:startup";

            btnCopyCmd.Click += delegate
            {
                try
                {
                    Clipboard.SetText("shell:startup");
                    lblStep1Hint.ForeColor = Color.FromArgb(22, 163, 74);
                    lblStep1Hint.Text = "已复制！请按 Win + R → Ctrl + V → 回车";
                }
                catch (Exception ex)
                {
                    lblStep1Hint.ForeColor = Color.FromArgb(220, 38, 38);
                    lblStep1Hint.Text = "复制失败：" + ex.Message;
                }
            };

            step1ActionRow.Controls.Add(btnCopyCmd);
            step1ActionRow.Controls.Add(lblStep1Hint);
            step1Card.Controls.Add(lblStep1Title, 0, 0);
            step1Card.Controls.Add(lblStep1Desc, 0, 1);
            step1Card.Controls.Add(step1ActionRow, 0, 2);
            root.Controls.Add(step1Card, 0, 1);

            // 第 2 步卡片：一键复制生成好的快捷方式（或提示删除）
            TableLayoutPanel step2Card = new TableLayoutPanel();
            step2Card.Dock = DockStyle.Fill;
            step2Card.AutoSize = true;
            step2Card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            step2Card.BackColor = Color.White;
            step2Card.BorderStyle = BorderStyle.FixedSingle;
            step2Card.Padding = new Padding(14, 12, 14, 12);
            step2Card.Margin = new Padding(0, 0, 0, 10);
            step2Card.ColumnCount = 1;
            step2Card.RowCount = wantEnable ? 3 : 2;
            step2Card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            step2Card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            step2Card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            if (wantEnable)
            {
                step2Card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            }

            Label lblStep2Title = new Label();
            lblStep2Title.AutoSize = true;
            lblStep2Title.Font = stepTitleFont;
            lblStep2Title.ForeColor = Color.FromArgb(15, 23, 42);
            lblStep2Title.Margin = new Padding(0, 0, 0, 4);
            lblStep2Title.Text = wantEnable ? "第 2 步：把快捷方式粘贴进去" : "第 2 步：删除快捷方式";

            Label lblStep2Desc = new Label();
            lblStep2Desc.AutoSize = true;
            lblStep2Desc.ForeColor = Color.FromArgb(71, 85, 105);
            lblStep2Desc.Margin = new Padding(0, 0, 0, wantEnable ? 10 : 2);
            lblStep2Desc.Text = wantEnable
                ? "点击下方按钮复制程序已准备好的快捷方式，切回刚才打开的「启动」文件夹空白处，按 Ctrl + V 粘贴即可。"
                : "在刚才打开的「启动」文件夹中，找到「剪贴板传入云桌面」并将其删除即可。";
            wrapLabels.Add(lblStep2Desc);

            step2Card.Controls.Add(lblStep2Title, 0, 0);
            step2Card.Controls.Add(lblStep2Desc, 0, 1);

            if (wantEnable)
            {
                FlowLayoutPanel step2ActionRow = new FlowLayoutPanel();
                step2ActionRow.AutoSize = true;
                step2ActionRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                step2ActionRow.WrapContents = false;
                step2ActionRow.Margin = new Padding(0);

                Button btnCopyShortcut = new Button();
                btnCopyShortcut.AutoSize = true;
                btnCopyShortcut.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                btnCopyShortcut.FlatStyle = FlatStyle.Flat;
                btnCopyShortcut.FlatAppearance.BorderSize = 0;
                btnCopyShortcut.BackColor = Color.FromArgb(37, 99, 235);
                btnCopyShortcut.ForeColor = Color.White;
                btnCopyShortcut.Font = btnFont;
                btnCopyShortcut.Cursor = Cursors.Hand;
                btnCopyShortcut.Padding = new Padding(12, 5, 12, 5);
                btnCopyShortcut.Margin = new Padding(0, 0, 10, 0);
                btnCopyShortcut.Text = "复制开机快捷方式";

                Label lblStep2Hint = new Label();
                lblStep2Hint.AutoSize = true;
                lblStep2Hint.Anchor = AnchorStyles.Left;
                lblStep2Hint.ForeColor = Color.FromArgb(148, 163, 184);
                lblStep2Hint.Margin = new Padding(0);
                lblStep2Hint.Text = "无需手动创建，已设好最小化启动";

                btnCopyShortcut.Click += delegate
                {
                    try
                    {
                        string targetFile;
                        try
                        {
                            targetFile = StartupHelper.PrepareLocalShortcut(Application.ExecutablePath);
                        }
                        catch
                        {
                            targetFile = Application.ExecutablePath;
                        }

                        StringCollection files = new StringCollection();
                        files.Add(targetFile);
                        Clipboard.SetFileDropList(files);
                        lblStep2Hint.ForeColor = Color.FromArgb(22, 163, 74);
                        lblStep2Hint.Text = "已复制！切回「启动」文件夹按 Ctrl + V 粘贴";
                    }
                    catch (Exception ex)
                    {
                        lblStep2Hint.ForeColor = Color.FromArgb(220, 38, 38);
                        lblStep2Hint.Text = "复制失败：" + ex.Message;
                    }
                };

                step2ActionRow.Controls.Add(btnCopyShortcut);
                step2ActionRow.Controls.Add(lblStep2Hint);
                step2Card.Controls.Add(step2ActionRow, 0, 2);
            }

            root.Controls.Add(step2Card, 0, 2);

            // 底部实时检测状态与关闭按钮
            TableLayoutPanel footerRow = new TableLayoutPanel();
            footerRow.Dock = DockStyle.Bottom;
            footerRow.AutoSize = true;
            footerRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            footerRow.Margin = new Padding(0);
            footerRow.Padding = new Padding(0);
            footerRow.ColumnCount = 2;
            footerRow.RowCount = 1;
            footerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            footerRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footerRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label lblDetectStatus = new Label();
            lblDetectStatus.AutoSize = false;
            lblDetectStatus.Height = 24;
            lblDetectStatus.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            lblDetectStatus.TextAlign = ContentAlignment.MiddleLeft;
            lblDetectStatus.AutoEllipsis = true;
            lblDetectStatus.ForeColor = Color.FromArgb(100, 116, 139);
            lblDetectStatus.Margin = new Padding(0, 0, 12, 0);
            lblDetectStatus.Text = wantEnable ? "等待粘贴到「启动」文件夹..." : "等待从「启动」文件夹删除...";

            Button btnClose = new Button();
            btnClose.AutoSize = true;
            btnClose.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            btnClose.Anchor = AnchorStyles.Right;
            btnClose.Padding = new Padding(16, 5, 16, 5);
            btnClose.Margin = new Padding(0);
            btnClose.Text = "关闭";
            btnClose.DialogResult = DialogResult.Cancel;

            footerRow.Controls.Add(lblDetectStatus, 0, 0);
            footerRow.Controls.Add(btnClose, 1, 0);
            root.Controls.Add(footerRow, 0, 3);

            bool completedLogged = false;
            System.Windows.Forms.Timer pollTimer = new System.Windows.Forms.Timer();
            pollTimer.Interval = 800;
            pollTimer.Tick += delegate
            {
                bool currentEnabled = StartupHelper.IsEnabled();
                if (currentEnabled == wantEnable)
                {
                    lblDetectStatus.Font = statusDoneFont;
                    lblDetectStatus.ForeColor = Color.FromArgb(22, 163, 74);
                    lblDetectStatus.Text = wantEnable
                        ? "已检测到快捷方式，开机自动启动已生效！"
                        : "已移除快捷方式，开机自动启动已关闭！";
                    btnClose.Text = "完成";
                    if (onStatusChanged != null)
                    {
                        onStatusChanged();
                    }
                    if (!completedLogged)
                    {
                        completedLogged = true;
                        if (onCompletedLog != null)
                        {
                            onCompletedLog(wantEnable
                                ? "已通过系统「启动」文件夹开启开机自动启动"
                                : "已移除系统「启动」文件夹快捷方式，开机自启已关闭");
                        }
                    }
                }
            };
            pollTimer.Start();

            Action updateWrapWidth = delegate
            {
                int w = root.ClientSize.Width - root.Padding.Left - root.Padding.Right - 4;
                if (w < 260) w = 260;
                lblIntro.MaximumSize = new Size(w, 0);
                int cardInnerW = w - 34;
                if (cardInnerW < 220) cardInnerW = 220;
                for (int i = 1; i < wrapLabels.Count; i++)
                {
                    wrapLabels[i].MaximumSize = new Size(cardInnerW, 0);
                }
            };

            CancelButton = btnClose;
            Controls.Add(root);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(560, wantEnable ? 345 : 290);
            Shown += delegate { updateWrapWidth(); };
            FormClosed += delegate
            {
                pollTimer.Stop();
                pollTimer.Dispose();
                stepTitleFont.Dispose();
                btnFont.Dispose();
                statusDoneFont.Dispose();
                if (onStatusChanged != null)
                {
                    onStatusChanged();
                }
            };
            ResumeLayout(false);
            PerformLayout();
            updateWrapWidth();
        }
    }
}
