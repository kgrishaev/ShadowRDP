using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Установка Shadow RDP")]

// Установщик на одного пользователя: права администратора не нужны (asInvoker в app.manifest).
// Параметры: /S - без окон (ярлык в меню Пуск), /D=путь - папка установки.
static class Setup
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ShadowRDP";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern uint GetLongPathName(string s, StringBuilder buf, uint n);

    static string LongPath(string p)
    {
        try { var sb = new StringBuilder(1024); uint r = GetLongPathName(p, sb, 1024); return r > 0 && r < 1024 ? sb.ToString() : p; }
        catch { return p; }
    }

    static string DefaultDir
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\ShadowRDP"); }
    }

    static string Lnk(bool desktop)
    {
        return Path.Combine(Environment.GetFolderPath(desktop ? Environment.SpecialFolder.DesktopDirectory : Environment.SpecialFolder.Programs), "Shadow RDP.lnk");
    }

    public static Process[] FindRunningAt(string exePath)
    {
        var list = new System.Collections.Generic.List<Process>();
        string target = LongPath(exePath);
        foreach (var p in Process.GetProcessesByName("ShadowRDP"))
        {
            try
            {
                string pm = LongPath(p.MainModule.FileName);
                if (string.Equals(pm, target, StringComparison.OrdinalIgnoreCase)) list.Add(p);
                else p.Dispose();
            }
            catch { p.Dispose(); }
        }
        return list.ToArray();
    }

    [STAThread]
    static int Main(string[] argv)
    {
        bool silent = false; string dir = null;
        foreach (var a in argv)
        {
            if (a.Equals("/S", StringComparison.OrdinalIgnoreCase)) silent = true;
            else if (a.StartsWith("/D=", StringComparison.OrdinalIgnoreCase)) dir = a.Substring(3).Trim('"');
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (silent)
        {
            try { Install(dir ?? DefaultDir, true, false, false, false); return 0; }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        }
        Application.Run(new SetupForm(dir ?? DefaultDir));
        return 0;
    }

    public static void Install(string dir, bool startMenu, bool desktop, bool autorun, bool launch)
    {
        string exe = Path.Combine(dir, "ShadowRDP.exe");
        foreach (var p in FindRunningAt(exe))
        {
            using (p)
            {
                try { if (!p.CloseMainWindow() || !p.WaitForExit(2500)) p.Kill(); p.WaitForExit(3000); } catch { }
            }
        }
        Directory.CreateDirectory(dir);
        string tmp = exe + ".new";
        using (var rs = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.exe"))
        {
            if (rs == null) throw new InvalidOperationException("В установщике нет файла программы.");
            using (var fs = File.Create(tmp)) rs.CopyTo(fs);
        }
        File.Copy(tmp, exe, true);
        File.Delete(tmp);

        string ver = "";
        try { var v = new Version(FileVersionInfo.GetVersionInfo(exe).FileVersion); ver = v.Major + "." + v.Minor + "." + v.Build; } catch { }

        using (var k = Registry.CurrentUser.CreateSubKey(Key))
        {
            k.SetValue("DisplayName", "Shadow RDP");
            k.SetValue("DisplayVersion", ver);
            k.SetValue("Publisher", "Shadow RDP");
            k.SetValue("InstallLocation", dir);
            k.SetValue("DisplayIcon", exe);
            k.SetValue("UninstallString", "\"" + exe + "\" --uninstall");
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            k.SetValue("EstimatedSize", (int)(new FileInfo(exe).Length / 1024), RegistryValueKind.DWord);
        }
        SetLink(Lnk(false), startMenu, exe);
        SetLink(Lnk(true), desktop, exe);
        using (var r = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            if (autorun) r.SetValue("ShadowRDP", "\"" + exe + "\" --tray");
            else r.DeleteValue("ShadowRDP", false);
        }
        if (launch) Process.Start(exe);
    }

    static void SetLink(string path, bool want, string exe)
    {
        if (!want) { try { File.Delete(path); } catch { } return; }
        object sh = null, lnk = null;
        try
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            sh = Activator.CreateInstance(t);
            lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { path });
            Type lt = lnk.GetType();
            lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { exe });
            lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { Path.GetDirectoryName(exe) });
            lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { exe + ",0" });
            lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "Shadow RDP" });
            lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
        }
        finally
        {
            if (lnk != null && Marshal.IsComObject(lnk)) Marshal.ReleaseComObject(lnk);
            if (sh != null && Marshal.IsComObject(sh)) Marshal.ReleaseComObject(sh);
        }
    }
}

class SetupButton : Button
{
    public Color BaseColor, HoverColor, DownColor, BaseFore, BorderColor = Color.Transparent;
    bool hovered, pressed;

    public SetupButton()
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
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var pbg = new SolidBrush(Parent != null ? Parent.BackColor : Color.FromArgb(20, 22, 29)))
            g.FillRectangle(pbg, ClientRectangle);

        Color fill = Enabled ? (pressed ? DownColor : (hovered ? HoverColor : BaseColor)) : Color.FromArgb(35, 39, 50);
        Color fore = Enabled ? BaseFore : Color.FromArgb(120, 128, 148);
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var gp = new GraphicsPath())
        {
            float d = 12f;
            gp.AddArc(r.X, r.Y, d, d, 180, 90);
            gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            gp.CloseFigure();
            using (var br = new SolidBrush(fill)) g.FillPath(br, gp);
            if (BorderColor != Color.Transparent)
                using (var pen = new Pen(BorderColor, 1f)) g.DrawPath(pen, gp);
        }
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, fore,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}

class SetupForm : Form
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

    TextBox txtDir;
    CheckBox cStart, cDesk, cRun, cLaunch;
    SetupButton btnOk, btnBrowse, btnCancel;

    static readonly bool IsDark = DetectDarkTheme();
    static readonly Color CBg = IsDark ? Color.FromArgb(17, 19, 24) : Color.FromArgb(245, 246, 249);
    static readonly Color CPanel = IsDark ? Color.FromArgb(27, 31, 39) : Color.FromArgb(255, 255, 255);
    static readonly Color CField = IsDark ? Color.FromArgb(34, 39, 50) : Color.FromArgb(248, 249, 252);
    static readonly Color CFg = IsDark ? Color.FromArgb(236, 239, 244) : Color.FromArgb(23, 26, 33);
    static readonly Color CDim = IsDark ? Color.FromArgb(139, 148, 168) : Color.FromArgb(91, 100, 118);
    static readonly Color CBorder = IsDark ? Color.FromArgb(46, 53, 68) : Color.FromArgb(216, 222, 233);
    static readonly Color CAccent = IsDark ? Color.FromArgb(76, 141, 255) : Color.FromArgb(37, 99, 235);
    static readonly Color CTool = IsDark ? Color.FromArgb(38, 43, 55) : Color.FromArgb(236, 240, 247);

    static bool DetectDarkTheme()
    {
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                if (k != null)
                {
                    object v = k.GetValue("AppsUseLightTheme");
                    if (v is int) return (int)v == 0;
                }
            }
        }
        catch { }
        return true;
    }

    public SetupForm(string dir)
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Установка Shadow RDP";
        ClientSize = new Size(540, 342);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = CBg;
        ForeColor = CFg;
        Font = new Font("Segoe UI", 9.5f);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        HandleCreated += delegate { try { int v = IsDark ? 1 : 0; DwmSetWindowAttribute(Handle, 20, ref v, 4); } catch { } };

        var ver = Assembly.GetExecutingAssembly().GetName().Version;
        string verStr = "v" + ver.Major + "." + ver.Minor + "." + ver.Build;

        var header = new Panel { Location = new Point(0, 0), Size = new Size(540, 82), BackColor = CPanel };
        header.Paint += delegate(object s, PaintEventArgs e)
        {
            using (var pen = new Pen(CBorder, 1f)) e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
        };
        var title = new Label { Text = "Shadow RDP", Font = new Font("Segoe UI Semibold", 16f), ForeColor = CFg, AutoSize = true, Location = new Point(20, 12) };
        var badge = new Label { Text = verStr, Font = new Font("Segoe UI Semibold", 8.8f), ForeColor = CAccent, BackColor = CField, AutoSize = true, Padding = new Padding(6, 2, 6, 2), Location = new Point(156, 18) };
        var sub = new Label { Text = "Удалённое управление и диагностика ПК. Установка для текущего пользователя (права администратора не требуются).", AutoSize = false, Size = new Size(496, 32), Location = new Point(22, 44), ForeColor = CDim, Font = new Font("Segoe UI", 8.8f) };
        header.Controls.AddRange(new Control[] { title, badge, sub });

        var l = new Label { Text = "ПАПКА УСТАНОВКИ", AutoSize = true, Location = new Point(22, 98), ForeColor = CDim, Font = new Font("Segoe UI Semibold", 8.5f) };
        txtDir = new TextBox { Text = dir, Location = new Point(22, 118), Size = new Size(406, 28), BackColor = CField, ForeColor = CFg, BorderStyle = BorderStyle.FixedSingle };
        btnBrowse = MakeBtn("Обзор...", CTool, CFg, true);
        btnBrowse.Location = new Point(436, 116); btnBrowse.Size = new Size(82, 30);
        btnBrowse.Click += delegate
        {
            using (var d = new FolderBrowserDialog())
            {
                d.SelectedPath = txtDir.Text;
                if (d.ShowDialog(this) == DialogResult.OK)
                {
                    string picked = d.SelectedPath.TrimEnd('\\');
                    string leaf = Path.GetFileName(picked);
                    txtDir.Text = string.Equals(leaf, "ShadowRDP", StringComparison.OrdinalIgnoreCase)
                        ? picked
                        : Path.Combine(picked, "ShadowRDP");
                }
            }
        };

        cStart = new CheckBox { Text = "Ярлык в меню «Пуск»", Checked = true, AutoSize = true, Location = new Point(22, 162), ForeColor = CFg, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
        cDesk = new CheckBox { Text = "Ярлык на рабочем столе", AutoSize = true, Location = new Point(22, 188), ForeColor = CFg, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
        cRun = new CheckBox { Text = "Запускать при входе в Windows (свёрнутым в трей)", AutoSize = true, Location = new Point(22, 214), ForeColor = CFg, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
        cLaunch = new CheckBox { Text = "Запустить после установки", Checked = true, AutoSize = true, Location = new Point(22, 240), ForeColor = CFg, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };

        btnOk = MakeBtn("Установить", CAccent, Color.White, false);
        btnOk.Location = new Point(394, 286); btnOk.Size = new Size(124, 38);
        btnOk.Font = new Font("Segoe UI Semibold", 9.8f);
        btnCancel = MakeBtn("Отмена", CTool, CFg, true);
        btnCancel.Location = new Point(296, 286); btnCancel.Size = new Size(90, 38);
        btnCancel.DialogResult = DialogResult.Cancel;
        btnOk.Click += delegate { Go(); };

        AcceptButton = btnOk;
        CancelButton = btnCancel;
        Controls.AddRange(new Control[] { header, l, txtDir, btnBrowse, cStart, cDesk, cRun, cLaunch, btnOk, btnCancel });
        ResumeLayout(false);
        PerformLayout();
        badge.Location = new Point(title.Right + 10, title.Top + 6);
    }

    static SetupButton MakeBtn(string text, Color c, Color fore, bool subtle)
    {
        return new SetupButton
        {
            Text = text,
            BaseColor = c,
            BaseFore = fore,
            HoverColor = subtle ? (IsDark ? Color.FromArgb(49, 56, 72) : Color.FromArgb(224, 230, 241)) : ControlPaint.Light(c, 0.14f),
            DownColor = ControlPaint.Dark(c, 0.12f),
            BorderColor = subtle ? CBorder : Color.Transparent,
            Font = new Font("Segoe UI Semibold", 9.2f)
        };
    }

    void Go()
    {
        string dir = txtDir.Text.Trim();
        if (dir.Length < 4 || !Path.IsPathRooted(dir)) { MessageBox.Show(this, "Укажите полный путь к папке.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        string targetExe = Path.Combine(dir, "ShadowRDP.exe");
        var running = Setup.FindRunningAt(targetExe);
        foreach (var p in running) p.Dispose();
        if (running.Length > 0 &&
            MessageBox.Show(this, "Запущенный Shadow RDP в этой папке будет закрыт на время установки. Продолжить?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        btnOk.Enabled = false; Cursor = Cursors.WaitCursor;
        try
        {
            Setup.Install(dir, cStart.Checked, cDesk.Checked, cRun.Checked, cLaunch.Checked);
            Cursor = Cursors.Default;
            MessageBox.Show(this, "Shadow RDP установлен:\n" + dir + "\n\nУдалить можно в «Параметры → Приложения».", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            Close();
        }
        catch (Exception ex)
        {
            Cursor = Cursors.Default; btnOk.Enabled = true;
            MessageBox.Show(this, "Не удалось установить:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
