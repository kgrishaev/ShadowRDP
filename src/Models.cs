using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class Sess
{
    public string Id, User, State, Name;
}

class PcEntry
{
    public string Group, Name;
}

class AppEntry
{
    public string Name, Version, Publisher, Uninstall, Quiet, Key;
}

class AutoEntry
{
    public string Source, Name, Command, RegSub, FilePath;
}

class ProcEntry
{
    public string Name, Path;
    public uint Pid, Threads, Session;
    public double Cpu;        // % от всех ядер, -1 = ещё не измерено
    public double Mem;        // МБ
    public ulong CpuTime;     // 100-нс интервалы
    public DateTime Started;  // MinValue = неизвестно
}

class UpdInfo
{
    public string Tag, ExeUrl, ShaUrl, Notes;
    public Version Ver;
}

class Info
{
    public bool Up, Port;
    public string PingInfo = "", Ip, Os, User, Mac, WmiError;
    public int Build;
    public DateTime? Boot;
    public int Cpu = -1;
    public double? CpuTemp;
    public string CpuTempSource;
    public double RamTotalMb, RamFreeMb, DiskTotalGb, DiskFreeGb;
    public string DiskHealth;
    public int DiskHealthSev = -1; // -1 неизвестно, 0 OK, 1 предупреждение, 2 ошибка
    public int? MaxDiskTemp;
    public int? Shadow;
}

class ThemeColors : ProfessionalColorTable
{
    public override Color MenuItemSelected { get { return MainForm.CToolHover; } }
    public override Color MenuItemBorder { get { return MainForm.CBorder; } }
    public override Color MenuBorder { get { return MainForm.CBorder; } }
    public override Color ToolStripDropDownBackground { get { return MainForm.CPanel; } }
    public override Color ImageMarginGradientBegin { get { return MainForm.CPanel; } }
    public override Color ImageMarginGradientMiddle { get { return MainForm.CPanel; } }
    public override Color ImageMarginGradientEnd { get { return MainForm.CPanel; } }
    public override Color SeparatorDark { get { return MainForm.CBorder; } }
    public override Color SeparatorLight { get { return MainForm.CBorder; } }
    public override Color MenuItemSelectedGradientBegin { get { return MainForm.CToolHover; } }
    public override Color MenuItemSelectedGradientEnd { get { return MainForm.CToolHover; } }
    public override Color MenuItemPressedGradientBegin { get { return MainForm.CTool; } }
    public override Color MenuItemPressedGradientEnd { get { return MainForm.CTool; } }
}

class BufferedListView : ListView
{
    public BufferedListView()
    {
        DoubleBuffered = true;
    }
}

class ListViewColumnSorter : System.Collections.IComparer
{
    public int Column = -1;
    public bool Ascending = true;

    public int Compare(object x, object y)
    {
        if (Column < 0) return 0;
        var a = (ListViewItem)x;
        var b = (ListViewItem)y;
        string sa = Column < a.SubItems.Count ? (a.SubItems[Column].Text ?? "") : "";
        string sb = Column < b.SubItems.Count ? (b.SubItems[Column].Text ?? "") : "";
        int r;
        double da, db;
        if (double.TryParse(sa.Replace(" ", ""), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.CurrentCulture, out da) &&
            double.TryParse(sb.Replace(" ", ""), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.CurrentCulture, out db))
            r = da.CompareTo(db);
        else
            r = string.Compare(sa, sb, StringComparison.OrdinalIgnoreCase);
        return Ascending ? r : -r;
    }
}

static class DrawUtil
{
    public static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var gp = new GraphicsPath();
        if (radius <= 0.5f) { gp.AddRectangle(r); return gp; }
        float d = radius * 2f;
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        gp.AddArc(r.X, r.Y, d, d, 180, 90);
        gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        gp.CloseFigure();
        return gp;
    }
}

class RoundedButton : Button
{
    public Color BaseColor;
    public Color HoverColor;
    public Color DownColor;
    public Color BaseFore;
    public Color BorderColor = Color.Transparent;
    public int CornerRadius = 5;
    bool hovered, pressed;

    public RoundedButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
    }

    protected override bool ShowFocusCues { get { return false; } }
    protected override void OnPaintBackground(PaintEventArgs pevent) { }

    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs mevent) { if (mevent.Button == MouseButtons.Left) { pressed = true; Invalidate(); } base.OnMouseDown(mevent); }
    protected override void OnMouseUp(MouseEventArgs mevent) { pressed = false; Invalidate(); base.OnMouseUp(mevent); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    Color ResolveParentBg()
    {
        var cp = Parent as CardPanel;
        if (cp != null) { Color fc = cp.FillColor; return fc.IsEmpty ? MainForm.CPanel : fc; }
        if (Parent != null && Parent.BackColor.A == 255) return Parent.BackColor;
        return MainForm.CBg;
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = new SolidBrush(ResolveParentBg())) g.FillRectangle(bg, ClientRectangle);

        Color fill = Enabled ? (pressed ? DownColor : (hovered ? HoverColor : BaseColor)) : MainForm.CDisabledBg;
        Color fore = Enabled ? BaseFore : MainForm.CMuted;

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var gp = DrawUtil.RoundRect(rect, CornerRadius))
        {
            using (var br = new SolidBrush(fill)) g.FillPath(br, gp);
            Color bdr = Enabled ? (Focused ? MainForm.CAccent : BorderColor) : MainForm.CBorderSubtle;
            if (bdr != Color.Transparent)
                using (var pen = new Pen(bdr, Focused && Enabled ? 1.5f : 1f)) g.DrawPath(pen, gp);
        }

        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(g, Text, Font, new Rectangle(3, 0, Width - 6, Height), fore, flags);
    }
}

class CardPanel : Panel
{
    public int CornerRadius = 6;
    public Color FillColor = Color.Empty;
    public Color BorderColor = Color.Empty;

    public CardPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = MainForm.CPanel;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color parentBg = Parent != null ? Parent.BackColor : MainForm.CBg;
        using (var pbg = new SolidBrush(parentBg)) g.FillRectangle(pbg, ClientRectangle);

        Color fill = FillColor.IsEmpty ? MainForm.CPanel : FillColor;
        Color bdr = BorderColor.IsEmpty ? MainForm.CBorder : BorderColor;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var gp = DrawUtil.RoundRect(rect, CornerRadius))
        {
            using (var br = new SolidBrush(fill)) g.FillPath(br, gp);
            using (var pen = new Pen(bdr, 1f)) g.DrawPath(pen, gp);
        }
    }
}

// Контейнер для TextBox с аккуратной 1px рамкой, отступами, подсветкой фокуса и опциональной кнопкой очистки
class InputFrame : Panel
{
    public readonly TextBox Inner;
    Label btnClear;
    bool focused;

    public InputFrame(TextBox tb, bool withClear)
    {
        Inner = tb;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = MainForm.CField;
        tb.BorderStyle = BorderStyle.None;
        tb.BackColor = MainForm.CField;
        tb.ForeColor = MainForm.CFg;
        Controls.Add(tb);

        if (withClear)
        {
            btnClear = new Label
            {
                Text = "×",
                ForeColor = MainForm.CDim,
                BackColor = MainForm.CField,
                Font = new Font("Segoe UI", 11f),
                TextAlign = ContentAlignment.MiddleCenter,
                Size = new Size(22, 22),
                Cursor = Cursors.Hand,
                Visible = false
            };
            btnClear.MouseEnter += delegate { btnClear.ForeColor = MainForm.CFg; };
            btnClear.MouseLeave += delegate { btnClear.ForeColor = MainForm.CDim; };
            btnClear.Click += delegate { Inner.Text = ""; Inner.Focus(); };
            Controls.Add(btnClear);
            tb.TextChanged += delegate { if (btnClear != null) btnClear.Visible = tb.Text.Length > 0; LayoutInner(); };
        }

        tb.GotFocus += delegate { focused = true; Invalidate(); };
        tb.LostFocus += delegate { focused = false; Invalidate(); };
        Click += delegate { tb.Focus(); };
        SizeChanged += delegate { LayoutInner(); };
        LayoutInner();
    }

    void LayoutInner()
    {
        if (Inner == null) return;
        int rightPad = (btnClear != null && btnClear.Visible) ? 26 : 8;
        int innerH = Inner.PreferredHeight;
        int top = Math.Max(2, (Height - innerH) / 2);
        Inner.Location = new Point(9, top);
        Inner.Width = Math.Max(20, Width - 9 - rightPad);
        if (btnClear != null)
            btnClear.Location = new Point(Width - 25, Math.Max(1, (Height - btnClear.Height) / 2));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color parentBg = Parent != null ? Parent.BackColor : MainForm.CBg;
        using (var pbg = new SolidBrush(parentBg)) g.FillRectangle(pbg, ClientRectangle);
        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var gp = DrawUtil.RoundRect(rect, 5))
        {
            using (var br = new SolidBrush(MainForm.CField)) g.FillPath(br, gp);
            using (var pen = new Pen(focused ? MainForm.CAccent : MainForm.CBorder, focused ? 1.4f : 1f))
                g.DrawPath(pen, gp);
        }
    }
}

// Кастомное дерево ПК: чёткие векторные статусные точки, счётчики групп, hover и акцентная полоска выбора
class PcTreeView : TreeView
{
    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    const int TVM_SETEXTENDEDSTYLE = 0x112C;
    const int TVS_EX_DOUBLEBUFFER = 0x0004;

    public Func<string, bool> IsOnline;
    public Func<string, bool> IsWatched;
    public Func<string, string> GetGroupCount;
    TreeNode hoverNode;

    public PcTreeView()
    {
        DrawMode = TreeViewDrawMode.OwnerDrawAll;
        FullRowSelect = true;
        ShowLines = false;
        ShowRootLines = false;
        ShowPlusMinus = false;
        HideSelection = false;
        BorderStyle = BorderStyle.None;
        ShowNodeToolTips = true;
        ItemHeight = 28;
        Indent = 14;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try { SendMessage(Handle, TVM_SETEXTENDEDSTYLE, (IntPtr)TVS_EX_DOUBLEBUFFER, (IntPtr)TVS_EX_DOUBLEBUFFER); } catch { }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var n = GetNodeAt(e.Location);
        if (n != hoverNode)
        {
            hoverNode = n;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (hoverNode != null) { hoverNode = null; Invalidate(); }
    }

    protected override void OnNodeMouseClick(TreeNodeMouseClickEventArgs e)
    {
        base.OnNodeMouseClick(e);
        if (e.Button == MouseButtons.Left && e.Node != null && (e.Node.Tag as string) != null && e.X < 28)
        {
            if (e.Node.IsExpanded) e.Node.Collapse();
            else e.Node.Expand();
        }
    }

    protected override void OnDrawNode(DrawTreeNodeEventArgs e)
    {
        if (e.Bounds.Height <= 0 || e.Bounds.Width <= 0) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var row = new Rectangle(0, e.Bounds.Y, ClientSize.Width, e.Bounds.Height);
        bool selected = (e.State & TreeNodeStates.Selected) != 0;
        bool hovered = (e.Node == hoverNode) && !selected;
        var pe = e.Node.Tag as PcEntry;
        bool isGroup = pe == null && (e.Node.Tag as string) != null;

        Color bg = selected ? MainForm.CAccentMuted : (hovered ? MainForm.CSideHover : BackColor);
        using (var br = new SolidBrush(bg)) g.FillRectangle(br, row);

        if (selected)
        {
            using (var bar = new SolidBrush(MainForm.CAccent))
                g.FillRectangle(bar, 0, row.Y + 4, 3, row.Height - 8);
        }

        if (isGroup)
        {
            string grpName = ((string)e.Node.Tag).Substring(2);
            string badge = GetGroupCount != null ? GetGroupCount(grpName) : "";

            // Векторный шеврон
            int cx = 12, cy = row.Y + row.Height / 2;
            using (var pen = new Pen(MainForm.CDim, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                if (e.Node.IsExpanded)
                {
                    g.DrawLine(pen, cx - 3, cy - 1.5f, cx, cy + 2f);
                    g.DrawLine(pen, cx, cy + 2f, cx + 3, cy - 1.5f);
                }
                else
                {
                    g.DrawLine(pen, cx - 1.5f, cy - 3, cx + 2f, cy);
                    g.DrawLine(pen, cx + 2f, cy, cx - 1.5f, cy + 3);
                }
            }

            int badgeW = 0;
            if (!string.IsNullOrEmpty(badge))
            {
                var sz = TextRenderer.MeasureText(g, badge, MainForm.FSmall);
                badgeW = sz.Width + 10;
                var brRect = new RectangleF(row.Right - badgeW - 8, row.Y + (row.Height - 18) / 2f, badgeW, 18);
                using (var gp = DrawUtil.RoundRect(brRect, 4))
                using (var br = new SolidBrush(MainForm.CField))
                    g.FillPath(br, gp);
                TextRenderer.DrawText(g, badge, MainForm.FSmall,
                    new Rectangle((int)brRect.X, (int)brRect.Y, (int)brRect.Width, (int)brRect.Height),
                    MainForm.CDim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }

            var textRect = new Rectangle(24, row.Y, row.Width - 36 - badgeW, row.Height);
            TextRenderer.DrawText(g, grpName, MainForm.FTreeGroup, textRect, selected ? MainForm.CFg : MainForm.CDim,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        else if (pe != null)
        {
            bool up = IsOnline != null && IsOnline(pe.Name);
            bool watched = IsWatched != null && IsWatched(pe.Name);

            // Векторная точка статуса
            float dotX = 24f, dotY = row.Y + (row.Height - 7f) / 2f;
            Color dotCol = up ? MainForm.CGood : MainForm.CMuted;
            using (var br = new SolidBrush(dotCol))
                g.FillEllipse(br, dotX, dotY, 7f, 7f);
            if (watched)
            {
                using (var pen = new Pen(MainForm.CWarn, 1.3f))
                    g.DrawEllipse(pen, dotX - 2f, dotY - 2f, 11f, 11f);
            }

            var textRect = new Rectangle(38, row.Y, row.Width - 46, row.Height);
            Color fg = selected ? MainForm.CFg : (up ? MainForm.CFg : MainForm.CDim);
            TextRenderer.DrawText(g, pe.Name, Font, textRect, fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}

// Структурированная карточка телеметрии выбранного ПК (без перекрытий и обрезания)
class PcSummaryPanel : CardPanel
{
    string statePc;
    Info stateInfo;
    bool stateLoading;
    bool stateWin7;
    int stateMode;
    bool stateNoConsent;
    string stateNote;

    public PcSummaryPanel()
    {
        CornerRadius = 6;
    }

    public void SetEmpty()
    {
        statePc = null; stateInfo = null; stateLoading = false; stateNote = null;
        Invalidate();
    }

    public void SetLoading(string pc)
    {
        statePc = pc; stateInfo = null; stateLoading = true; stateNote = null;
        Invalidate();
    }

    public void SetData(string pc, Info info, bool w7, int mode, bool noConsent, string note)
    {
        statePc = pc; stateInfo = info; stateLoading = false;
        stateWin7 = w7; stateMode = mode; stateNoConsent = noConsent; stateNote = note;
        Invalidate();
    }

    static Color LoadColor(double pct)
    {
        return pct >= 90 ? MainForm.CBad : (pct >= 75 ? MainForm.CWarn : MainForm.CGood);
    }

    void DrawMetric(Graphics g, int x, int y, int w, string label, string value, double pct, Color barColor)
    {
        TextRenderer.DrawText(g, label, MainForm.FSmall, new Rectangle(x, y, 52, 16), MainForm.CDim,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, value, MainForm.FHead, new Rectangle(x + 48, y, w - 48, 16), MainForm.CFg,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        var track = new RectangleF(x, y + 19, w, 4.5f);
        using (var gp = DrawUtil.RoundRect(track, 2.2f))
        using (var br = new SolidBrush(MainForm.CField))
            g.FillPath(br, gp);

        if (pct >= 0)
        {
            float fillW = Math.Max(4f, (float)(Math.Min(100.0, Math.Max(0.0, pct)) / 100.0) * w);
            var fillR = new RectangleF(x, y + 19, fillW, 4.5f);
            using (var gp = DrawUtil.RoundRect(fillR, 2.2f))
            using (var br = new SolidBrush(barColor))
                g.FillPath(br, gp);
        }
    }

    int DrawChip(Graphics g, int x, int y, int maxRight, string text, Color fg, Color border)
    {
        if (string.IsNullOrEmpty(text)) return x;
        var sz = TextRenderer.MeasureText(g, text, MainForm.FSmall);
        int w = sz.Width + 12;
        if (x + w > maxRight) return x;
        var r = new RectangleF(x, y, w, 21);
        using (var gp = DrawUtil.RoundRect(r, 4))
        {
            using (var br = new SolidBrush(MainForm.CField)) g.FillPath(br, gp);
            using (var pen = new Pen(border, 1f)) g.DrawPath(pen, gp);
        }
        TextRenderer.DrawText(g, text, MainForm.FSmall, new Rectangle(x, y, w, 21), fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        return x + w + 6;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        int padX = 14, padY = 11;
        int usableW = Width - padX * 2;
        if (usableW < 100) return;

        if (stateLoading)
        {
            using (var br = new SolidBrush(MainForm.CAccent))
                g.FillEllipse(br, padX, Height / 2f - 4f, 8f, 8f);
            TextRenderer.DrawText(g, "Подключаюсь и собираю телеметрию " + statePc + " ...", MainForm.FBody,
                new Rectangle(padX + 16, 0, usableW - 16, Height), MainForm.CDim,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            return;
        }

        if (stateInfo == null)
        {
            TextRenderer.DrawText(g, "Выберите компьютер в списке слева или введите имя / IP и нажмите Enter",
                MainForm.FHead, new Rectangle(padX, padY + 24, usableW, 22), MainForm.CFg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, "Здесь появится статус сети, нагрузка CPU/RAM/диска, состояние SMART, политика Shadow и заметки.",
                MainForm.FSmall, new Rectangle(padX, padY + 48, usableW, 22), MainForm.CDim,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            return;
        }

        var i = stateInfo;
        // 1. Заголовок: точка статуса + имя ПК + IP/пинг + ОС/аптайм (справа оставляем 108px под кнопку "Копировать")
        int titleMaxW = usableW - 108;
        using (var br = new SolidBrush(i.Up ? MainForm.CGood : MainForm.CBad))
            g.FillEllipse(br, padX, padY + 7, 8, 8);

        var pcSz = TextRenderer.MeasureText(g, statePc, MainForm.FTitleSm);
        TextRenderer.DrawText(g, statePc, MainForm.FTitleSm, new Rectangle(padX + 14, padY, Math.Min(pcSz.Width + 4, titleMaxW), 22),
            MainForm.CFg, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        string netLine = i.Up
            ? ((i.Ip ?? "") + (string.IsNullOrEmpty(i.PingInfo) ? "" : "  ·  " + i.PingInfo))
            : ("офлайн  ·  " + i.PingInfo);
        if (!string.IsNullOrEmpty(i.User)) netLine += "  ·  " + i.User;
        int metaX = padX + 14 + Math.Min(pcSz.Width + 10, titleMaxW);
        if (metaX < padX + titleMaxW)
        {
            TextRenderer.DrawText(g, netLine, MainForm.FSmall, new Rectangle(metaX, padY + 2, padX + titleMaxW - metaX, 20),
                i.Up ? MainForm.CDim : MainForm.CBad, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        // Подстрока ОС + аптайм + MAC
        string osLine = "";
        if (!string.IsNullOrEmpty(i.Os))
        {
            osLine = i.Os + (i.Build > 0 ? " (" + i.Build + ")" : "");
            if (i.Boot.HasValue)
            {
                var t = DateTime.Now - i.Boot.Value;
                string upStr = t.TotalDays >= 1 ? (int)t.TotalDays + " д " + t.Hours + " ч" : t.Hours + " ч " + t.Minutes + " мин";
                osLine += "   ·   Аптайм " + upStr;
            }
            if (!string.IsNullOrEmpty(i.Mac)) osLine += "   ·   " + i.Mac;
        }
        else if (i.WmiError != null)
        {
            osLine = "WMI: " + i.WmiError;
        }
        TextRenderer.DrawText(g, osLine, MainForm.FSmall, new Rectangle(padX, padY + 24, usableW - 108, 18),
            i.Os != null ? MainForm.CDim : MainForm.CBad, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        // 2. Полосы метрик (CPU / RAM / Диск C:)
        int metricsY = padY + 48;
        int gap = 16;
        int colW = (usableW - gap * 2) / 3;

        string cpuVal = i.Cpu >= 0 ? (i.Cpu + "%" + (i.CpuTemp.HasValue ? " · " + i.CpuTemp.Value.ToString("0") + "°C" : ""))
            : (i.CpuTemp.HasValue ? i.CpuTemp.Value.ToString("0") + "°C" : "—");
        Color cpuCol = i.Cpu >= 0 ? LoadColor(i.Cpu) : MainForm.CDim;
        if (i.CpuTemp.HasValue && i.CpuTemp.Value >= 85) cpuCol = MainForm.CBad;
        DrawMetric(g, padX, metricsY, colW, "CPU", cpuVal, i.Cpu, cpuCol);

        double ramPct = i.RamTotalMb > 0 ? (i.RamTotalMb - i.RamFreeMb) / i.RamTotalMb * 100.0 : -1;
        string ramVal = i.RamTotalMb > 0
            ? ((i.RamTotalMb - i.RamFreeMb) / 1024.0).ToString("0.0") + " / " + (i.RamTotalMb / 1024.0).ToString("0.0") + " ГБ"
            : "—";
        DrawMetric(g, padX + colW + gap, metricsY, colW, "RAM", ramVal, ramPct, ramPct >= 0 ? LoadColor(ramPct) : MainForm.CDim);

        double diskPct = i.DiskTotalGb > 0 ? (i.DiskTotalGb - i.DiskFreeGb) / i.DiskTotalGb * 100.0 : -1;
        string diskVal = i.DiskTotalGb > 0
            ? "своб. " + i.DiskFreeGb.ToString("0") + " / " + i.DiskTotalGb.ToString("0") + " ГБ"
            : "—";
        DrawMetric(g, padX + (colW + gap) * 2, metricsY, usableW - (colW + gap) * 2, "Диск C:", diskVal, diskPct, diskPct >= 0 ? LoadColor(diskPct) : MainForm.CDim);

        // 3. Строка статус-чипов (RDP, WMI, SMART, Shadow)
        int chipsY = metricsY + 32;
        int cx = padX;
        int maxR = Width - padX;
        cx = DrawChip(g, cx, chipsY, maxR, i.Port ? "✓ RDP 3389" : "✗ RDP 3389",
            i.Port ? MainForm.CGood : MainForm.CBad, MainForm.CBorderSubtle);
        cx = DrawChip(g, cx, chipsY, maxR, i.WmiError == null ? "✓ WMI" : "✗ WMI",
            i.WmiError == null ? MainForm.CGood : MainForm.CBad, MainForm.CBorderSubtle);

        if (!string.IsNullOrEmpty(i.DiskHealth))
        {
            Color dc = i.DiskHealthSev == 2 ? MainForm.CBad : (i.DiskHealthSev == 1 ? MainForm.CWarn : MainForm.CGood);
            string dp = i.DiskHealthSev == 2 ? "✗ " : (i.DiskHealthSev == 1 ? "⚠ " : "✓ ");
            cx = DrawChip(g, cx, chipsY, maxR, dp + "Диски: " + i.DiskHealth, dc, MainForm.CBorderSubtle);
        }

        string shadowTxt = null;
        Color shadowCol = MainForm.CDim;
        if (stateWin7)
        {
            shadowTxt = "Win7: msra (с согласием)";
            shadowCol = MainForm.CWarn;
        }
        else if (i.Shadow.HasValue)
        {
            int v = i.Shadow.Value;
            switch (v)
            {
                case 0: shadowTxt = "✗ Shadow запрещён (0)"; shadowCol = MainForm.CBad; break;
                case 1: shadowTxt = "Shadow: упр. с согласием"; shadowCol = MainForm.CWarn; break;
                case 2: shadowTxt = "✓ Shadow: без согласия"; shadowCol = MainForm.CGood; break;
                case 3: shadowTxt = "Shadow: просмотр с согл."; shadowCol = MainForm.CWarn; break;
                case 4: shadowTxt = "✓ Shadow: просмотр"; shadowCol = MainForm.CGood; break;
                default: shadowTxt = "Shadow=" + v; break;
            }
            if ((v == 1 || v == 3) && stateNoConsent) shadowTxt += " (!)";
        }
        else if (i.WmiError == null)
        {
            shadowTxt = "Shadow: по умолчанию";
        }
        if (shadowTxt != null)
            DrawChip(g, cx, chipsY, maxR, shadowTxt, shadowCol, MainForm.CBorderSubtle);

        // 4. Строка заметки (если есть)
        if (!string.IsNullOrEmpty(stateNote) && Height >= chipsY + 42)
        {
            int ny = chipsY + 27;
            using (var bar = new SolidBrush(MainForm.CWarn))
                g.FillRectangle(bar, padX, ny + 2, 2.5f, 14);
            TextRenderer.DrawText(g, stateNote, MainForm.FSmall, new Rectangle(padX + 8, ny, usableW - 8, 18),
                MainForm.CWarn, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}
