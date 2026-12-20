using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using BG3Trainer.Core;

namespace BG3Trainer
{
    // 手动添加物品：名称 + UUID，实时校验（格式 / 查重），确认后由调用方写入物品表
    public class AddItemDialog : Form
    {
        readonly ItemStore store;
        TextBox nameBox, uuidBox;
        ThemedCheckBox favBox;
        Label hint;
        Button okBtn;

        public string ItemName { get { return nameBox.Text.Trim(); } }
        public string ItemUuid { get { return ItemStore.NormalizeUuid(uuidBox.Text); } }
        public bool AddToFavorites { get { return favBox.Checked; } }


        public AddItemDialog(ItemStore store, string presetUuid, string presetName)
        {
            this.store = store;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 9f);
            Text = "添加物品";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var g = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Padding = new Padding(14, 12, 14, 12) };
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Controls.Add(g);

            var file = new Label
            {
                Text = "会追加到物品表：" + Path.GetFileName(store.FilePath), AutoSize = true, Tag = "muted",
                Margin = new Padding(0, 0, 0, 10), MaximumSize = new Size(440, 0)
            };
            g.Controls.Add(file, 0, 0); g.SetColumnSpan(file, 2);

            g.Controls.Add(new Label { Text = "物品名称", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 8, 8) }, 0, 1);
            nameBox = new TextBox { Width = 360, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 0, 0, 8) };
            g.Controls.Add(nameBox, 1, 1);

            g.Controls.Add(new Label { Text = "UUID", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 8, 8) }, 0, 2);
            uuidBox = new TextBox { Width = 360, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 0, 0, 8) };
            g.Controls.Add(uuidBox, 1, 2);

            hint = new Label { AutoSize = true, Tag = "status", Margin = new Padding(0, 0, 0, 8), MaximumSize = new Size(360, 0) };
            g.Controls.Add(hint, 1, 3);

            favBox = new ThemedCheckBox { Text = "同时加入收藏", AutoSize = true, Checked = true, Margin = new Padding(0, 0, 0, 12) };
            g.Controls.Add(favBox, 1, 4);

            var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.RightToLeft,
                                                Anchor = AnchorStyles.Right, Margin = new Padding(0), WrapContents = false };
            var cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel, Margin = new Padding(8, 0, 0, 0) };
            okBtn = new Button { Text = "添加到物品表", AutoSize = true, Margin = new Padding(0), Tag = "primary",
                                 FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false, Padding = new Padding(8, 2, 8, 2) };
            okBtn.FlatAppearance.BorderSize = 0;
            okBtn.Click += (s, e) => { if (Check(true)) DialogResult = DialogResult.OK; };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(okBtn);
            g.Controls.Add(buttons, 0, 5); g.SetColumnSpan(buttons, 2);

            AcceptButton = okBtn;
            CancelButton = cancel;

            nameBox.TextChanged += (s, e) => Check(false);
            uuidBox.TextChanged += (s, e) => { SplitPastedLine(); Check(false); };

            ResumeLayout(false);
            PerformLayout();

            if (presetName != null) nameBox.Text = presetName;
            if (presetUuid != null) uuidBox.Text = presetUuid;
            Check(false);
            Load += (s, e) => { Theme.Apply(this); Check(false); };
            Shown += (s, e) => { (nameBox.Text.Length == 0 ? nameBox : uuidBox).Focus(); };
        }

        // 在 UUID 框里粘贴了整行 "uuid=名称"：自动拆开
        bool splitting;
        void SplitPastedLine()
        {
            if (splitting) return;
            string u, n;
            if (uuidBox.Text.Contains("=") && ItemStore.TryParseLine(uuidBox.Text, out u, out n))
            {
                splitting = true;
                uuidBox.Text = u;
                if (nameBox.Text.Trim().Length == 0 && n != "(无名称)") nameBox.Text = n;
                splitting = false;
            }
            else if (!ItemStore.IsUuid(uuidBox.Text))
            {
                var found = ItemStore.ExtractUuid(uuidBox.Text);
                if (found != null && uuidBox.Text.Trim().Length > found.Length) { splitting = true; uuidBox.Text = found; splitting = false; }
            }
        }

        bool Check(bool final)
        {
            string name = nameBox.Text.Trim(), uuid = uuidBox.Text.Trim();
            string msg = null;
            bool bad = false;

            if (uuid.Length == 0) msg = "UUID 可以直接粘贴，也可以粘贴整行「uuid=名称」";
            else if (!ItemStore.IsUuid(uuid)) { msg = "UUID 格式应为 8-4-4-4-12 位十六进制，例如 e6490cc8-7f81-4aac-95e8-a58ce5e88a31"; bad = true; }
            else
            {
                var exist = store.Find(uuid);
                if (exist != null) { msg = "物品表里已有这个 UUID：" + exist.Name; bad = true; }
            }
            if (msg == null && name.Length == 0) msg = "填写物品名称后即可添加";

            bool ok = name.Length > 0 && ItemStore.IsUuid(uuid) && store.Find(uuid) == null;
            hint.Text = ok ? "可以添加" : msg;
            hint.ForeColor = bad ? Theme.P.Bad : Theme.P.Muted;
            // 软禁用：不设 Enabled=false（深色下禁用文字会变成浮雕），用配色表示不可用
            var p = Theme.P;
            okBtn.BackColor = ok ? p.Accent : p.Disabled;
            okBtn.ForeColor = ok ? Color.White : p.DisabledText;
            okBtn.FlatAppearance.MouseOverBackColor = ok ? p.AccentHover : p.Disabled;
            okBtn.FlatAppearance.MouseDownBackColor = ok ? p.AccentHover : p.Disabled;
            if (final && !ok) { hint.ForeColor = p.Bad; System.Media.SystemSounds.Beep.Play(); }
            return ok;
        }
    }
}
