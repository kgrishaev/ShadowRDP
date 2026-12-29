using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

partial class MainForm
{
    // ---------- тема и общие шрифты ----------
    public static Color CBg, CPanel, CField, CFg, CDim, CAlt, CTool, CToolHover, CBorder, CDisabledBg, CRowLine;
    public static Color CAccent, CAccentDark, CGood, CGoodBtn, CBad, CWarn;
    public static bool Dark = true;

    static Font fSmall, fHead, fTreeGroup, fMenu, fSearch, fMono, fBtn;
    static ImageList lvRowHeightImg;
    static ToolStripProfessionalRenderer menuRenderer;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    const int EM_SETCUEBANNER = 0x1501;
    const int TVM_SETEXTENDEDSTYLE = 0x112C;
    const int TVS_EX_DOUBLEBUFFER = 0x0004;

    static void EnableTreeDoubleBuffer(TreeView tv)
    {
        if (tv == null) return;
        EventHandler apply = delegate
        {
            try { if (tv.IsHandleCreated) SendMessage(tv.Handle, TVM_SETEXTENDEDSTYLE, (IntPtr)TVS_EX_DOUBLEBUFFER, (IntPtr)TVS_EX_DOUBLEBUFFER); } catch { }
        };
        if (tv.IsHandleCreated) apply(tv, EventArgs.Empty);
        else tv.HandleCreated += apply;
    }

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

    static void EnsureFonts()
    {
        if (fSmall != null) return;
        fSmall = new Font("Segoe UI", 8.8f);
        fHead = new Font("Segoe UI Semibold", 8.8f);
        fTreeGroup = new Font("Segoe UI Semibold", 9.8f);
        fMenu = new Font("Segoe UI", 9.5f);
        fSearch = new Font("Segoe UI", 10.5f);
        fBtn = new Font("Segoe UI Semibold", 9.2f);
        fMono = new Font("Consolas", 9.5f);
        lvRowHeightImg = new ImageList { ImageSize = new Size(1, 26) };
        menuRenderer = new ToolStripProfessionalRenderer(new ThemeColors());
    }

    public static void SetTheme(bool dark)
    {
        Dark = dark;
        if (dark)
        {
            CBg = Color.FromArgb(20, 22, 29);
            CPanel = Color.FromArgb(29, 32, 42);
            CField = Color.FromArgb(37, 41, 54);
            CAlt = Color.FromArgb(33, 37, 48);
            CFg = Color.FromArgb(236, 239, 246);
            CDim = Color.FromArgb(142, 150, 170);
            CTool = Color.FromArgb(46, 51, 67);
            CToolHover = Color.FromArgb(60, 67, 88);
            CBorder = Color.FromArgb(52, 58, 76);
            CDisabledBg = Color.FromArgb(33, 36, 46);
            CRowLine = Color.FromArgb(40, 44, 58);

            CAccent = Color.FromArgb(78, 140, 255);
            CAccentDark = Color.FromArgb(52, 106, 212);
            CGood = Color.FromArgb(72, 206, 130);
            CGoodBtn = Color.FromArgb(44, 168, 102);
            CBad = Color.FromArgb(234, 92, 100);
            CWarn = Color.FromArgb(242, 182, 74);
        }
        else
        {
            CBg = Color.FromArgb(241, 244, 249);
            CPanel = Color.FromArgb(255, 255, 255);
            CField = Color.FromArgb(246, 248, 252);
            CAlt = Color.FromArgb(248, 249, 253);
            CFg = Color.FromArgb(26, 30, 40);
            CDim = Color.FromArgb(104, 112, 134);
            CTool = Color.FromArgb(230, 235, 245);
            CToolHover = Color.FromArgb(215, 223, 238);
            CBorder = Color.FromArgb(218, 224, 236);
            CDisabledBg = Color.FromArgb(236, 239, 246);
            CRowLine = Color.FromArgb(236, 239, 246);

            CAccent = Color.FromArgb(47, 111, 237);
            CAccentDark = Color.FromArgb(35, 89, 198);
            CGood = Color.FromArgb(24, 148, 80);
            CGoodBtn = Color.FromArgb(28, 152, 84);
            CBad = Color.FromArgb(214, 58, 66);
            CWarn = Color.FromArgb(196, 122, 0);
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
        bool subtle = (c == CTool || c == CField);
        var b = new RoundedButton
        {
            Text = text,
            BaseColor = c,
            BaseFore = fore,
            HoverColor = subtle ? CToolHover : (Dark ? ControlPaint.Light(c, 0.14f) : ControlPaint.Dark(c, 0.08f)),
            DownColor = ControlPaint.Dark(c, 0.12f),
            BorderColor = subtle ? CBorder : Color.Transparent,
            CornerRadius = 6,
            Font = fBtn
        };
        return b;
    }

    Button MakeTool(string text, EventHandler click)
    {
        var b = MakeButton(text, CTool, CFg);
        b.Font = fSmall;
        b.Dock = DockStyle.Fill;
        b.Margin = new Padding(0, 0, 6, 0);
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
        };
        ApplyDarkTitleBar(f);
        return f;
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
        Color back = sel ? CAccentDark : (e.ItemIndex % 2 == 0 ? CPanel : CAlt);
        using (var br = new SolidBrush(back)) e.Graphics.FillRectangle(br, e.Bounds);
        if (!sel)
            using (var pen = new Pen(CRowLine, 1f))
                e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
        Color fore = sel ? Color.White : CFg;
        if (e.Item.Tag is Color) fore = sel ? Color.White : (Color)e.Item.Tag;
        else if (lv == list && e.ColumnIndex == 2 && e.Item.Tag is bool && (bool)e.Item.Tag) fore = sel ? Color.White : CGood;
        else if (lv == list && e.ColumnIndex == 2 && !sel) fore = CDim;
        var r = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, e.SubItem.Text, lv.Font, r, fore,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    void FitColumns()
    {
        int w = list.ClientSize.Width;
        int id = 60, state = 100, idle = 108, sess = 110;
        int user = Math.Max(110, w - id - state - idle - sess);
        list.Columns[0].Width = id;
        list.Columns[1].Width = user;
        list.Columns[2].Width = state;
        list.Columns[3].Width = idle;
        list.Columns[4].Width = Math.Max(10, w - id - user - state - idle);
    }

    string Prompt(string title, string label, string[] choices, string initial, string okText)
    {
        using (var f = MakeDlg(title, 450, 168, 450, 168))
        {
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MaximizeBox = false; f.MinimizeBox = false;
            var l = new Label { Text = label, AutoSize = false, Size = new Size(410, 22), Location = new Point(20, 16), ForeColor = CDim, Font = fSmall };
            Control input;
            if (choices != null)
            {
                var cb = new ComboBox { Location = new Point(20, 44), Size = new Size(410, 28), BackColor = CField, ForeColor = CFg, FlatStyle = FlatStyle.Flat };
                cb.Items.AddRange(choices);
                cb.Text = initial;
                input = cb;
            }
            else
                input = new TextBox { Location = new Point(20, 44), Size = new Size(410, 28), BackColor = CField, ForeColor = CFg, BorderStyle = BorderStyle.FixedSingle, Text = initial };
            var ok = MakeButton(okText, CAccent, Color.White);
            ok.Location = new Point(300, 110); ok.Size = new Size(130, 36); ok.DialogResult = DialogResult.OK;
            var cancel = MakeButton("Отмена", CTool, CFg);
            cancel.Location = new Point(200, 110); cancel.Size = new Size(92, 36); cancel.DialogResult = DialogResult.Cancel;
            f.Controls.AddRange(new Control[] { l, input, ok, cancel });
            f.AcceptButton = ok; f.CancelButton = cancel;
            return f.ShowDialog(this) == DialogResult.OK ? input.Text : null;
        }
    }
}
