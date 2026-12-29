using System;
using System.Drawing;
using System.Drawing.Drawing2D;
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
    public int CornerRadius = 6;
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
        Color fore = Enabled ? BaseFore : MainForm.CDim;

        var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var gp = DrawUtil.RoundRect(rect, CornerRadius))
        {
            using (var br = new SolidBrush(fill)) g.FillPath(br, gp);
            Color bdr = Enabled ? (Focused ? MainForm.CAccent : BorderColor) : MainForm.CBorder;
            if (bdr != Color.Transparent)
                using (var pen = new Pen(bdr, Focused && Enabled ? 1.5f : 1f)) g.DrawPath(pen, gp);
        }

        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(g, Text, Font, new Rectangle(4, 0, Width - 8, Height), fore, flags);
    }
}

class CardPanel : Panel
{
    public int CornerRadius = 8;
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
