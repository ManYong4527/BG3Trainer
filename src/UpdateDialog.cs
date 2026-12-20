using System;
using System.Drawing;
using System.Windows.Forms;

namespace BG3Trainer
{
    public enum UpdateChoice { Later, Skip, Install }

    // 发现新版本：显示版本号和更新内容，让用户选择「立即更新 / 跳过这个版本 / 以后再说」
    public class UpdateDialog : Form
    {
        public UpdateChoice Choice = UpdateChoice.Later;

        public UpdateDialog(UpdateInfo u)
        {
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 9f);
            Text = "发现新版本";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(460, 340);

            var g = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(14, 12, 14, 12) };
            g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            g.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(g);

            var title = new Label
            {
                Text = "BG3Trainer " + u.Tag + " 可以更新了", AutoSize = true,
                Font = new Font(Font.FontFamily, 11f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 4)
            };
            var sub = new Label
            {
                Text = "当前版本 v" + Updater.Current + "。更新会替换程序文件并自动重启，收藏和设置都会保留。",
                AutoSize = true, Tag = "muted", MaximumSize = new Size(430, 0), Margin = new Padding(0, 0, 0, 10)
            };
            var notes = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill,
                Text = string.IsNullOrWhiteSpace(u.Notes) ? "（这个版本没有写更新说明）" : u.Notes.Replace("\r\n", "\n").Replace("\n", "\r\n"),
                Margin = new Padding(0, 0, 0, 12)
            };

            var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
            var later = new Button { Text = "以后再说", AutoSize = true, Margin = new Padding(8, 0, 0, 0) };
            var skip = new Button { Text = "跳过这个版本", AutoSize = true, Margin = new Padding(8, 0, 0, 0) };
            var install = new Button
            {
                Text = "立即更新", AutoSize = true, Tag = "primary", FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false,
                Padding = new Padding(10, 2, 10, 2), Margin = new Padding(0), ForeColor = Color.White
            };
            install.FlatAppearance.BorderSize = 0;
            later.Click += (s, e) => { Choice = UpdateChoice.Later; Close(); };
            skip.Click += (s, e) => { Choice = UpdateChoice.Skip; Close(); };
            install.Click += (s, e) => { Choice = UpdateChoice.Install; Close(); };
            buttons.Controls.Add(later);
            buttons.Controls.Add(skip);
            buttons.Controls.Add(install);

            g.Controls.Add(title, 0, 0);
            g.Controls.Add(sub, 0, 1);
            g.Controls.Add(notes, 0, 2);
            g.Controls.Add(buttons, 0, 3);
            AcceptButton = install;
            CancelButton = later;
            ResumeLayout(false);
            PerformLayout();

            Load += (s, e) =>
            {
                Theme.Apply(this);
                install.BackColor = Theme.P.Accent;
                install.FlatAppearance.MouseOverBackColor = Theme.P.AccentHover;
                install.FlatAppearance.MouseDownBackColor = Theme.P.AccentHover;
            };
            Shown += (s, e) => install.Focus();
        }
    }
}
