using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

partial class MainForm
{
    // ---------- единая дизайн-система: палитра и типографика ----------
    public static Color CBg, CSidebar, CSideHover, CPanel, CField, CFg, CDim, CMuted, CAlt, CTool, CToolHover, CBorder, CBorderSubtle, CDisabledBg, CRowLine;
    public static Color CAccent, CAccentDark, CAccentMuted, CGood, CGoodBtn, CBad, CWarn;
    public static bool Dark = true;

    public static Font FSmall, FHead, FBody, FTitleSm, FTreeGroup, FMenu, FSearch, FMono, FBtn;
    static Font fSmall, fHead, fTreeGroup, fMenu, fSearch, fMono, fBtn;
    static ImageList lvRowHeightImg;
    static ToolStripProfessionalRenderer menuRenderer;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    const int EM_SETCUEBANNER = 0x1501;
    const int EM_SETMARGINS = 0x00D3;
    const int EC_LEFTMARGIN = 0x0001;
    const int EC_RIGHTMARGIN = 0x0002;

    static void SetPlaceholder(TextBox tb, string text)
    {
        if (tb == null || string.IsNullOrEmpty(text)) return;
        EventHandler apply = delegate
        {
            try { if (tb.IsHandleCreated) SendMessage(tb.Handle, EM_SETCUEBANNER, (IntPtr)1, text); } catch { }
        };
        if (tb.IsHandleCreated) apply(tb, EventArgs.Empty);
        else tb.HandleCreated += apply;
    }

    static void SetTextBoxPadding(TextBox tb, int px)
    {
        if (tb == null) return;
        EventHandler apply = delegate
        {
            try
            {
                if (tb.IsHandleCreated)
                    SendMessage(tb.Handle, EM_SETMARGINS, (IntPtr)(EC_LEFTMARGIN | EC_RIGHTMARGIN), (IntPtr)((px << 16) | px));
            }
            catch { }
        };
        if (tb.IsHandleCreated) apply(tb, EventArgs.Empty);
        else tb.HandleCreated += apply;
    }

    static void EnsureFonts()
    {
        if (fSmall != null) return;
        fSmall = FSmall = new Font("Segoe UI", 8.6f);
        fHead = FHead = new Font("Segoe UI Semibold", 8.8f);
        FBody = new Font("Segoe UI", 9.5f);
        FTitleSm = new Font("Segoe UI Semibold", 11.5f);
        fTreeGroup = FTreeGroup = new Font("Segoe UI Semibold", 9.0f);
        fMenu = FMenu = new Font("Segoe UI", 9.3f);
        fSearch = FSearch = new Font("Segoe UI", 10.0f);
        fBtn = FBtn = new Font("Segoe UI Semibold", 9.0f);
        fMono = FMono = new Font("Consolas", 9.4f);
        lvRowHeightImg = new ImageList { ImageSize = new Size(1, 28) };
        menuRenderer = new ToolStripProfessionalRenderer(new ThemeColors());
    }

    public static void SetTheme(bool dark)
    {
        Dark = dark;
        if (dark)
        {
            CBg = Color.FromArgb(17, 19, 24);           // #111318 canvas
            CSidebar = Color.FromArgb(22, 25, 32);      // #161920 left rail
            CSideHover = Color.FromArgb(32, 37, 48);    // #202530 hover
            CPanel = Color.FromArgb(27, 31, 39);        // #1B1F27 surface/card
            CField = Color.FromArgb(34, 39, 50);        // #222732 input/chip
            CAlt = Color.FromArgb(30, 34, 43);          // #1E222B zebra row
            CFg = Color.FromArgb(236, 239, 244);        // #ECEFF4 primary text
            CDim = Color.FromArgb(139, 148, 168);       // #8B94A8 secondary text
            CMuted = Color.FromArgb(92, 101, 120);      // #5C6578 muted/disabled
            CTool = Color.FromArgb(38, 43, 55);         // #262B37 subtle btn
            CToolHover = Color.FromArgb(49, 56, 72);    // #313848 subtle hover
            CBorder = Color.FromArgb(46, 53, 68);       // #2E3544 hairline border
            CBorderSubtle = Color.FromArgb(37, 42, 54); // #252A36 inner hairline
            CDisabledBg = Color.FromArgb(28, 32, 41);
            CRowLine = Color.FromArgb(35, 40, 51);

            CAccent = Color.FromArgb(76, 141, 255);     // #4C8DFF
            CAccentDark = Color.FromArgb(45, 92, 186);
            CAccentMuted = Color.FromArgb(30, 47, 77);  // #1E2F4D selection
            CGood = Color.FromArgb(52, 199, 123);       // #34C77B
            CGoodBtn = Color.FromArgb(34, 158, 96);     // #229E60
            CBad = Color.FromArgb(229, 83, 91);         // #E5535B
            CWarn = Color.FromArgb(229, 169, 60);       // #E5A93C
        }
        else
        {
            CBg = Color.FromArgb(245, 246, 249);        // #F5F6F9 canvas
            CSidebar = Color.FromArgb(237, 240, 245);   // #EDF0F5 left rail
            CSideHover = Color.FromArgb(226, 231, 240);
            CPanel = Color.FromArgb(255, 255, 255);     // #FFFFFF surface/card
            CField = Color.FromArgb(248, 249, 252);     // #F8F9FC input/chip
            CAlt = Color.FromArgb(249, 250, 253);
            CFg = Color.FromArgb(23, 26, 33);           // #171A21 primary text
            CDim = Color.FromArgb(91, 100, 118);        // #5B6476 secondary text
            CMuted = Color.FromArgb(148, 156, 174);     // #949CAE muted
            CTool = Color.FromArgb(236, 240, 247);
            CToolHover = Color.FromArgb(224, 230, 241);
            CBorder = Color.FromArgb(216, 222, 233);    // #D8DEE9 hairline
            CBorderSubtle = Color.FromArgb(230, 234, 242);
            CDisabledBg = Color.FromArgb(238, 241, 246);
            CRowLine = Color.FromArgb(236, 239, 246);

            CAccent = Color.FromArgb(37, 99, 235);      // #2563EB
            CAccentDark = Color.FromArgb(29, 78, 216);
            CAccentMuted = Color.FromArgb(226, 236, 255);
            CGood = Color.FromArgb(22, 163, 74);
            CGoodBtn = Color.FromArgb(22, 148, 76);
            CBad = Color.FromArgb(220, 38, 38);
            CWarn = Color.FromArgb(217, 119, 6);
        }
    }

    static void ApplyDarkTitleBar(Form f)
    {
        f.HandleCreated += delegate
        {
            try { int v = Dark ? 1 : 0; DwmSetWindowAttribute(f.Handle, 20, ref v, 4); } catch { }
        };
    }

    const AnchorStyles AnchorAll = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
    const AnchorStyles AnchorBL = AnchorStyles.Bottom | AnchorStyles.Left;

    // ---------- фабрики UI ----------
    Button MakeButton(string text, Color c, Color fore)
    {
        bool subtle = (c == CTool || c == CField || c == CPanel || c == CSidebar);
        var b = new RoundedButton
        {
            Text = text,
            BaseColor = c,
            BaseFore = fore,
            HoverColor = subtle ? CToolHover : (Dark ? ControlPaint.Light(c, 0.12f) : ControlPaint.Dark(c, 0.08f)),
            DownColor = ControlPaint.Dark(c, 0.12f),
            BorderColor = subtle ? CBorder : Color.Transparent,
            CornerRadius = 5,
            Font = fBtn
        };
        return b;
    }

    Button MakeSubtleDangerButton(string text)
    {
        var b = new RoundedButton
        {
            Text = text,
            BaseColor = CTool,
            BaseFore = CBad,
            HoverColor = Dark ? Color.FromArgb(62, 34, 40) : Color.FromArgb(254, 226, 226),
            DownColor = Dark ? Color.FromArgb(80, 36, 42) : Color.FromArgb(252, 205, 205),
            BorderColor = Dark ? Color.FromArgb(90, 48, 54) : Color.FromArgb(248, 180, 180),
            CornerRadius = 5,
            Font = fSmall
        };
        return b;
    }

    Button MakeTool(string text, EventHandler click)
    {
        var b = MakeButton(text, CTool, CFg);
        b.Font = fSmall;
        b.Dock = DockStyle.Fill;
        b.Margin = new Padding(0, 0, 5, 0);
        b.AutoEllipsis = true;
        b.Click += click;
        return b;
    }

    CheckBox MakeCheck(string text, bool on)
    {
        return new CheckBox { Text = text, Checked = on, AutoSize = true, ForeColor = CFg, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
    }

    ContextMenuStrip MakeMenu()
    {
        EnsureFonts();
        var m = new ContextMenuStrip { ShowImageMargin = false, Font = fMenu };
        m.Renderer = menuRenderer;
        m.BackColor = CPanel;
        m.ForeColor = CFg;
        return m;
    }

    ToolStripMenuItem MakeSubMenu(string text)
    {
        EnsureFonts();
        var sub = new ToolStripMenuItem(text) { ForeColor = CFg, BackColor = CPanel };
        var dd = sub.DropDown as ToolStripDropDownMenu;
        if (dd != null)
        {
            dd.ShowImageMargin = false;
            dd.BackColor = CPanel;
            dd.ForeColor = CFg;
            dd.Font = fMenu;
            dd.Renderer = menuRenderer;
        }
        return sub;
    }

    Form MakeDlg(string title, int w, int h, int minW, int minH)
    {
        var f = new Form
        {
            Text = title,
            AutoScaleDimensions = new SizeF(96f, 96f),
            AutoScaleMode = AutoScaleMode.Dpi,
            ClientSize = new Size(w, h),
            MinimumSize = new Size(minW, minH),
            StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false,
            BackColor = CBg,
            ForeColor = CFg,
            Font = Font,
            Icon = Icon,
            KeyPreview = true
        };
        f.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape && f.CancelButton == null)
            {
                f.Close();
                e.Handled = true;
            }
            else if (e.Control && e.KeyCode == Keys.F)
            {
                TextBox found = FindFirstSearchBox(f);
                if (found != null) { found.Focus(); found.SelectAll(); e.Handled = true; }
            }
            else if (e.KeyCode == Keys.F5)
            {
                Button refBtn = FindRefreshButton(f);
                if (refBtn != null && refBtn.Enabled) { refBtn.PerformClick(); e.Handled = true; }
            }
        };
        ApplyDarkTitleBar(f);
        return f;
    }

    static TextBox FindFirstSearchBox(Control root)
    {
        foreach (Control c in root.Controls)
        {
            var tb = c as TextBox;
            if (tb != null && !tb.ReadOnly && !tb.Multiline && tb.Visible && tb.Enabled) return tb;
            if (c.HasChildren) { var r = FindFirstSearchBox(c); if (r != null) return r; }
        }
        return null;
    }

    static Button FindRefreshButton(Control root)
    {
        foreach (Control c in root.Controls)
        {
            var b = c as Button;
            if (b != null && b.Visible && (b.Text == "Обновить" || b.Text == "Пересчитать" || b.Text == "Перечитать")) return b;
            if (c.HasChildren) { var r = FindRefreshButton(c); if (r != null) return r; }
        }
        return null;
    }

    TextBox MakeSearch(Point loc, int w)
    {
        var tb = new TextBox
        {
            Location = loc,
            Size = new Size(w, 28),
            BackColor = CField,
            ForeColor = CFg,
            BorderStyle = BorderStyle.FixedSingle,
            Font = fSearch,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        SetPlaceholder(tb, "Фильтр...");
        SetTextBoxPadding(tb, 6);
        return tb;
    }

    Label MakeStatusLabel(Point loc, int w)
    {
        return new Label
        {
            Text = "",
            ForeColor = CDim,
            AutoSize = false,
            Size = new Size(w, 24),
            Location = loc,
            Font = fSmall,
            Anchor = AnchorBL | AnchorStyles.Right,
            TextAlign = ContentAlignment.MiddleLeft
        };
    }

    ListView MakeListView() { return MakeListView(true); }

    ListView MakeListView(bool sortable)
    {
        EnsureFonts();
        var lv = new BufferedListView
        {
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
            BorderStyle = BorderStyle.None,
            BackColor = CPanel,
            ForeColor = CFg,
            OwnerDraw = true,
            SmallImageList = lvRowHeightImg
        };
        if (sortable)
        {
            var sorter = new ListViewColumnSorter();
            lv.ListViewItemSorter = sorter;
            lv.ColumnClick += delegate(object s, ColumnClickEventArgs e)
            {
                if (sorter.Column == e.Column) sorter.Ascending = !sorter.Ascending;
                else { sorter.Column = e.Column; sorter.Ascending = true; }
                lv.Sort();
                lv.Invalidate();
            };
        }
        lv.DrawColumnHeader += DrawHeader;
        lv.DrawItem += delegate(object s, DrawListViewItemEventArgs e) { };
        lv.DrawSubItem += DrawSub;
        lv.SizeChanged += delegate { FitLast(lv); };
        lv.VisibleChanged += delegate { FitLast(lv); };
        lv.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.C) { CopyLv(lv, false); e.Handled = true; e.SuppressKeyPress = true; }
        };
        ContextMenuStrip defMenu = null;
        lv.MouseUp += delegate(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right || lv.ContextMenuStrip != null) return;
            if (defMenu == null)
            {
                defMenu = MakeMenu();
                defMenu.Items.Add("Копировать строку (Ctrl+C)", null, delegate { CopyLv(lv, false); });
                defMenu.Items.Add("Копировать всё", null, delegate { CopyLv(lv, true); });
                defMenu.Items.Add("Сохранить в CSV...", null, delegate { SaveLvCsv(lv); });
                lv.Disposed += delegate { if (defMenu != null) { defMenu.Dispose(); defMenu = null; } };
            }
            var hit = lv.GetItemAt(e.X, e.Y);
            if (hit != null) hit.Selected = true;
            defMenu.Items[0].Enabled = lv.SelectedItems.Count > 0;
            defMenu.Items[1].Enabled = defMenu.Items[2].Enabled = lv.Items.Count > 0;
            defMenu.Show(lv, e.Location);
        };
        return lv;
    }

    static string LvText(ListView lv, bool all)
    {
        var sb = new StringBuilder();
        var hdr = new List<string>();
        foreach (ColumnHeader c in lv.Columns) hdr.Add(c.Text);
        if (all) sb.AppendLine(string.Join("\t", hdr.ToArray()));
        System.Collections.IEnumerable items = all ? (System.Collections.IEnumerable)lv.Items : (System.Collections.IEnumerable)lv.SelectedItems;
        foreach (ListViewItem it in items)
        {
            var cells = new List<string>();
            foreach (ListViewItem.ListViewSubItem si in it.SubItems) cells.Add((si.Text ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " "));
            sb.AppendLine(string.Join("\t", cells.ToArray()));
        }
        return sb.ToString();
    }

    static void CopyLv(ListView lv, bool all)
    {
        string t = LvText(lv, all);
        if (t.Trim().Length == 0) return;
        try { Clipboard.SetText(t); } catch { }
    }

    static void SaveLvCsv(ListView lv)
    {
        using (var d = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "export.csv" })
        {
            if (d.ShowDialog() != DialogResult.OK) return;
            var sb = new StringBuilder();
            var hdr = new List<string>();
            foreach (ColumnHeader c in lv.Columns) hdr.Add(CsvCell(c.Text));
            sb.AppendLine(string.Join(";", hdr.ToArray()));
            foreach (ListViewItem it in lv.Items)
            {
                var cells = new List<string>();
                foreach (ListViewItem.ListViewSubItem si in it.SubItems) cells.Add(CsvCell(si.Text));
                sb.AppendLine(string.Join(";", cells.ToArray()));
            }
            try { File.WriteAllText(d.FileName, sb.ToString(), new UTF8Encoding(true)); }
            catch (Exception ex) { MessageBox.Show("Не удалось сохранить: " + ex.Message); }
        }
    }

    static string CsvCell(string s)
    {
        s = s ?? "";
        if (s.IndexOfAny(new[] { ';', '"', '\r', '\n' }) >= 0) s = "\"" + s.Replace("\"", "\"\"") + "\"";
        return s;
    }

    static void FitLast(ListView lv)
    {
        int n = lv.Columns.Count;
        if (n == 0 || lv.ClientSize.Width <= 0) return;
        int sum = 0;
        for (int i = 0; i < n - 1; i++) sum += lv.Columns[i].Width;
        lv.Columns[n - 1].Width = Math.Max(40, lv.ClientSize.Width - sum);
    }

    void DrawHeader(object s, DrawListViewColumnHeaderEventArgs e)
    {
        var lv = s as ListView;
        var sorter = lv != null ? lv.ListViewItemSorter as ListViewColumnSorter : null;
        bool isSorted = sorter != null && sorter.Column == e.ColumnIndex;
        string text = e.Header.Text + (isSorted ? (sorter.Ascending ? "  ▲" : "  ▼") : "");
        using (var br = new SolidBrush(CField)) e.Graphics.FillRectangle(br, e.Bounds);
        using (var pen = new Pen(CBorder, 1f))
            e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        var r = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, text, fHead, r, isSorted ? CFg : CDim,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    void DrawSub(object s, DrawListViewSubItemEventArgs e)
    {
        var lv = (ListView)s;
        bool sel = e.Item.Selected;
        Color back = sel ? CAccentMuted : (e.ItemIndex % 2 == 0 ? CPanel : CAlt);
        using (var br = new SolidBrush(back)) e.Graphics.FillRectangle(br, e.Bounds);
        if (sel && e.ColumnIndex == 0)
            using (var bar = new SolidBrush(CAccent))
                e.Graphics.FillRectangle(bar, e.Bounds.X, e.Bounds.Y + 3, 2, e.Bounds.Height - 6);
        if (!sel)
            using (var pen = new Pen(CRowLine, 1f))
                e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        Color fore = CFg;
        if (e.Item.Tag is Color) fore = (Color)e.Item.Tag;
        else if (lv == list && e.ColumnIndex == 2 && e.Item.Tag is bool && (bool)e.Item.Tag) fore = CGood;
        else if (lv == list && e.ColumnIndex == 2) fore = CDim;
        else if (lv == list && (e.ColumnIndex == 0 || e.ColumnIndex == 3 || e.ColumnIndex == 4)) fore = CDim;
        var r = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, e.SubItem.Text, lv.Font, r, fore,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    void FitColumns()
    {
        int w = list.ClientSize.Width;
        int id = 56, state = 104, idle = 104, sess = 116;
        int user = Math.Max(110, w - id - state - idle - sess);
        list.Columns[0].Width = id;
        list.Columns[1].Width = user;
        list.Columns[2].Width = state;
        list.Columns[3].Width = idle;
        list.Columns[4].Width = Math.Max(10, w - id - user - state - idle);
    }

    string Prompt(string title, string label, string[] choices, string initial, string okText)
    {
        using (var f = MakeDlg(title, 456, 170, 456, 170))
        {
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MaximizeBox = false; f.MinimizeBox = false;
            var l = new Label { Text = label, AutoSize = false, Size = new Size(416, 22), Location = new Point(20, 16), ForeColor = CDim, Font = fSmall };
            Control input;
            if (choices != null)
            {
                var cb = new ComboBox { Location = new Point(20, 44), Size = new Size(416, 28), BackColor = CField, ForeColor = CFg, FlatStyle = FlatStyle.Flat };
                cb.Items.AddRange(choices);
                cb.Text = initial;
                input = cb;
            }
            else
            {
                var tb = new TextBox { Location = new Point(20, 44), Size = new Size(416, 28), BackColor = CField, ForeColor = CFg, BorderStyle = BorderStyle.FixedSingle, Text = initial };
                SetTextBoxPadding(tb, 6);
                input = tb;
            }
            var ok = MakeButton(okText, CAccent, Color.White);
            ok.Location = new Point(306, 112); ok.Size = new Size(130, 36); ok.DialogResult = DialogResult.OK;
            var cancel = MakeButton("Отмена", CTool, CFg);
            cancel.Location = new Point(206, 112); cancel.Size = new Size(92, 36); cancel.DialogResult = DialogResult.Cancel;
            f.Controls.AddRange(new Control[] { l, input, ok, cancel });
            f.AcceptButton = ok; f.CancelButton = cancel;
            return f.ShowDialog(this) == DialogResult.OK ? input.Text : null;
        }
    }
}
