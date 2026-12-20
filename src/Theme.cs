using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BG3Trainer
{
    public enum ThemeMode { System, Dark, Light }

    // 一套配色：所有界面颜色都从这里取，控件不写死颜色
    public class Palette
    {
        public bool IsDark;
        public Color Bg, Surface, Header, Text, Muted, Faint, Border, Button, ButtonHover, Disabled, DisabledText;
        public Color Accent, AccentHover, HeartOn, HeartOff, Ok, Busy, Bad, Idle;

        public static readonly Palette Light = new Palette
        {
            IsDark = false,
            Bg = Color.FromArgb(0xF3, 0xF3, 0xF4), Surface = Color.White, Header = Color.FromArgb(0xF7, 0xF7, 0xF8),
            Text = Color.FromArgb(0x1E, 0x1E, 0x22), Muted = Color.FromArgb(0x6B, 0x6B, 0x70), Faint = Color.FromArgb(0x8A, 0x8A, 0x90),
            Border = Color.FromArgb(0xCF, 0xCF, 0xD4), Button = Color.FromArgb(0xFB, 0xFB, 0xFC), ButtonHover = Color.FromArgb(0xE9, 0xE6, 0xF0),
            Disabled = Color.FromArgb(0xE4, 0xE4, 0xE7), DisabledText = Color.FromArgb(0xA0, 0xA0, 0xA6),
            Accent = Color.FromArgb(0x5B, 0x3A, 0x8E), AccentHover = Color.FromArgb(0x4A, 0x2E, 0x76),
            HeartOn = Color.FromArgb(0x6A, 0x3D, 0xB8), HeartOff = Color.FromArgb(0xB4, 0xB4, 0xBC),
            Ok = Color.FromArgb(0x16, 0x8C, 0x48), Busy = Color.FromArgb(0xB8, 0x78, 0x00), Bad = Color.FromArgb(0xC0, 0x30, 0x30), Idle = Color.FromArgb(0x78, 0x78, 0x7E),
        };

        public static readonly Palette Dark = new Palette
        {
            IsDark = true,
            Bg = Color.FromArgb(0x1E, 0x1E, 0x22), Surface = Color.FromArgb(0x26, 0x26, 0x2B), Header = Color.FromArgb(0x2D, 0x2D, 0x33),
            Text = Color.FromArgb(0xE6, 0xE6, 0xEA), Muted = Color.FromArgb(0xA3, 0xA3, 0xAC), Faint = Color.FromArgb(0x80, 0x80, 0x8A),
            Border = Color.FromArgb(0x3C, 0x3C, 0x44), Button = Color.FromArgb(0x2E, 0x2E, 0x35), ButtonHover = Color.FromArgb(0x3B, 0x36, 0x4A),
            Disabled = Color.FromArgb(0x2A, 0x2A, 0x30), DisabledText = Color.FromArgb(0x68, 0x68, 0x72),
            Accent = Color.FromArgb(0x7A, 0x58, 0xC0), AccentHover = Color.FromArgb(0x8B, 0x6B, 0xD0),
            // 深色下心形用亮淡紫，和 #26262B 背景对比度约 9:1；空心的描边也提亮，免得找不到
            HeartOn = Color.FromArgb(0xC4, 0xA6, 0xFF), HeartOff = Color.FromArgb(0x70, 0x70, 0x7C),
            Ok = Color.FromArgb(0x4C, 0xC3, 0x8A), Busy = Color.FromArgb(0xE2, 0xA8, 0x3E), Bad = Color.FromArgb(0xF0, 0x6E, 0x6E), Idle = Color.FromArgb(0x8E, 0x8E, 0x98),
        };
    }

    public static class Theme
    {
        public static ThemeMode Mode = ThemeMode.System;
        public static Palette P = Palette.Light;
        public static event Action Changed = delegate { };

        static string FilePath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BG3Trainer", "theme.txt"); } }

        public static void Init()
        {
            try { Mode = (ThemeMode)Enum.Parse(typeof(ThemeMode), File.ReadAllText(FilePath).Trim(), true); } catch { }
            P = Resolve();
            try
            {
                SystemEvents.UserPreferenceChanged += (s, e) =>
                {
                    if (Mode != ThemeMode.System) return;
                    var np = Resolve();
                    if (np != P) { P = np; Changed(); }
                };
            }
            catch { }
        }

        public static void Cycle()
        {
            Set(Mode == ThemeMode.System ? ThemeMode.Dark : Mode == ThemeMode.Dark ? ThemeMode.Light : ThemeMode.System);
        }

        public static void Set(ThemeMode m)
        {
            Mode = m;
            try { Directory.CreateDirectory(Path.GetDirectoryName(FilePath)); File.WriteAllText(FilePath, Mode.ToString()); } catch { }
            P = Resolve();
            Changed();
        }

        public static string ModeName
        {
            get { return Mode == ThemeMode.System ? "跟随系统" : Mode == ThemeMode.Dark ? "深色" : "浅色"; }
        }

        static Palette Resolve()
        {
            if (Mode == ThemeMode.Dark) return Palette.Dark;
            if (Mode == ThemeMode.Light) return Palette.Light;
            return SystemPrefersDark() ? Palette.Dark : Palette.Light;
        }

        static bool SystemPrefersDark()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    var v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    return v is int && (int)v == 0;
                }
            }
            catch { return false; }
        }

        // ------------------------------------------------------------------ 应用到控件树
        // 角色用 Tag 标记："muted" 次要文字、"faint" 更淡、"status" 状态（由调用方上色）、
        // "hint" 列表空状态、"primary" 主按钮、"log" 日志
        public static void Apply(Control root)
        {
            var p = P;
            if (root is Form) { root.BackColor = p.Bg; root.ForeColor = p.Text; DarkTitleBar((Form)root, p.IsDark); }
            foreach (Control c in root.Controls) ApplyOne(c, p);
        }

        static void ApplyOne(Control c, Palette p)
        {
            string role = c.Tag as string;

            if (c is TableLayoutPanel || c is FlowLayoutPanel || c is Panel)
            {
                c.BackColor = p.Bg;
            }
            else if (c is Label)
            {
                if (role == "hint") { c.BackColor = p.Surface; c.ForeColor = p.Faint; }
                else
                {
                    c.BackColor = Color.Transparent;
                    if (role == "muted") c.ForeColor = p.Muted;
                    else if (role == "faint") c.ForeColor = p.Faint;
                    else if (role != "status") c.ForeColor = p.Text;
                }
            }
            else if (c is TextBox)
            {
                var tb = (TextBox)c;
                tb.BorderStyle = BorderStyle.FixedSingle;
                tb.BackColor = p.Surface;
                tb.ForeColor = role == "log" ? p.Muted : p.Text;
                if (tb.Multiline) ScrollbarTheme(tb, p.IsDark);
            }
            else if (c is NumericUpDown)
            {
                var n = (NumericUpDown)c;
                n.BorderStyle = BorderStyle.FixedSingle;
                n.BackColor = p.Surface;
                n.ForeColor = p.Text;
                foreach (Control sub in n.Controls) { sub.BackColor = p.Surface; sub.ForeColor = p.Text; ScrollbarTheme(sub, p.IsDark); }
            }
            else if (c is Button)
            {
                var b = (Button)c;
                if (role == "primary") { /* 主按钮由调用方根据可用状态上色 */ }
                else
                {
                    b.FlatStyle = FlatStyle.Flat;
                    b.UseVisualStyleBackColor = false;
                    b.BackColor = p.Button;
                    b.ForeColor = p.Text;
                    b.FlatAppearance.BorderColor = p.Border;
                    b.FlatAppearance.BorderSize = 1;
                    b.FlatAppearance.MouseOverBackColor = p.ButtonHover;
                    b.FlatAppearance.MouseDownBackColor = p.ButtonHover;
                }
            }
            else if (c is ThemedCheckBox)
            {
                c.ForeColor = p.Text;
                c.Invalidate();
            }
            else if (c is CheckBox)
            {
                var cb = (CheckBox)c;
                cb.ForeColor = p.Text;
                cb.BackColor = Color.Transparent;
                cb.FlatStyle = p.IsDark ? FlatStyle.Flat : FlatStyle.Standard;
                cb.FlatAppearance.BorderColor = p.Muted;
                cb.FlatAppearance.CheckedBackColor = p.Surface;
            }
            else if (c is ListView)
            {
                var lv = (ListView)c;
                lv.BackColor = p.Surface;
                lv.ForeColor = p.Text;
                lv.BorderStyle = BorderStyle.FixedSingle;
                ScrollbarTheme(lv, p.IsDark);
                HeaderTheme(lv, p.IsDark);
            }

            if (c is ToolStrip) ThemeToolStrip((ToolStrip)c, p);
            if (c.ContextMenuStrip != null) ThemeToolStrip(c.ContextMenuStrip, p);

            foreach (Control child in c.Controls) ApplyOne(child, p);
        }

        // 表头自绘（深浅色都用同一套绘制，保证和列表一致）
        public static void HookHeader(ListView lv)
        {
            lv.OwnerDraw = true;
            lv.DrawItem += (s, e) => e.DrawDefault = true;
            lv.DrawSubItem += (s, e) => e.DrawDefault = true;
            lv.DrawColumnHeader += (s, e) =>
            {
                var p = P;
                using (var bg = new SolidBrush(p.Header)) e.Graphics.FillRectangle(bg, e.Bounds);
                using (var pen = new Pen(p.Border))
                {
                    e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                    if (e.ColumnIndex > 0) e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Top + 4, e.Bounds.Left, e.Bounds.Bottom - 5);
                }
                var r = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, e.Bounds.Width - 8, e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, lv.Font, r, p.Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            };
        }

        // ------------------------------------------------------------------ Win32：深色标题栏 / 滚动条 / 表头
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        public static void DarkTitleBar(Form f, bool dark)
        {
            if (!f.IsHandleCreated) return;
            try
            {
                int v = dark ? 1 : 0;
                if (DwmSetWindowAttribute(f.Handle, 20, ref v, 4) != 0)       // Win10 20H1+ / Win11
                    DwmSetWindowAttribute(f.Handle, 19, ref v, 4);            // Win10 1809–1909
            }
            catch { }
        }

        static void ScrollbarTheme(Control c, bool dark)
        {
            if (!c.IsHandleCreated) return;
            try { SetWindowTheme(c.Handle, dark ? "DarkMode_Explorer" : "Explorer", null); } catch { }
        }

        static void HeaderTheme(ListView lv, bool dark)
        {
            if (!lv.IsHandleCreated) return;
            try
            {
                var hdr = SendMessage(lv.Handle, 0x101F /* LVM_GETHEADER */, IntPtr.Zero, IntPtr.Zero);
                if (hdr != IntPtr.Zero) SetWindowTheme(hdr, dark ? "DarkMode_ItemsView" : "ItemsView", null);
            }
            catch { }
        }

        public static ToolStripRenderer MenuRendererFor(Palette p) { return new MenuRenderer(p); }

        // 悬浮提示跟随主题（自绘）
        public static void HookToolTip(ToolTip tt)
        {
            tt.OwnerDraw = true;
            tt.Draw += (s, e) =>
            {
                var p = P;
                using (var bg = new SolidBrush(p.IsDark ? p.Header : Color.FromArgb(0xFF, 0xFF, 0xFF))) e.Graphics.FillRectangle(bg, e.Bounds);
                using (var pen = new Pen(p.Border)) e.Graphics.DrawRectangle(pen, new Rectangle(e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 1, e.Bounds.Height - 1));
                TextRenderer.DrawText(e.Graphics, e.ToolTipText, e.Font, e.Bounds, p.Text,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
            };
        }

        // 菜单栏 / 右键菜单及其所有子菜单（子菜单不会继承渲染器，要逐级设置）
        public static void ThemeToolStrip(ToolStrip ts, Palette p)
        {
            ts.Renderer = new MenuRenderer(p);
            ts.BackColor = ts is MenuStrip ? p.Bg : p.Surface;
            ts.ForeColor = p.Text;
            foreach (ToolStripItem item in ts.Items)
            {
                var mi = item as ToolStripMenuItem;
                if (mi != null && mi.HasDropDownItems) ThemeToolStrip(mi.DropDown, p);
            }
        }

        // ------------------------------------------------------------------ 右键菜单
        class MenuRenderer : ToolStripProfessionalRenderer
        {
            readonly Palette p;
            public MenuRenderer(Palette p) : base(new Colors(p)) { this.p = p; RoundedEdges = false; }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? p.Text : p.DisabledText;
                base.OnRenderItemText(e);
            }
            // 菜单项背景自己画：不依赖各运行时对配色表的支持程度
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                var it = e.Item;
                if (!it.Enabled || (!it.Selected && !it.Pressed)) return;
                var r = it.IsOnDropDown ? new Rectangle(3, 1, it.Width - 5, it.Height - 2) : new Rectangle(0, 0, it.Width, it.Height);
                using (var b = new SolidBrush(it.Pressed && !it.IsOnDropDown ? p.Surface : p.ButtonHover))
                    e.Graphics.FillRectangle(b, r);
            }
            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor = p.Muted;
                base.OnRenderArrow(e);
            }
        }

        class Colors : ProfessionalColorTable
        {
            readonly Palette p;
            public Colors(Palette p) { this.p = p; UseSystemColors = false; }
            public override Color ToolStripDropDownBackground { get { return p.Surface; } }
            public override Color MenuStripGradientBegin { get { return p.Bg; } }
            public override Color MenuStripGradientEnd { get { return p.Bg; } }
            public override Color MenuItemSelectedGradientBegin { get { return p.ButtonHover; } }
            public override Color MenuItemSelectedGradientEnd { get { return p.ButtonHover; } }
            public override Color MenuItemPressedGradientBegin { get { return p.Surface; } }
            public override Color MenuItemPressedGradientMiddle { get { return p.Surface; } }
            public override Color MenuItemPressedGradientEnd { get { return p.Surface; } }
            public override Color CheckBackground { get { return p.ButtonHover; } }
            public override Color CheckSelectedBackground { get { return p.ButtonHover; } }
            public override Color CheckPressedBackground { get { return p.ButtonHover; } }
            public override Color ToolStripBorder { get { return p.Bg; } }
            public override Color ImageMarginGradientBegin { get { return p.Surface; } }
            public override Color ImageMarginGradientMiddle { get { return p.Surface; } }
            public override Color ImageMarginGradientEnd { get { return p.Surface; } }
            public override Color MenuBorder { get { return p.Border; } }
            public override Color MenuItemBorder { get { return p.ButtonHover; } }
            public override Color MenuItemSelected { get { return p.ButtonHover; } }
            public override Color SeparatorDark { get { return p.Border; } }
            public override Color SeparatorLight { get { return p.Border; } }
        }
    }
}

namespace BG3Trainer
{
    // 自绘复选框：系统复选框在深色下是白底方块、勾看不清。
    // 未勾选：表面色底 + 清晰描边；勾选：强调色底 + 白色对勾。深浅主题通用。
    public class ThemedCheckBox : CheckBox
    {
        bool hover;

        public ThemedCheckBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoSize = true;
            Cursor = Cursors.Hand;
        }

        int BoxSize { get { return Math.Max(12, (int)Math.Round(Font.Height * 0.78)); } }
        int GapPx { get { return Math.Max(4, Font.Height / 3); } }

        public override Size GetPreferredSize(Size proposed)
        {
            var t = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPrefix);
            return new Size(BoxSize + GapPx + t.Width + 2, Math.Max(BoxSize, t.Height) + 4);
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); if (AutoSize) Size = GetPreferredSize(Size.Empty); Invalidate(); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); if (AutoSize) Size = GetPreferredSize(Size.Empty); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var p = Theme.P;
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : p.Bg);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            int box = BoxSize;
            var r = new RectangleF(1.5f, (Height - box) / 2f, box - 2f, box - 2f);
            float rad = Math.Max(2f, box / 5f);
            using (var path = Rounded(r, rad))
            {
                if (Checked)
                {
                    using (var b = new SolidBrush(Enabled ? p.Accent : p.Disabled)) g.FillPath(b, path);
                    float w = r.Width, h = r.Height;
                    var pts = new[] { new PointF(r.X + w * 0.22f, r.Y + h * 0.52f), new PointF(r.X + w * 0.42f, r.Y + h * 0.72f), new PointF(r.X + w * 0.78f, r.Y + h * 0.30f) };
                    using (var pen = new Pen(Color.White, Math.Max(1.6f, box / 7f)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round })
                        g.DrawLines(pen, pts);
                }
                else
                {
                    using (var b = new SolidBrush(p.Surface)) g.FillPath(b, path);
                    using (var pen = new Pen(hover ? p.Text : p.Muted, Math.Max(1.2f, box / 12f))) g.DrawPath(pen, path);
                }
            }

            var textRect = new Rectangle(box + GapPx, 0, Width - box - GapPx, Height);
            TextRenderer.DrawText(g, Text, Font, textRect, Enabled ? p.Text : p.DisabledText,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, new Rectangle(textRect.X - 2, 1, Math.Min(textRect.Width, TextRenderer.MeasureText(Text, Font).Width) + 4, Height - 2));
        }

        static System.Drawing.Drawing2D.GraphicsPath Rounded(RectangleF r, float rad)
        {
            var gp = new System.Drawing.Drawing2D.GraphicsPath();
            float d = rad * 2;
            gp.AddArc(r.X, r.Y, d, d, 180, 90);
            gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            gp.CloseFigure();
            return gp;
        }
    }
}
