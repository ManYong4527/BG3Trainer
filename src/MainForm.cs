using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using BG3Trainer.Core;

namespace BG3Trainer
{
    public class MainForm : Form
    {
        // ---------------- 状态
        ItemStore store;
        List<Item> AllItems { get { return store != null ? store.All : new List<Item>(); } }
        List<Item> view = new List<Item>();
        Game game;
        volatile bool busy;
        readonly BlockingCollection<Action> work = new BlockingCollection<Action>();
        Thread worker;

        // ---------------- 控件
        Label statusText, countLabel, selLabel;
        Button spawnBtn, plusBtn;
        MenuStrip menuBar;
        ThemedCheckBox favOnly;
        TextBox search, logBox;
        ListView list;
        NumericUpDown qty;
        System.Windows.Forms.Timer tick, searchDelay;

        enum St { Idle, Busy, Ok, Bad }
        St lastSt = St.Idle; string lastStatus = "正在查找游戏…";
        ToolTip tips;

        public MainForm()
        {
            SuspendLayout();
            // 以 96 DPI 为设计基准，运行时按屏幕 DPI 等比缩放
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "博德之门3 修改器 v" + Updater.Current;
            Font = new Font("Microsoft YaHei UI", 9f);
            ClientSize = new Size(780, 640);
            MinimumSize = new Size(600, 460);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            BuildUi();
            ResumeLayout(false);
            PerformLayout();

            worker = new Thread(WorkerLoop) { IsBackground = true, Name = "game" };
            worker.Start();

            tick = new System.Windows.Forms.Timer { Interval = 2000 };
            tick.Tick += (s, e) => { if (!busy && work.Count == 0) Post(Poll); };
            searchDelay = new System.Windows.Forms.Timer { Interval = 180 };
            searchDelay.Tick += (s, e) => { searchDelay.Stop(); Refilter(); };

            Action onTheme = () => UI(ApplyTheme);
            Theme.Changed += onTheme;
            FormClosed += (s, e) => Theme.Changed -= onTheme;
            Load += (s, e) =>
            {
                Updater.CleanupOld();
                ApplyTheme(); LogDpi(); Favorites.Load(); LoadItems(null); tick.Start(); Post(Poll); search.Focus();
                // 启动 4 秒后在后台检查一次更新（网络不可用或失败时不打扰）
                var t = new System.Windows.Forms.Timer { Interval = 4000 };
                t.Tick += (s2, e2) => { t.Stop(); t.Dispose(); if (Updater.AutoCheck) CheckForUpdates(false); };
                t.Start();
            };
            FormClosing += (s, e) => { tick.Stop(); work.CompleteAdding(); worker.Join(3000); if (game != null) game.Dispose(); };
            KeyDown += OnKey;
        }

        // =====================================================================
        // 界面
        // =====================================================================
        // ---- 设计令牌：间距 / 颜色 / 字号（均为 96 DPI 下的值，运行时自动按 DPI 缩放）
        const int Gap = 8;          // 同一行内控件间距
        const int RowGap = 10;      // 行与行之间
        // 颜色全部来自 Theme.P（浅色 / 深色两套配色，见 Theme.cs）
        bool hoverHeart;
        ImageList hearts; int heartSize; bool heartDark;

        // 顶部是传统菜单栏（文件 / 游戏 / 视图 / 帮助），下面是单一网格：
        //  c0 auto | c1 auto | c2 auto | c3 填充(100%) | c4 auto | c5 auto | c6 auto
        //  （自动宽度的列里不放跨列的自动大小控件：WinForms 不会给它分配宽度）
        //  [● 状态文字 ──────────────────────────────────────────────────────────]
        //  [搜索框 ─────────────────────────────────][+][只看收藏(N)][  共 N 个  ]
        //  [♥][物品][UUID] 列表 ──────────────────────────────────────────────────
        //  [数量][  1 ▲▼][1 5 10 50 99][已选 N 个 ──────][      生成到背包       ]
        //  [日志 ─────────────────────────────────────────────────────────────────]
        // 不嵌套自动大小的面板 → 宽度一定跟随窗口；
        // 不写死上下边距，交给单元格垂直居中 → 任何 DPI 下标签与输入框都对齐。
        void BuildUi()
        {
            var g = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 7, RowCount = 5, Padding = new Padding(12, 10, 12, 12) };
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // 状态
            g.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // 搜索
            g.RowStyles.Add(new RowStyle(SizeType.Percent, 76));     // 列表
            g.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // 操作
            g.RowStyles.Add(new RowStyle(SizeType.Percent, 24));     // 日志
            Controls.Add(g);
            tips = new ToolTip { AutoPopDelay = 8000, InitialDelay = 500 };
            Theme.HookToolTip(tips);
            BuildMenuBar();          // 菜单栏后加入，停靠在最上方

            // ---------------- 第 0 行：状态
            // 状态：圆点和文字放在同一个标签里；不自动调整大小、左右锚定，避免跨列时撑宽其它列
            statusText = new Label { Text = "●  正在查找游戏…", AutoSize = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft,
                                     Anchor = AnchorStyles.Left | AnchorStyles.Right, Tag = "status",
                                     Font = new Font(Font.FontFamily, 10f, FontStyle.Bold), Margin = new Padding(0, 0, Gap, RowGap) };
            statusText.Height = TextRenderer.MeasureText("●Ag", statusText.Font).Height + 8;
            statusText.Click += (s, e) => { if (statusActionable && !busy) Post(() => Register(true)); };
            g.Controls.Add(statusText, 0, 0); g.SetColumnSpan(statusText, 7);

            // ---------------- 第 1 行：搜索
            search = new TextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right, Font = new Font(Font.FontFamily, 11f),
                                   Margin = new Padding(0, 0, Gap, Gap) };
            search.TextChanged += (s, e) => { searchDelay.Stop(); searchDelay.Start(); };
            search.KeyDown += (s, e) =>
            {
                if ((e.KeyCode == Keys.Enter || e.KeyCode == Keys.Down) && view.Count > 0)
                {
                    list.Focus(); SelectOnly(0); e.SuppressKeyPress = true;
                }
            };
            countLabel = new Label { AutoSize = true, Anchor = AnchorStyles.Right, Tag = "muted", Margin = new Padding(0, 0, 0, Gap) };
            favOnly = new ThemedCheckBox { Text = "只看收藏", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, Gap, Gap) };
            favOnly.CheckedChanged += (s, e) => Refilter();
            // 「+」：添加物品，和搜索框等高的方形按钮
            // 和搜索框同高的正方形；不用上下拉伸（拉伸 + 保持正方形会在高 DPI 下越撑越大）
            plusBtn = new Button { Text = "", AccessibleName = "添加物品", AutoSize = false, Anchor = AnchorStyles.Left,
                                   Margin = new Padding(0, 0, Gap + 4, Gap), Padding = new Padding(0) };
            plusBtn.Click += (s, e) => AddItem();
            // 加号直接画：按钮和搜索框一样矮时，文字「+」会被内边距挤掉
            plusBtn.Paint += (s, e) =>
            {
                int h = plusBtn.ClientSize.Height, w = plusBtn.ClientSize.Width;
                float len = Math.Min(w, h) * 0.40f, thick = Math.Max(1.5f, Math.Min(w, h) / 13f);
                float cx = w / 2f, cy = h / 2f;
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var pen = new Pen(Theme.P.Text, thick) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
                {
                    e.Graphics.DrawLine(pen, cx - len / 2, cy, cx + len / 2, cy);
                    e.Graphics.DrawLine(pen, cx, cy - len / 2, cx, cy + len / 2);
                }
            };
            Action fitPlus = () => { int h = search.Height; if (plusBtn.Size.Width != h || plusBtn.Size.Height != h) plusBtn.Size = new Size(h, h); };
            search.SizeChanged += (s, e) => fitPlus();
            fitPlus();
            tips.SetToolTip(plusBtn, "添加物品：手动输入名称和 UUID，保存到物品表（Ctrl+N）");
            tips.SetToolTip(search, "按名称或 UUID 搜索，多个关键词用空格隔开（Ctrl+F）；回车跳到列表");
            tips.SetToolTip(favOnly, "只显示收藏的物品");

            g.Controls.Add(search, 0, 1); g.SetColumnSpan(search, 4);
            g.Controls.Add(plusBtn, 4, 1);
            g.Controls.Add(favOnly, 5, 1);
            g.Controls.Add(countLabel, 6, 1);
            HandleCreated += (s, e) => SetCue(search, "输入物品名或 UUID 搜索，多个关键词用空格隔开");

            // ---------------- 第 2 行：列表
            list = new ListView
            {
                Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = true,
                HideSelection = false, VirtualMode = true, VirtualListSize = 0, Margin = new Padding(0)
            };
            Theme.HookHeader(list);
            list.Columns.Add("", 30);           // 收藏
            list.Columns.Add("物品", 330);
            list.Columns.Add("UUID", 300);
            list.RetrieveVirtualItem += (s, e) =>
            {
                if (e.ItemIndex < 0 || e.ItemIndex >= view.Count) { e.Item = new ListViewItem(new[] { "", "", "" }); return; }
                var it = view[e.ItemIndex];
                bool fav = Favorites.Has(it.Uuid);
                // 心形用图片画：收藏前后同一形状、同样大小，只是空心 / 实心（避免字体回退造成大小跳变）
                var li = new ListViewItem("") { UseItemStyleForSubItems = false, ImageIndex = fav ? 1 : 0 };
                var p = Theme.P;
                li.BackColor = p.Surface;
                li.SubItems.Add(it.Name, p.Text, p.Surface, list.Font);
                li.SubItems.Add(it.Uuid, p.Faint, p.Surface, list.Font);
                e.Item = li;
            };
            // 点心形那一列：收藏 / 取消收藏
            list.MouseMove += (s, e) =>
            {
                bool overHeart = e.X < list.Columns[0].Width && list.GetItemAt(e.X, e.Y) != null;
                if (overHeart != hoverHeart)
                {
                    hoverHeart = overHeart;
                    list.Cursor = overHeart ? Cursors.Hand : Cursors.Default;
                    tips.SetToolTip(list, overHeart ? "点击收藏 / 取消收藏（Ctrl+D）" : "");
                }
            };
            list.MouseClick += (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                var hit = list.HitTest(e.Location);
                if (hit.Item != null && e.X < list.Columns[0].Width) ToggleFavorite(new List<Item> { view[hit.Item.Index] });
            };
            list.DoubleClick += (s, e) => Spawn();
            list.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { Spawn(); e.SuppressKeyPress = true; }
                else if (e.Control && e.KeyCode == Keys.C) { CopyUuids(); e.SuppressKeyPress = true; }
                else if (e.Control && e.KeyCode == Keys.A) { SelectAll(); e.SuppressKeyPress = true; }
                else if (e.Control && e.KeyCode == Keys.D) { ToggleFavorite(Selected()); e.SuppressKeyPress = true; }
            };
            list.SelectedIndexChanged += (s, e) => UpdateSel();
            list.VirtualItemsSelectionRangeChanged += (s, e) => UpdateSel();
            list.Resize += (s, e) => FitColumns();
            var menu = new ContextMenuStrip();
            menu.Items.Add("生成到背包", null, (s, e) => Spawn());
            var favItem = new ToolStripMenuItem("收藏", null, (s, e) => ToggleFavorite(Selected())) { ShortcutKeyDisplayString = "Ctrl+D" };
            menu.Items.Add(favItem);
            menu.Items.Add("复制 UUID", null, (s, e) => CopyUuids());
            menu.Opening += (s, e) =>
            {
                var sel = Selected();
                if (sel.Count == 0) { e.Cancel = true; return; }
                favItem.Text = sel.All(x => Favorites.Has(x.Uuid)) ? "取消收藏" : "收藏";
            };
            list.ContextMenuStrip = menu;
            g.Controls.Add(list, 0, 2); g.SetColumnSpan(list, 7);

            // 列表为空时的提示（叠在列表上）
            emptyHint = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Tag = "hint",
                                    Visible = false, Dock = DockStyle.Fill };
            list.Controls.Add(emptyHint);

            // ---------------- 第 3 行：数量 + 快捷数量 + 已选 + 主按钮
            var qtyLabel = new Label { Text = "数量", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, RowGap, Gap, RowGap) };
            qty = new NumericUpDown { Minimum = 1, Maximum = 9999, Value = 1, Width = 76, TextAlign = HorizontalAlignment.Right,
                                      Anchor = AnchorStyles.Left, Margin = new Padding(0, RowGap, Gap, RowGap) };
            qty.Enter += (s, e) => qty.Select(0, qty.Text.Length);

            var quick = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
                                              Anchor = AnchorStyles.Left, Margin = new Padding(0, RowGap, Gap, RowGap), Padding = new Padding(0) };
            foreach (int n in new[] { 1, 5, 10, 50, 99 })
            {
                int v = n;
                var b = new Button { Text = n.ToString(), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                                     MinimumSize = new Size(38, 0), Margin = new Padding(0, 0, 4, 0) };
                b.Click += (s, e) => qty.Value = v;
                tips.SetToolTip(b, "数量设为 " + n);
                quick.Controls.Add(b);
            }

            selLabel = new Label { AutoSize = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft,
                                   Anchor = AnchorStyles.Left | AnchorStyles.Right, Tag = "muted", Margin = new Padding(0, RowGap, Gap, RowGap) };
            selLabel.Height = TextRenderer.MeasureText("Ag", Font).Height + 4;

            spawnBtn = new Button
            {
                Text = "生成到背包", AutoSize = true, Anchor = AnchorStyles.Right,
                Font = new Font(Font.FontFamily, 10f, FontStyle.Bold), FlatStyle = FlatStyle.Flat,
                Padding = new Padding(14, 4, 14, 4), Margin = new Padding(0, RowGap, 0, RowGap), UseVisualStyleBackColor = false, Tag = "primary"
            };
            spawnBtn.FlatAppearance.BorderSize = 0;
            spawnBtn.Click += (s, e) => Spawn();
            tips.SetToolTip(spawnBtn, "把选中的物品按数量放进当前角色的背包（也可以双击物品或按回车）");
            tips.SetToolTip(qty, "每个选中物品生成的数量");
            StyleSpawn();

            g.Controls.Add(qtyLabel, 0, 3);
            g.Controls.Add(qty, 1, 3);
            g.Controls.Add(quick, 2, 3);
            g.Controls.Add(selLabel, 3, 3);
            g.Controls.Add(spawnBtn, 4, 3); g.SetColumnSpan(spawnBtn, 3);

            // ---------------- 第 4 行：日志
            logBox = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                Tag = "log", Margin = new Padding(0)
            };
            g.Controls.Add(logBox, 0, 4); g.SetColumnSpan(logBox, 7);
        }

        Label emptyHint;

        bool spawnReady;

        void StyleSpawn()
        {
            var p = Theme.P;
            // 不用 Enabled=false：WinForms 会把禁用文字画成浮雕，深色下发糊。
            // 改为"软禁用"：低对比度配色，点了在日志里说明原因。
            spawnBtn.BackColor = spawnReady ? p.Accent : p.Disabled;
            spawnBtn.ForeColor = spawnReady ? Color.White : p.DisabledText;
            spawnBtn.FlatAppearance.MouseOverBackColor = spawnReady ? p.AccentHover : p.Disabled;
            spawnBtn.FlatAppearance.MouseDownBackColor = spawnReady ? p.AccentHover : p.Disabled;
            spawnBtn.Cursor = spawnReady ? Cursors.Hand : Cursors.Default;
        }

        void SelectAll()
        {
            if (view.Count == 0) return;
            list.BeginUpdate();
            for (int i = 0; i < view.Count; i++) list.SelectedIndices.Add(i);
            list.EndUpdate();
        }

        // 生成空心 / 实心两张心形图（按当前字号和主题；DPI 或主题变化时重建）
        void EnsureHearts()
        {
            int size = Math.Max(10, (int)Math.Round(list.Font.Height * 0.8));
            bool dark = Theme.P.IsDark;
            if (hearts != null && size == heartSize && dark == heartDark) return;
            var il = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(size, size) };
            il.Images.Add(HeartBitmap(size, Theme.P.HeartOff, false));
            il.Images.Add(HeartBitmap(size, Theme.P.HeartOn, true));
            list.SmallImageList = il;
            if (hearts != null) hearts.Dispose();
            hearts = il; heartSize = size; heartDark = dark;
            list.Invalidate();
        }

        static Bitmap HeartBitmap(int size, Color color, bool filled)
        {
            var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                float pw = Math.Max(1.2f, size / 9f);
                var r = new RectangleF(pw / 2 + 0.5f, pw / 2 + 1f, size - pw - 1f, size - pw - 1.5f);
                using (var path = HeartPath(r))
                using (var pen = new Pen(color, pw) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round })
                {
                    if (filled) using (var b = new SolidBrush(color)) g.FillPath(b, path);
                    g.DrawPath(pen, path);   // 实心也描同样的边，保证外轮廓完全一致
                }
            }
            return bmp;
        }

        static System.Drawing.Drawing2D.GraphicsPath HeartPath(RectangleF r)
        {
            Func<float, float, PointF> P = (x, y) => new PointF(r.X + x * r.Width, r.Y + y * r.Height);
            var gp = new System.Drawing.Drawing2D.GraphicsPath();
            gp.AddBezier(P(0.5f, 0.95f), P(0.18f, 0.70f), P(0f, 0.50f), P(0f, 0.30f));
            gp.AddBezier(P(0f, 0.30f), P(0f, 0.12f), P(0.14f, 0f), P(0.29f, 0f));
            gp.AddBezier(P(0.29f, 0f), P(0.39f, 0f), P(0.46f, 0.06f), P(0.5f, 0.16f));
            gp.AddBezier(P(0.5f, 0.16f), P(0.54f, 0.06f), P(0.61f, 0f), P(0.71f, 0f));
            gp.AddBezier(P(0.71f, 0f), P(0.86f, 0f), P(1f, 0.12f), P(1f, 0.30f));
            gp.AddBezier(P(1f, 0.30f), P(1f, 0.50f), P(0.82f, 0.70f), P(0.5f, 0.95f));
            gp.CloseFigure();
            return gp;
        }

        void FitColumns()
        {
            int w = list.ClientSize.Width;
            if (w <= 0) return;
            EnsureHearts();
            int favW = heartSize + (int)(14 * list.Font.Height / 16f);
            int uuidW = Math.Min(Math.Max(w / 2 - 10, 200), TextRenderer.MeasureText("00000000-0000-0000-0000-000000000000", list.Font).Width + 24);
            list.Columns[0].Width = favW;
            list.Columns[2].Width = uuidW;
            list.Columns[1].Width = Math.Max(120, w - uuidW - favW - 8);
        }

        void OnKey(object s, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.F) { search.Focus(); search.SelectAll(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Escape && search.Focused && search.Text.Length > 0) { search.Clear(); e.SuppressKeyPress = true; }
        }

        [DllImport("user32.dll")] static extern IntPtr GetThreadDpiAwarenessContext();
        [DllImport("user32.dll")] static extern int GetAwarenessFromDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);

        // 启动时记录实际 DPI 状态，方便排查"发糊"
        void LogDpi()
        {
            string aw = "未知";
            try
            {
                int a = GetAwarenessFromDpiAwarenessContext(GetThreadDpiAwarenessContext());
                aw = a == 0 ? "不感知（会被拉伸发糊）" : a == 1 ? "系统级" : a == 2 ? "每显示器" : a.ToString();
            }
            catch { }
            uint wdpi = 0;
            try { wdpi = GetDpiForWindow(Handle); } catch { }
            float gdpi;
            using (var g = CreateGraphics()) gdpi = g.DpiX;
            string fw = AppDomain.CurrentDomain.SetupInformation.TargetFrameworkName ?? "(无)";
            Log(string.Format("DPI 感知：{0}；窗口 DPI {1}（缩放 {2}%）；绘图 DPI {3}；目标框架 {4}",
                aw, wdpi, wdpi == 0 ? 0 : wdpi * 100 / 96, gdpi, fw));
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
        static void SetCue(TextBox tb, string text) { try { SendMessage(tb.Handle, 0x1501, new IntPtr(1), text); } catch { } }

        // =====================================================================
        // 物品表
        // =====================================================================
        void LoadItems(string path)
        {
            if (path == null) path = Settings.UuidFile;
            if (path == null || !File.Exists(path)) path = FindUuidFile();
            if (path == null || !File.Exists(path))
            {
                Log("没有找到物品表，点右上角「换物品表…」选择 UUID 对照表 txt");
                return;
            }
            try
            {
                store = ItemStore.Load(path);
                Settings.UuidFile = path;
                Log(string.Format("已载入物品 {0} 个：{1}", store.Count, Path.GetFileName(path)));
            }
            catch (Exception ex) { Log("读取 UUID 表失败：" + ex.Message); }
            Refilter();
        }

        void ChooseFile()
        {
            using (var dlg = new OpenFileDialog { Title = "选择 UUID 对照表", Filter = "文本文件|*.txt|所有文件|*.*" })
            {
                if (Settings.UuidFile != null) try { dlg.InitialDirectory = Path.GetDirectoryName(Settings.UuidFile); } catch { }
                if (dlg.ShowDialog(this) == DialogResult.OK) LoadItems(dlg.FileName);
            }
        }

        static string FindUuidFile()
        {
            var dirs = new[] { AppDomain.CurrentDomain.BaseDirectory, Environment.CurrentDirectory,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") };
            foreach (var d in dirs.Distinct())
            {
                try
                {
                    var f = Directory.GetFiles(d, "*.txt").FirstOrDefault(x => Path.GetFileName(x).IndexOf("uuid", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (f != null) return f;
                }
                catch { }
            }
            return null;
        }

        void Refilter()
        {
            string q = search.Text.Trim();
            IEnumerable<Item> src = AllItems;
            if (favOnly.Checked) src = src.Where(x => Favorites.Has(x.Uuid));
            var found = ItemStore.Search(src, q);
            // 必须先清空选中、再替换列表：否则清空时 ListView 会用旧下标去取新列表的数据而越界
            list.SelectedIndices.Clear();
            list.VirtualListSize = 0;
            // 有关键词时收藏的排在前面（OrderBy 是稳定排序，其余保持原顺序）
            view = q.Length > 0 && !favOnly.Checked ? found.OrderBy(x => Favorites.Has(x.Uuid) ? 0 : 1).ToList() : found;
            list.VirtualListSize = view.Count;
            list.Invalidate();

            favOnly.Text = Favorites.Count > 0 ? string.Format("只看收藏（{0}）", Favorites.Count) : "只看收藏";
            countLabel.Text = q.Length == 0 && !favOnly.Checked ? string.Format("共 {0} 个", AllItems.Count) : string.Format("找到 {0} 个", view.Count);

            if (store == null) emptyHint.Text = "还没有载入物品表\n点右上角「换物品表…」选择 UUID 对照表";
            else if (favOnly.Checked && Favorites.Count == 0) emptyHint.Text = "还没有收藏的物品\n点列表最左边的心形，或选中物品后按 Ctrl+D";
            else if (ItemStore.IsUuid(q)) emptyHint.Text = "物品表里没有这个 UUID\n点右上角「添加物品…」把它加进去（Ctrl+N）";
            else if (favOnly.Checked) emptyHint.Text = "收藏里没有匹配「" + q + "」的物品";
            else emptyHint.Text = "没有匹配「" + q + "」的物品\n试试更短的关键词，或直接粘贴 UUID";
            emptyHint.Visible = view.Count == 0;
            UpdateSel();
        }

        // ---------------- 收藏
        void ToggleFavorite(List<Item> items)
        {
            if (items.Count == 0) return;
            bool on = !items.All(x => Favorites.Has(x.Uuid));   // 只要有一个没收藏，就全部收藏
            foreach (var it in items) Favorites.Set(it.Uuid, on);
            try { Favorites.Save(); }
            catch (Exception ex) { Log("保存收藏失败：" + ex.Message); }
            Log(items.Count == 1 ? string.Format("{0}：{1}", on ? "已收藏" : "已取消收藏", items[0].Name)
                                 : string.Format("{0} {1} 个物品", on ? "已收藏" : "已取消收藏", items.Count));
            if (favOnly.Checked && !on) Refilter();
            else
            {
                list.Invalidate();
                favOnly.Text = Favorites.Count > 0 ? string.Format("只看收藏（{0}）", Favorites.Count) : "只看收藏";
            }
        }

        // ---------------- 手动添加物品
        void AddItem()
        {
            if (store == null) { Log("请先载入物品表，再添加物品"); ChooseFile(); if (store == null) return; }
            // 预填：搜索框里是 UUID 优先，其次剪贴板里的 UUID
            string preUuid = null, preName = null;
            string q = search.Text.Trim();
            if (ItemStore.IsUuid(q) && store.Find(q) == null) preUuid = ItemStore.NormalizeUuid(q);
            if (preUuid == null)
            {
                try
                {
                    if (Clipboard.ContainsText())
                    {
                        string clip = Clipboard.GetText(), u, n;
                        if (ItemStore.TryParseLine(clip.Split('\n')[0], out u, out n) && store.Find(u) == null) { preUuid = u; preName = n == "(无名称)" ? null : n; }
                        else { var c = ItemStore.ExtractUuid(clip); if (c != null && store.Find(c) == null) preUuid = c; }
                    }
                }
                catch { }
            }
            using (var dlg = new AddItemDialog(store, preUuid, preName))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var it = store.Add(dlg.ItemUuid, dlg.ItemName);
                    if (dlg.AddToFavorites) { Favorites.Set(it.Uuid, true); try { Favorites.Save(); } catch { } }
                    Log(string.Format("已添加到物品表：{0}（{1}）{2}", it.Name, it.Uuid, dlg.AddToFavorites ? "，并加入收藏" : ""));
                    favOnly.Checked = false;
                    search.Text = it.Uuid;
                    searchDelay.Stop();
                    Refilter();
                    if (view.Count > 0) { list.Focus(); SelectOnly(0); }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "添加失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        void SelectOnly(int i)
        {
            list.SelectedIndices.Clear();
            if (i < 0 || i >= view.Count) return;
            list.SelectedIndices.Add(i);
            list.FocusedItem = list.Items[i];
            list.EnsureVisible(i);
        }

        List<Item> Selected()
        {
            var r = new List<Item>();
            foreach (int i in list.SelectedIndices) if (i >= 0 && i < view.Count) r.Add(view[i]);
            return r;
        }

        void UpdateSel()
        {
            int n = list.SelectedIndices.Count;
            selLabel.Text = n == 0 ? "双击物品可直接生成" : string.Format("已选 {0} 个", n);
            UpdateButtons();
        }

        void CopyUuids()
        {
            var s = Selected();
            if (s.Count == 0) return;
            Clipboard.SetText(string.Join(Environment.NewLine, s.Select(x => x.Uuid)));
            Log(string.Format("已复制 {0} 个 UUID", s.Count));
        }

        // =====================================================================
        // 生成
        // =====================================================================
        void Spawn()
        {
            var items = Selected();
            if (items.Count == 0) { Log("先在列表里选择物品"); return; }
            if (game == null || game.CommandsRegistered == 0) { Log("还不能生成：" + lastStatus); return; }
            if (busy) { Log("上一次生成还没完成，请稍等"); return; }
            int n = (int)qty.Value;
            spawnReady = false; StyleSpawn();
            Post(() =>
            {
                foreach (var it in items)
                {
                    try
                    {
                        bool ok = game.TemplateAddToPlayer(it.Uuid, n);
                        Log(ok ? string.Format("已生成 {0} ×{1}", it.Name, n)
                               : string.Format("游戏返回失败：{0}（UUID 可能无效，或需重新注册）", it.Name));
                    }
                    catch (Exception ex) { Log("生成出错：" + ex.Message); break; }
                }
            });
        }

        // =====================================================================
        // 后台：连接游戏 / 注册命令（全部在 worker 线程执行）
        // =====================================================================
        void Post(Action a) { if (!work.IsAddingCompleted) work.Add(a); }

        void WorkerLoop()
        {
            foreach (var a in work.GetConsumingEnumerable())
            {
                busy = true;
                try { a(); }
                catch (Exception ex) { Log("出错：" + ex.Message); }
                finally { busy = false; UI(UpdateButtons); }
            }
        }

        void Poll()
        {
            if (game != null && !game.Alive)
            {
                Log("游戏已退出");
                try { game.Dispose(); } catch { }
                game = null;
            }
            if (game == null)
            {
                var p = Process.GetProcessesByName("bg3").Concat(Process.GetProcessesByName("bg3_dx11")).FirstOrDefault();
                if (p == null) { SetStatus(St.Idle, "没有检测到游戏，启动博德之门3 后会自动连接"); return; }
                SetStatus(St.Busy, "正在连接游戏…");
                var g = new Game(p);
                g.Log = Log;
                try
                {
                    g.Init();
                    Log(string.Format("已连接 PID {0}，命令表读取方式：{1}", p.Id, g.Mode));
                    game = g;
                }
                catch (Exception ex)
                {
                    g.Dispose();
                    SetStatus(St.Bad, "连接失败：" + ex.Message);
                    Log("连接失败：" + ex.Message);
                    Thread.Sleep(3000);
                    return;
                }
            }
            // ---- 游戏已连接：区分「没加载存档 / 存档已加载未注册 / 注册失败 / 就绪」
            int n = game.CommandCount();
            if (n <= 0)
            {
                if (game.Registered)
                {
                    game.ResetRegistration();
                    Log("存档已卸载（可能回到了主菜单），等待重新读档");
                }
                failedAtCount = 0;
                SetStatus(St.Busy, "已连接游戏，还没加载存档：请在游戏里读档", false);
                return;
            }
            if (!game.Registered)
            {
                if (failedAtCount == n) return;   // 同一份命令表已经注册失败过：保持红色提示，等用户按 F5 重试
                SetStatus(St.Busy, "存档已加载，正在注册命令…（点这里或按 F5 立即注册）", true);
                Register(false);
                return;
            }
            if (n != game.RegisteredAtCount)
            {
                Log(string.Format("命令表有变化（{0} → {1}，可能换了存档），重新注册", game.RegisteredAtCount, n));
                Register(false);
                return;
            }
            SetStatus(St.Ok, ReadyText(), false);
        }

        int failedAtCount;

        string ReadyText()
        {
            return string.Format("已就绪，可以生成物品（{0} 条命令）", game.CommandsRegistered);
        }

        void Register(bool manual)
        {
            if (game == null)
            {
                if (manual) { Log("还没连上游戏，正在重新查找…"); Poll(); }
                return;
            }
            int n = game.CommandCount();
            if (n <= 0)
            {
                SetStatus(St.Busy, "已连接游戏，还没加载存档：请在游戏里读档", false);
                if (manual) Log("还没加载存档，读档后会自动注册");
                return;
            }
            if (manual) failedAtCount = 0;
            if (game.Register())
            {
                failedAtCount = 0;
                Log(string.Format("命令已注册（{0} 条）", game.CommandsRegistered));
                SetStatus(St.Ok, ReadyText(), false);
            }
            else
            {
                failedAtCount = n;
                SetStatus(St.Bad, "存档已加载，但注册命令失败：点这里或按 F5 重试", true);
                Log("注册失败：命令表里没找到 TemplateAddTo / GetHostCharacter（可能存档还没完全加载，稍后按 F5 重试）");
            }
        }

        // =====================================================================
        // UI 辅助（线程安全）
        // =====================================================================
        void UI(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (InvokeRequired) { try { BeginInvoke(a); } catch { } } else a();
        }

        bool statusActionable;

        // actionable：状态文字可点击（点了就立即注册命令）
        void SetStatus(St k, string text, bool actionable = false)
        {
            UI(() =>
            {
                lastSt = k; lastStatus = text; statusActionable = actionable;
                statusText.Text = "●  " + text;
                statusText.ForeColor = StatusColor(k);
                statusText.Cursor = actionable ? Cursors.Hand : Cursors.Default;
                tips.SetToolTip(statusText, actionable ? "点击立即注册命令（F5）" : "");
            });
        }

        static Color StatusColor(St k)
        {
            var p = Theme.P;
            return k == St.Ok ? p.Ok : k == St.Busy ? p.Busy : k == St.Bad ? p.Bad : p.Idle;
        }

        // =====================================================================
        // 菜单栏：文件 / 游戏 / 视图 / 帮助
        // =====================================================================
        ToolStripMenuItem Item(string text, Keys keys, string tip, EventHandler click)
        {
            var it = new ToolStripMenuItem(text, null, click) { ToolTipText = tip };
            if (keys != Keys.None) it.ShortcutKeys = keys;
            return it;
        }

        void BuildMenuBar()
        {
            menuBar = new MenuStrip { Dock = DockStyle.Top, ShowItemToolTips = true, Padding = new Padding(6, 2, 0, 2) };

            var file = new ToolStripMenuItem("文件(&F)");
            file.DropDownItems.Add(Item("添加物品…", Keys.Control | Keys.N, "手动输入名称和 UUID，保存到当前物品表", (s, e) => AddItem()));
            file.DropDownItems.Add(Item("换物品表…", Keys.Control | Keys.O, "选择另一个 UUID 对照表 txt", (s, e) => ChooseFile()));
            file.DropDownItems.Add(Item("打开物品表所在文件夹", Keys.None, "在资源管理器里显示当前物品表文件", (s, e) => RevealItemFile()));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(Item("退出", Keys.Alt | Keys.F4, null, (s, e) => Close()));

            var gameM = new ToolStripMenuItem("游戏(&G)");
            gameM.DropDownItems.Add(Item("重新注册命令", Keys.F5, "读档或换存档后生成没反应时使用", (s, e) => Post(() => Register(true))));

            var viewM = new ToolStripMenuItem("视图(&V)");
            var favItem = Item("只看收藏", Keys.Control | Keys.Shift | Keys.F, "只显示收藏的物品", (s, e) => favOnly.Checked = !favOnly.Checked);
            viewM.DropDownItems.Add(favItem);
            viewM.DropDownItems.Add(new ToolStripSeparator());
            var themeM = new ToolStripMenuItem("界面主题") { ToolTipText = "跟随 Windows，或固定深色 / 浅色" };
            foreach (var m in new[] { ThemeMode.System, ThemeMode.Dark, ThemeMode.Light })
            {
                var mode = m;
                string name = m == ThemeMode.System ? "跟随系统" : m == ThemeMode.Dark ? "深色" : "浅色";
                var it = new ToolStripMenuItem(name, null, (s, e) => { Theme.Set(mode); Log("界面主题：" + Theme.ModeName); }) { Tag = mode };
                themeM.DropDownItems.Add(it);
            }
            viewM.DropDownItems.Add(themeM);
            viewM.DropDownOpening += (s, e) =>
            {
                favItem.Checked = favOnly.Checked;
                foreach (ToolStripMenuItem it in themeM.DropDownItems) it.Checked = (ThemeMode)it.Tag == Theme.Mode;
            };

            var help = new ToolStripMenuItem("帮助(&H)");
            var check = Item("检查更新…", Keys.None, "从 GitHub 查询是否有新版本", (s, e) => CheckForUpdates(true));
            var auto = new ToolStripMenuItem("启动时自动检查更新") { CheckOnClick = true, ToolTipText = "有网络时，启动后在后台检查一次" };
            auto.CheckedChanged += (s, e) =>
            {
                if (Updater.AutoCheck == auto.Checked) return;
                Updater.AutoCheck = auto.Checked;
                Log(auto.Checked ? "已开启启动时自动检查更新" : "已关闭启动时自动检查更新");
            };
            help.DropDownItems.Add(check);
            help.DropDownItems.Add(auto);
            help.DropDownItems.Add(new ToolStripSeparator());
            help.DropDownItems.Add(Item("在 GitHub 上查看", Keys.None, Updater.RepoUrl, (s, e) => OpenUrl(Updater.RepoUrl)));
            help.DropDownItems.Add(Item("关于 BG3Trainer", Keys.None, null, (s, e) =>
                MessageBox.Show(this, "BG3Trainer v" + Updater.Current + "\n博德之门3 独立修改器\n\n" + Updater.RepoUrl, "关于", MessageBoxButtons.OK, MessageBoxIcon.Information)));
            help.DropDownOpening += (s, e) => { check.Enabled = !updating; auto.Checked = Updater.AutoCheck; };

            menuBar.Items.AddRange(new ToolStripItem[] { file, gameM, viewM, help });
            MainMenuStrip = menuBar;
            Controls.Add(menuBar);
        }

        void RevealItemFile()
        {
            if (store == null) { Log("还没有载入物品表"); return; }
            try { Process.Start("explorer.exe", "/select,\"" + store.FilePath + "\""); } catch (Exception ex) { Log("打开文件夹失败：" + ex.Message); }
        }

        static void OpenUrl(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
        }

        // =====================================================================
        // 自动更新
        // =====================================================================
        volatile bool updating;

        // manual=true：用户点了「检查更新」，结果都要告诉用户；false：启动时静默检查
        void CheckForUpdates(bool manual)
        {
            if (updating) return;
            if (!Updater.NetworkAvailable)
            {
                if (manual) Log("没有可用的网络，无法检查更新");
                return;
            }
            if (manual) Log("正在检查更新…");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                UpdateInfo u = null; Exception err = null;
                try { u = Updater.FetchLatest(8000); } catch (Exception ex) { err = ex; }
                UI(() =>
                {
                    if (err != null) { if (manual) Log("检查更新失败：" + err.Message); return; }
                    if (!Updater.IsNewer(u)) { if (manual) Log("已是最新版本 v" + Updater.Current); return; }
                    if (!manual && u.Tag == Updater.SkippedTag) return;   // 用户跳过过这个版本
                    using (var dlg = new UpdateDialog(u))
                    {
                        dlg.ShowDialog(this);
                        if (dlg.Choice == UpdateChoice.Skip) { Updater.SkippedTag = u.Tag; Log("已跳过版本 " + u.Tag); }
                        else if (dlg.Choice == UpdateChoice.Install) InstallUpdate(u);
                        else Log("发现新版本 " + u.Tag + "，可以在「帮助 → 检查更新」里随时更新");
                    }
                });
            });
        }

        void InstallUpdate(UpdateInfo u)
        {
            updating = true;
            Log("正在下载 " + u.Tag + "…");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    int lastLogged = -1;
                    string exe = Updater.DownloadAndInstall(u, pct =>
                    {
                        if (pct / 25 != lastLogged) { lastLogged = pct / 25; Log(string.Format("下载更新 {0}%", pct)); }
                    });
                    Log("更新已安装，正在重启…");
                    UI(() =>
                    {
                        try { Updater.Restart(exe); } catch (Exception ex) { Log("重启失败，请手动重新打开程序：" + ex.Message); updating = false; return; }
                        Close();
                    });
                }
                catch (Exception ex)
                {
                    updating = false;
                    Log("更新失败：" + ex.Message);
                    UI(() => MessageBox.Show(this, "更新失败：" + ex.Message + "\n\n当前版本不受影响，可以继续使用。", "更新失败", MessageBoxButtons.OK, MessageBoxIcon.Warning));
                }
            });
        }

        // 应用当前主题（启动时、切换主题时、系统主题变化时）
        void ApplyTheme()
        {
            SuspendLayout();
            Theme.Apply(this);
            statusText.ForeColor = StatusColor(lastSt);
            StyleSpawn();
            EnsureHearts();
            ResumeLayout(true);
            list.Invalidate();
            Invalidate(true);
        }

        void UpdateButtons()
        {
            bool ready = game != null && game.CommandsRegistered > 0 && !busy && list.SelectedIndices.Count > 0;
            if (ready != spawnReady) { spawnReady = ready; StyleSpawn(); }
        }

        void Log(string msg)
        {
            string line = DateTime.Now.ToString("HH:mm:ss  ") + msg + Environment.NewLine;
            UI(() =>
            {
                if (logBox.TextLength > 60000) logBox.Text = logBox.Text.Substring(30000);
                logBox.AppendText(line);
            });
        }
    }

    // 设置：%APPDATA%\BG3Trainer\settings.txt
    static class Settings
    {
        static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BG3Trainer"); } }
        static string FilePath { get { return Path.Combine(Dir, "uuidfile.txt"); } }
        public static string UuidFile
        {
            get { try { var s = File.ReadAllText(FilePath).Trim(); return s.Length > 0 ? s : null; } catch { return null; } }
            set { try { Directory.CreateDirectory(Dir); File.WriteAllText(FilePath, value ?? ""); } catch { } }
        }
    }

    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool IsProcessDPIAware();

        [STAThread]
        static void Main()
        {
            // 正常情况由 BG3Trainer.exe.config 开启 WinForms 的 PerMonitorV2；
            // 若只拷了 exe 没有配置文件，至少声明系统级 DPI 感知，避免被位图拉伸发糊
            try
            {
                string cfg = System.Reflection.Assembly.GetEntryAssembly().Location + ".config";
                if (!File.Exists(cfg) && !IsProcessDPIAware()) SetProcessDPIAware();
            }
            catch { }
            Application.EnableVisualStyles();
            Theme.Init();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
