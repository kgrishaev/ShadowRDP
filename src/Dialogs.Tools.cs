using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

// Кастомная панель с плавным мини-графиком пинга (без мерцания)
class PingChartPanel : Panel
{
    public readonly List<int> Samples = new List<int>(); // >=0 мс, -1 = потеря пакета
    public int MaxSamples = 60;
    static readonly Font AxisFont = new Font("Segoe UI", 8f);
    static readonly Font EmptyFont = new Font("Segoe UI", 9.5f);

    public PingChartPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = MainForm.CPanel;
    }

    public void AddSample(int ms)
    {
        Samples.Add(ms);
        while (Samples.Count > MaxSamples) Samples.RemoveAt(0);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = new SolidBrush(MainForm.CPanel)) g.FillRectangle(bg, ClientRectangle);

        int padL = 44, padR = 12, padT = 14, padB = 22;
        int w = Width - padL - padR, h = Height - padT - padB;
        if (w <= 20 || h <= 20) return;

        int maxMs = 20;
        foreach (int s in Samples) if (s > maxMs) maxMs = s;
        // Округляем верхнюю границу шкалы до красивого значения
        if (maxMs <= 20) maxMs = 20;
        else if (maxMs <= 50) maxMs = 50;
        else if (maxMs <= 100) maxMs = 100;
        else if (maxMs <= 200) maxMs = 200;
        else if (maxMs <= 500) maxMs = 500;
        else maxMs = ((maxMs + 99) / 100) * 100;

        // Горизонтальная сетка
        using (var gridPen = new Pen(MainForm.CRowLine, 1f))
        {
            for (int i = 0; i <= 4; i++)
            {
                int y = padT + h - (int)(h * i / 4.0);
                g.DrawLine(gridPen, padL, y, padL + w, y);
                int val = (int)(maxMs * i / 4.0);
                TextRenderer.DrawText(g, val + " мс", AxisFont, new Rectangle(0, y - 8, padL - 4, 16), MainForm.CDim,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            }
        }

        if (Samples.Count == 0)
        {
            TextRenderer.DrawText(g, "Ожидание первых пакетов...", EmptyFont, new Rectangle(padL, padT, w, h), MainForm.CDim,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }

        float step = (float)w / MaxSamples;
        float barW = Math.Max(3f, step - 2f);
        int startIdx = MaxSamples - Samples.Count;
        for (int i = 0; i < Samples.Count; i++)
        {
            int s = Samples[i];
            float x = padL + (startIdx + i) * step;
            if (s < 0)
            {
                // Потеря пакета — красная полоса во всю высоту (полупрозрачная)
                using (var br = new SolidBrush(Color.FromArgb(110, MainForm.CBad)))
                    g.FillRectangle(br, x, padT, barW, h);
                using (var br = new SolidBrush(MainForm.CBad))
                    g.FillRectangle(br, x, padT + h - 4, barW, 4);
            }
            else
            {
                float bh = Math.Max(3f, (float)s / maxMs * h);
                Color c = s >= 150 ? MainForm.CBad : (s >= 50 ? MainForm.CWarn : MainForm.CGood);
                using (var br = new SolidBrush(c))
                    g.FillRectangle(br, x, padT + h - bh, barW, bh);
            }
        }
    }
}

partial class MainForm
{
    // ---------- 1. Тихая удалённая установка MSI / EXE ----------
    static string InstallRemotePackage(string pc, string localFile, string extraArgs, bool isMsi, Func<bool> shouldStop, Action<string> progress)
    {
        string fname = Path.GetFileName(localFile);
        string sub = "srdp_inst_" + Guid.NewGuid().ToString("N").Substring(0, 8);
        string localDir = @"C:\Windows\Temp\" + sub;
        string localPkg = localDir + "\\" + fname;
        string uncDir = Unc(pc, localDir);
        string uncPkg = Path.Combine(uncDir, fname);
        try
        {
            progress("подключение...");
            string cerr = EnsureConn(pc);
            if (cerr.Length > 0) return cerr;

            progress("копирование...");
            Directory.CreateDirectory(uncDir);
            CopyWithProgress(localFile, uncPkg, delegate(string t) { progress("копирование " + t); });
            if (shouldStop()) return "отменено";

            string cmd;
            string argStr = (extraArgs ?? "").Trim();
            if (isMsi)
                cmd = "msiexec.exe /i \"" + localPkg + "\"" + (argStr.Length > 0 ? " " + argStr : " /qn /norestart");
            else
                cmd = "\"" + localPkg + "\"" + (argStr.Length > 0 ? " " + argStr : "");

            progress("запуск установки...");
            uint pid = 0;
            var sc = Scope(pc, @"root\cimv2");
            sc.Connect();
            using (var mc = new ManagementClass(sc, new ManagementPath("Win32_Process"), null))
            using (var p = mc.GetMethodParameters("Create"))
            {
                p["CommandLine"] = cmd;
                using (var r = mc.InvokeMethod("Create", p, null))
                {
                    uint rv = Convert.ToUInt32(r["ReturnValue"]);
                    if (rv != 0) return "Win32_Process.Create вернул код " + rv;
                    pid = Convert.ToUInt32(r["ProcessId"] ?? 0);
                }
            }

            progress("установка (PID " + pid + ")...");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            const int maxWaitMs = 10 * 60 * 1000; // до 10 минут
            while (pid != 0 && sw.ElapsedMilliseconds < maxWaitMs)
            {
                if (shouldStop()) return "ожидание прервано (процесс PID " + pid + " ещё работает)";
                bool alive = false;
                WmiEach(sc, "SELECT ProcessId FROM Win32_Process WHERE ProcessId=" + pid, delegate(ManagementObject o) { alive = true; return false; });
                if (!alive) break;
                Thread.Sleep(1500);
            }
            if (sw.ElapsedMilliseconds >= maxWaitMs)
                return "превышен таймаут 10 мин (PID " + pid + " ещё работает)";
            return "";
        }
        catch (Exception ex) { return ShortErr(ex); }
        finally
        {
            try { if (Directory.Exists(uncDir)) Directory.Delete(uncDir, true); } catch { }
        }
    }

    void ShowRemoteInstall()
    {
        string curPc = txtPc.Text.Trim();
        var f = MakeDlg("Удалённая установка ПО (.msi / .exe)", 820, 560, 680, 440);

        var lFile = new Label { Text = "Файл установщика (.msi или .exe)", ForeColor = CDim, AutoSize = true, Location = new Point(16, 12), Font = fSmall };
        var txtFile = new TextBox { Location = new Point(16, 32), Size = new Size(666, 28), BackColor = CField, ForeColor = CFg, BorderStyle = BorderStyle.FixedSingle, Font = fSearch, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
        SetPlaceholder(txtFile, "Выберите локальный .msi или .exe файл...");
        var btnBrowse = MakeButton("Обзор...", CTool, CFg);
        btnBrowse.Location = new Point(690, 30); btnBrowse.Size = new Size(114, 32); btnBrowse.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        var lArgs = new Label { Text = "Аргументы тихой установки", ForeColor = CDim, AutoSize = true, Location = new Point(16, 70), Font = fSmall };
        var txtArgs = new TextBox { Location = new Point(16, 90), Size = new Size(440, 28), BackColor = CField, ForeColor = CFg, BorderStyle = BorderStyle.FixedSingle, Font = fMono, Text = "/qn /norestart" };

        var lTarget = new Label { Text = "Куда установить", ForeColor = CDim, AutoSize = true, Location = new Point(474, 70), Font = fSmall };
        var cbTarget = new ComboBox { Location = new Point(474, 90), Size = new Size(330, 28), DropDownStyle = ComboBoxStyle.DropDownList, BackColor = CField, ForeColor = CFg, FlatStyle = FlatStyle.Flat, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
        if (curPc.Length > 0) cbTarget.Items.Add("Текущий ПК: " + curPc);
        if (pcs.Count > 0)
        {
            var uniq = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in pcs) uniq.Add(p.Name);
            cbTarget.Items.Add("Все ПК (" + uniq.Count + " шт.)");
        }
        foreach (var g in GroupNames()) cbTarget.Items.Add("Группа: " + g);
        if (cbTarget.Items.Count > 0) cbTarget.SelectedIndex = 0;

        var lv = MakeListView();
        var lvCard = WrapList(lv, new Point(16, 132), new Size(788, 336), AnchorAll);
        lv.Columns.Add("ПК", 180); lv.Columns.Add("Статус", 160); lv.Columns.Add("Подробности", 420);

        var btnGo = MakeButton("Установить", CGoodBtn, Color.White);
        btnGo.Location = new Point(16, 480); btnGo.Size = new Size(156, 36); btnGo.Anchor = AnchorBL;
        var btnStop = MakeButton("Остановить ожидание", CBad, Color.White);
        btnStop.Location = new Point(180, 480); btnStop.Size = new Size(184, 36); btnStop.Anchor = AnchorBL;
        btnStop.Enabled = false;
        var lbl = MakeStatusLabel(new Point(16, 526), 788);
        lbl.Text = "Файл копируется в C:\\Windows\\Temp на целевой ПК, запускается и удаляется после завершения.";
        f.Controls.AddRange(new Control[] { lFile, txtFile, btnBrowse, lArgs, txtArgs, lTarget, cbTarget, lvCard, btnGo, btnStop, lbl });

        btnBrowse.Click += delegate
        {
            using (var d = new OpenFileDialog { Title = "Выберите установщик", Filter = "Установщики (*.msi;*.exe)|*.msi;*.exe|Все файлы|*.*" })
            {
                if (d.ShowDialog(f) != DialogResult.OK) return;
                txtFile.Text = d.FileName;
                bool msi = d.FileName.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
                txtArgs.Text = msi ? "/qn /norestart" : "/S";
            }
        };

        bool stop = false;
        f.FormClosing += delegate { stop = true; };
        btnStop.Click += delegate { stop = true; btnStop.Enabled = false; lbl.Text = "Останавливаю ожидание ..."; lbl.ForeColor = CWarn; };

        btnGo.Click += delegate
        {
            string file = txtFile.Text.Trim();
            if (!File.Exists(file)) { lbl.Text = "Укажите существующий файл установщика"; lbl.ForeColor = CBad; return; }
            if (cbTarget.SelectedItem == null) { lbl.Text = "Выберите ПК (в главном окне) или группу"; lbl.ForeColor = CWarn; return; }

            string sel = cbTarget.SelectedItem.ToString();
            var targets = new List<string>();
            if (sel.StartsWith("Текущий ПК: "))
            {
                string pc = sel.Substring("Текущий ПК: ".Length).Trim();
                if (!IsValidHost(pc)) { lbl.Text = "Некорректное имя ПК"; lbl.ForeColor = CBad; return; }
                targets.Add(pc);
            }
            else if (sel.StartsWith("Все ПК"))
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in pcs) if (seen.Add(p.Name)) targets.Add(p.Name);
            }
            else if (sel.StartsWith("Группа: "))
            {
                string grp = sel.Substring("Группа: ".Length);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in pcs) if (p.Group == grp && seen.Add(p.Name)) targets.Add(p.Name);
            }
            if (targets.Count == 0) { lbl.Text = "Нет целевых ПК"; lbl.ForeColor = CWarn; return; }

            bool isMsi = file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
            string args = txtArgs.Text.Trim();
            if (MessageBox.Show(f, "Установить «" + Path.GetFileName(file) + "» на " + (targets.Count == 1 ? targets[0] : (targets.Count + " ПК (" + sel + ")")) + "?\nАргументы: " + (args.Length > 0 ? args : "(без аргументов)"),
                "Подтверждение установки", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            stop = false;
            btnGo.Enabled = false; btnStop.Enabled = true; btnBrowse.Enabled = false;
            var rows = new Dictionary<string, ListViewItem>(StringComparer.OrdinalIgnoreCase);
            lv.BeginUpdate(); lv.Items.Clear();
            foreach (var nm in targets)
            {
                var it = new ListViewItem(nm); it.SubItems.Add("в очереди"); it.SubItems.Add("");
                lv.Items.Add(it); rows[nm] = it;
            }
            lv.EndUpdate();

            int done = 0, okCnt = 0, badCnt = 0;
            object sync = new object();
            lbl.Text = "Установка: 0 из " + targets.Count + " ..."; lbl.ForeColor = CDim;

            RunLimited(targets, 4, delegate { return stop; }, delegate(string nm)
            {
                Action<string> prog = delegate(string stText)
                {
                    try
                    {
                        if (!f.IsDisposed && f.IsHandleCreated)
                            f.BeginInvoke(new Action(delegate { rows[nm].SubItems[1].Text = stText; }));
                    }
                    catch { }
                };
                string err = InstallRemotePackage(nm, file, args, isMsi, delegate { return stop; }, prog);
                int cD, cOk, cBad;
                lock (sync) { done++; if (err.Length == 0) okCnt++; else badCnt++; cD = done; cOk = okCnt; cBad = badCnt; }
                try
                {
                    if (!f.IsDisposed && f.IsHandleCreated)
                        f.BeginInvoke(new Action(delegate
                        {
                            var it = rows[nm];
                            it.SubItems[1].Text = err.Length == 0 ? "Установлено" : "Ошибка";
                            it.SubItems[2].Text = err.Length == 0 ? Path.GetFileName(file) : err;
                            it.Tag = err.Length == 0 ? (object)CGood : CBad;
                            lv.Invalidate(it.Bounds);
                            lbl.Text = "Готово: " + cD + " из " + targets.Count + "   ·   успешно: " + cOk + "   ошибок: " + cBad;
                            lbl.ForeColor = cBad > 0 ? CWarn : CGood;
                            Log("remote-install", nm, Path.GetFileName(file) + (err.Length > 0 ? " ERR " + err : " ok"));
                        }));
                }
                catch { }
            }, delegate
            {
                try
                {
                    if (!f.IsDisposed && f.IsHandleCreated)
                        f.BeginInvoke(new Action(delegate { btnGo.Enabled = true; btnStop.Enabled = false; btnBrowse.Enabled = true; }));
                }
                catch { }
            });
        };

        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- 2. Диагностика сбоев и BSOD + Minidump ----------
    void ShowBsod()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Сбои, BSOD и Minidump: " + pc, 900, 640, 720, 480);

        var lblE = new Label { Text = "События сбоев и перезагрузок (Event ID 41, 1001, 6008, 1074 — последние 60)", ForeColor = CDim, AutoSize = true, Location = new Point(16, 12), Font = fSmall };
        var lvE = MakeListView();
        var cardE = WrapList(lvE, new Point(16, 32), new Size(868, 250), AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right);
        lvE.Columns.Add("Время", 150); lvE.Columns.Add("ID", 55); lvE.Columns.Add("Тип события", 220); lvE.Columns.Add("Источник", 150); lvE.Columns.Add("Описание", 270);

        var detCard = new CardPanel { Location = new Point(16, 290), Size = new Size(868, 92), Padding = new Padding(8), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
        var detail = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = CPanel, ForeColor = CFg, BorderStyle = BorderStyle.None, Font = fSmall };
        detCard.Controls.Add(detail);
        lvE.SelectedIndexChanged += delegate { detail.Text = lvE.SelectedItems.Count > 0 ? lvE.SelectedItems[0].Name : ""; };

        var lblD = new Label { Text = "Дампы памяти (C:\\Windows\\Minidump)", ForeColor = CDim, AutoSize = true, Location = new Point(16, 392), Font = fSmall };
        var lvD = MakeListView();
        var cardD = WrapList(lvD, new Point(16, 412), new Size(868, 134), AnchorAll);
        lvD.Columns.Add("Файл дампа", 320); lvD.Columns.Add("Дата создания", 180); lvD.Columns.Add("Размер", 120); lvD.Columns.Add("Путь", 240);

        var btnRef = MakeButton("Обновить", CTool, CFg);
        btnRef.Location = new Point(16, 558); btnRef.Size = new Size(112, 36); btnRef.Anchor = AnchorBL;
        var btnGrab = MakeButton("Забрать выбранный дамп...", CAccent, Color.White);
        btnGrab.Location = new Point(136, 558); btnGrab.Size = new Size(216, 36); btnGrab.Anchor = AnchorBL;
        var lbl = MakeStatusLabel(new Point(16, 604), 868);
        f.Controls.AddRange(new Control[] { lblE, cardE, detCard, lblD, cardD, btnRef, btnGrab, lbl });

        Action load = delegate
        {
            btnRef.Enabled = false; btnGrab.Enabled = false; lbl.Text = "Загружаю события и список Minidump ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                var evs = new List<string[]>(); // time, id, kind, source, shortMsg, fullMsg, sev(0/1/2)
                var dumps = new List<string[]>(); // name, date, size, uncPath
                string err = null, dumpErr = null;

                string outp;
                int code = RunEx("wevtutil.exe", "qe System" + (IsLocalPc(pc) ? "" : " /r:" + pc) +
                    " /c:60 /rd:true /f:xml \"/q:*[System[(EventID=41 or EventID=1001 or EventID=6008 or EventID=1074)]]\"", out outp, 45000, Encoding.Default);
                if (outp.IndexOf("<Event", StringComparison.Ordinal) >= 0)
                {
                    try
                    {
                        var doc = new System.Xml.XmlDocument { XmlResolver = null };
                        doc.LoadXml("<Events>" + outp + "</Events>");
                        foreach (System.Xml.XmlNode ev in doc.SelectNodes("//*[local-name()='Event']"))
                        {
                            var idn = ev.SelectSingleNode(".//*[local-name()='EventID']");
                            var tn = ev.SelectSingleNode(".//*[local-name()='TimeCreated']");
                            var pn = ev.SelectSingleNode(".//*[local-name()='Provider']");
                            string id = idn != null ? idn.InnerText : "";
                            string src = (pn != null && pn.Attributes["Name"] != null) ? pn.Attributes["Name"].Value : "";
                            string time = "";
                            if (tn != null && tn.Attributes["SystemTime"] != null)
                                time = DateTime.Parse(tn.Attributes["SystemTime"].Value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal).ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss");
                            var dataParts = new List<string>();
                            foreach (System.Xml.XmlNode dn in ev.SelectNodes(".//*[local-name()='EventData']/*[local-name()='Data']"))
                            {
                                string v = (dn.InnerText ?? "").Replace("\u200E", "").Replace("\u200F", "").Trim();
                                if (v.Length == 0) continue;
                                string an = dn.Attributes["Name"] != null ? dn.Attributes["Name"].Value : "";
                                if (id == "1074")
                                {
                                    if (an == "param1") an = "Процесс";
                                    else if (an == "param2") an = "ПК";
                                    else if (an == "param3") an = "Причина";
                                    else if (an == "param4") an = "Код причины";
                                    else if (an == "param5") an = "Действие";
                                    else if (an == "param6") an = "Комментарий";
                                    else if (an == "param7") an = "Пользователь";
                                }
                                dataParts.Add(an.Length > 0 ? (an + ": " + v) : v);
                            }
                            string full = string.Join("  |  ", dataParts.ToArray());
                            string kind = id == "41" ? "Внезапная перезагрузка (Kernel-Power)"
                                        : (id == "1001" ? "Синий экран / BugCheck (BSOD)"
                                        : (id == "6008" ? "Неожиданное выключение" : "Перезагрузка / выключение (штатная)"));
                            string sev = (id == "41" || id == "1001") ? "2" : (id == "6008" ? "1" : "0");
                            string shortD = full.Length > 120 ? full.Substring(0, 120) + "..." : full;
                            evs.Add(new string[] { time, id, kind, src, shortD, full, sev });
                        }
                    }
                    catch (Exception ex) { err = "не удалось разобрать XML: " + ex.Message; }
                }
                else if (code != 0) err = outp.Trim().Replace("\r", " ").Replace("\n", " ");

                try
                {
                    EnsureConn(pc);
                    string ddir = Unc(pc, @"C:\Windows\Minidump");
                    if (Directory.Exists(ddir))
                    {
                        var fis = new DirectoryInfo(ddir).GetFiles("*.dmp");
                        Array.Sort(fis, delegate(FileInfo a, FileInfo b) { return b.LastWriteTime.CompareTo(a.LastWriteTime); });
                        foreach (var fi in fis)
                            dumps.Add(new string[] { fi.Name, fi.LastWriteTime.ToString("dd.MM.yyyy HH:mm:ss"), (fi.Length / 1024.0).ToString("0") + " КБ", fi.FullName });
                    }
                }
                catch (Exception ex) { dumpErr = ShortErr(ex); }

                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        lvE.BeginUpdate(); lvE.Items.Clear();
                        int crit = 0;
                        foreach (var r in evs)
                        {
                            var it = new ListViewItem(r[0]);
                            it.SubItems.Add(r[1]); it.SubItems.Add(r[2]); it.SubItems.Add(r[3]); it.SubItems.Add(r[4]);
                            it.Name = r[5];
                            if (r[6] == "2") { it.Tag = CBad; crit++; }
                            else if (r[6] == "1") it.Tag = CWarn;
                            else it.Tag = CDim;
                            lvE.Items.Add(it);
                        }
                        lvE.EndUpdate();

                        lvD.BeginUpdate(); lvD.Items.Clear();
                        foreach (var d in dumps)
                        {
                            var it = new ListViewItem(d[0]);
                            it.SubItems.Add(d[1]); it.SubItems.Add(d[2]); it.SubItems.Add(d[3]);
                            it.Tag = CWarn;
                            lvD.Items.Add(it);
                        }
                        lvD.EndUpdate();

                        if (err != null) { lbl.Text = err; lbl.ForeColor = CBad; }
                        else
                        {
                            lbl.Text = "Событий: " + evs.Count + " (критичных сбоев/BSOD: " + crit + ")   ·   дампов Minidump: " + dumps.Count + (dumpErr != null ? " (" + dumpErr + ")" : "");
                            lbl.ForeColor = crit > 0 || dumps.Count > 0 ? CWarn : CGood;
                        }
                        btnRef.Enabled = true; btnGrab.Enabled = dumps.Count > 0;
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };

        btnRef.Click += delegate { load(); };
        btnGrab.Click += delegate
        {
            if (lvD.SelectedItems.Count == 0) { lbl.Text = "Выберите файл дампа в нижнем списке"; lbl.ForeColor = CWarn; return; }
            string unc = lvD.SelectedItems[0].SubItems[3].Text, fname = lvD.SelectedItems[0].Text;
            using (var d = new SaveFileDialog { Title = "Сохранить дамп", Filter = "Dump (*.dmp)|*.dmp", FileName = pc + "_" + fname })
            {
                if (d.ShowDialog(f) != DialogResult.OK) return;
                string dst = d.FileName;
                btnGrab.Enabled = false; lbl.Text = "Копирую дамп ..."; lbl.ForeColor = CDim;
                new Thread(delegate()
                {
                    string err = "";
                    try { EnsureConn(pc); CopyWithProgress(unc, dst, delegate(string t) { try { f.BeginInvoke(new Action(delegate { lbl.Text = t; })); } catch { } }); }
                    catch (Exception ex) { err = ShortErr(ex); }
                    try
                    {
                        f.BeginInvoke(new Action(delegate
                        {
                            Log("bsod-dump", pc, fname + (err.Length > 0 ? " ERR " + err : " -> " + Path.GetFileName(dst)));
                            lbl.Text = err.Length > 0 ? "Ошибка копирования: " + err : "Дамп сохранён: " + dst;
                            lbl.ForeColor = err.Length > 0 ? CBad : CGood;
                            btnGrab.Enabled = true;
                        }));
                    }
                    catch { }
                }) { IsBackground = true }.Start();
            }
        };

        f.Shown += delegate { load(); };
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- 3. Живой пинг с мини-графиком ----------
    void ShowLivePing()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Живой пинг: " + pc, 680, 420, 560, 340);

        var lblTop = new Label { Text = "● Подключение к " + pc + " ...", ForeColor = CDim, Font = new Font("Segoe UI Semibold", 11f), AutoSize = false, Size = new Size(460, 26), Location = new Point(16, 14), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
        var cbInt = new ComboBox { Location = new Point(554, 14), Size = new Size(110, 26), DropDownStyle = ComboBoxStyle.DropDownList, BackColor = CField, ForeColor = CFg, FlatStyle = FlatStyle.Flat, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        cbInt.Items.AddRange(new object[] { "1 сек", "2 сек", "5 сек" });
        cbInt.SelectedIndex = 0;

        var chartCard = new CardPanel { Location = new Point(16, 50), Size = new Size(648, 224), Padding = new Padding(4), Anchor = AnchorAll };
        var chart = new PingChartPanel { Dock = DockStyle.Fill };
        chartCard.Controls.Add(chart);

        var statsCard = new CardPanel { Location = new Point(16, 284), Size = new Size(648, 46), Padding = new Padding(12, 8, 12, 8), Anchor = AnchorBL | AnchorStyles.Right };
        var lblStats = new Label { Dock = DockStyle.Fill, Text = "Отправлено: 0   ·   Потери: 0%   ·   Мин / Сред / Макс: —", ForeColor = CFg, Font = fSmall, TextAlign = ContentAlignment.MiddleLeft, BackColor = CPanel };
        statsCard.Controls.Add(lblStats);

        var btnPause = MakeButton("Пауза", CTool, CFg);
        btnPause.Location = new Point(16, 344); btnPause.Size = new Size(104, 34); btnPause.Anchor = AnchorBL;
        var btnClear = MakeButton("Сброс", CTool, CFg);
        btnClear.Location = new Point(128, 344); btnClear.Size = new Size(92, 34); btnClear.Anchor = AnchorBL;
        var chkNotify = MakeCheck("Уведомлять в трее при смене статуса (упал / поднялся)", true);
        chkNotify.Location = new Point(236, 352); chkNotify.Anchor = AnchorBL;
        f.Controls.AddRange(new Control[] { lblTop, cbInt, chartCard, statsCard, btnPause, btnClear, chkNotify });

        int sent = 0, recv = 0, minMs = int.MaxValue, maxMs = 0;
        long sumMs = 0;
        bool? lastUp = null;
        bool paused = false, busy = false, closed = false;

        var tmr = new System.Windows.Forms.Timer { Interval = 1000 };
        cbInt.SelectedIndexChanged += delegate { tmr.Interval = cbInt.SelectedIndex == 0 ? 1000 : (cbInt.SelectedIndex == 1 ? 2000 : 5000); };
        btnPause.Click += delegate { paused = !paused; btnPause.Text = paused ? "Продолжить" : "Пауза"; };
        btnClear.Click += delegate
        {
            sent = 0; recv = 0; minMs = int.MaxValue; maxMs = 0; sumMs = 0; lastUp = null;
            chart.Samples.Clear(); chart.Invalidate();
            lblStats.Text = "Отправлено: 0   ·   Потери: 0%   ·   Мин / Сред / Макс: —";
        };

        Action tick = delegate
        {
            if (paused || busy || closed) return;
            busy = true;
            new Thread(delegate()
            {
                string ip, pinfo;
                bool up = false;
                int ms = -1;
                try
                {
                    using (var p = new System.Net.NetworkInformation.Ping())
                    {
                        var r = p.Send(pc, 900);
                        if (r.Status == System.Net.NetworkInformation.IPStatus.Success)
                        {
                            up = true; ms = (int)r.RoundtripTime; ip = r.Address.ToString(); pinfo = ms + " мс";
                        }
                        else { ip = null; pinfo = r.Status.ToString(); }
                    }
                }
                catch (Exception ex) { ip = null; pinfo = ex.InnerException != null ? ex.InnerException.Message : ex.Message; }

                try
                {
                    if (!closed && f.IsHandleCreated)
                        f.BeginInvoke(new Action(delegate
                        {
                            busy = false;
                            if (closed) return;
                            sent++;
                            if (up)
                            {
                                recv++;
                                if (ms < minMs) minMs = ms;
                                if (ms > maxMs) maxMs = ms;
                                sumMs += ms;
                            }
                            chart.AddSample(ms);
                            lblTop.Text = up ? ("● " + pc + " (" + ip + ") — " + ms + " мс") : ("✗ " + pc + " — нет ответа (" + pinfo + ")");
                            lblTop.ForeColor = up ? (ms >= 150 ? CWarn : CGood) : CBad;

                            double loss = sent > 0 ? (sent - recv) * 100.0 / sent : 0;
                            string mmm = recv > 0 ? (minMs + " / " + (sumMs / recv) + " / " + maxMs + " мс") : "—";
                            lblStats.Text = "Отправлено: " + sent + "   ·   Получено: " + recv + "   ·   Потери: " + loss.ToString("0.0") + "%   ·   Мин/Сред/Макс: " + mmm;

                            if (chkNotify.Checked && lastUp.HasValue && lastUp.Value != up && ni != null)
                            {
                                ni.ShowBalloonTip(6000, "Живой пинг: " + pc,
                                    up ? (pc + " снова в сети (" + ip + ", " + ms + " мс)") : (pc + " перестал отвечать на пинг"),
                                    up ? ToolTipIcon.Info : ToolTipIcon.Warning);
                            }
                            lastUp = up;
                        }));
                    else busy = false;
                }
                catch { busy = false; }
            }) { IsBackground = true }.Start();
        };

        tmr.Tick += delegate { tick(); };
        f.Shown += delegate { tmr.Start(); tick(); };
        f.FormClosed += delegate { closed = true; tmr.Stop(); tmr.Dispose(); };
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- 4. Обзор безопасности (BitLocker + Defender/AV + Брандмауэр + USB/сетевые диски) ----------
    void ShowSecurity()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Безопасность и устройства: " + pc, 800, 590, 620, 420);
        var lv = MakeListView(false);
        var lvCard = WrapList(lv, new Point(16, 16), new Size(768, 502), AnchorAll);
        lv.Columns.Add("Компонент", 250); lv.Columns.Add("Подробности", 370); lv.Columns.Add("Состояние", 130);
        var btnRef = MakeButton("Обновить", CTool, CFg);
        btnRef.Location = new Point(16, 530); btnRef.Size = new Size(112, 36); btnRef.Anchor = AnchorBL;
        var lbl = MakeStatusLabel(new Point(140, 536), 640);
        f.Controls.AddRange(new Control[] { lvCard, btnRef, lbl });

        Action load = delegate
        {
            btnRef.Enabled = false; lbl.Text = "Собираю данные безопасности ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                var items = new List<ListViewItem>();
                string err = null;
                Action<string, string, string, object> add = delegate(string a, string b, string c, object tag)
                {
                    var it = new ListViewItem(a); it.SubItems.Add(b); it.SubItems.Add(c); it.Tag = tag; items.Add(it);
                };
                try
                {
                    var sc = Scope(pc, @"root\cimv2");
                    sc.Connect();

                    // 1. Windows Defender + сторонние AV
                    add("АНТИВИРУС И ЗАЩИТА", "", "", CAccent);
                    bool gotDef = false;
                    try
                    {
                        var dsc = Scope(pc, @"root\Microsoft\Windows\Defender");
                        dsc.Connect();
                        WmiEach(dsc, "SELECT AntivirusEnabled,RealTimeProtectionEnabled,AntivirusSignatureVersion,AntivirusSignatureLastUpdated,QuickScanEndTime FROM MSFT_MpComputerStatus", delegate(ManagementObject o)
                        {
                            gotDef = true;
                            bool avOn = Convert.ToBoolean(o["AntivirusEnabled"] ?? false);
                            bool rtOn = Convert.ToBoolean(o["RealTimeProtectionEnabled"] ?? false);
                            string sigVer = Convert.ToString(o["AntivirusSignatureVersion"]) ?? "";
                            string sigDtTxt = "";
                            bool stale = false;
                            try
                            {
                                string raw = Convert.ToString(o["AntivirusSignatureLastUpdated"]);
                                if (!string.IsNullOrEmpty(raw))
                                {
                                    DateTime dt = ManagementDateTimeConverter.ToDateTime(raw);
                                    int days = (int)(DateTime.Now - dt).TotalDays;
                                    stale = days > 7;
                                    sigDtTxt = dt.ToString("dd.MM.yyyy HH:mm") + " (" + days + " дн назад)";
                                }
                            }
                            catch { }
                            add("Windows Defender", "Антивирус: " + (avOn ? "вкл" : "выкл") + ", в реальном времени: " + (rtOn ? "вкл" : "выкл"),
                                (avOn && rtOn) ? "Защищён" : "Отключён", (avOn && rtOn) ? (object)CGood : CBad);
                            if (sigVer.Length > 0 || sigDtTxt.Length > 0)
                                add("Базы Defender", sigVer + (sigDtTxt.Length > 0 ? "  ·  " + sigDtTxt : ""), stale ? "Устарели" : "Актуальны", stale ? (object)CWarn : CGood);
                        });
                    }
                    catch { }
                    try
                    {
                        var avsc = Scope(pc, @"root\SecurityCenter2");
                        avsc.Connect();
                        WmiEach(avsc, "SELECT displayName,productState FROM AntiVirusProduct", delegate(ManagementObject o)
                        {
                            string nm = Convert.ToString(o["displayName"]) ?? "";
                            uint ps = Convert.ToUInt32(o["productState"] ?? 0);
                            bool on = ((ps >> 12) & 0xF) == 1;
                            bool upToDate = ((ps >> 4) & 0xF) == 0;
                            if (gotDef && nm.IndexOf("Windows Defender", StringComparison.OrdinalIgnoreCase) >= 0) return;
                            gotDef = true;
                            add(nm, "Базы: " + (upToDate ? "актуальны" : "требуют обновления"), on ? "Включён" : "Отключён", on ? (upToDate ? (object)CGood : CWarn) : CBad);
                        });
                    }
                    catch { }
                    if (!gotDef) add("Антивирус", "нет данных (требуются права администратора или Windows 10/11)", "", CDim);

                    // 2. Брандмауэр Windows
                    add("БРАНДМАУЭР WINDOWS", "", "", CAccent);
                    try
                    {
                        using (var reg = new StdRegHelper(pc))
                        {
                            string[][] profs = {
                                new string[] { "Профиль домена", @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\DomainProfile" },
                                new string[] { "Частный профиль", @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\StandardProfile" },
                                new string[] { "Общедоступный профиль", @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\PublicProfile" }
                            };
                            foreach (var pr in profs)
                            {
                                int? en = reg.GetDword(pr[1], "EnableFirewall");
                                if (en.HasValue)
                                    add(pr[0], en.Value == 1 ? "Фильтрация включена" : "Фильтрация отключена", en.Value == 1 ? "Вкл" : "Выкл", en.Value == 1 ? (object)CGood : CWarn);
                            }
                        }
                    }
                    catch { add("Брандмауэр", "не удалось прочитать профили из реестра", "", CDim); }

                    // 3. BitLocker
                    add("ШИФРОВАНИЕ BITLOCKER", "", "", CAccent);
                    bool anyBl = false;
                    try
                    {
                        var blsc = Scope(pc, @"root\CIMV2\Security\MicrosoftVolumeEncryption");
                        blsc.Connect();
                        WmiEach(blsc, "SELECT DriveLetter,ProtectionStatus,ConversionStatus,EncryptionPercentage FROM Win32_EncryptableVolume", delegate(ManagementObject o)
                        {
                            anyBl = true;
                            string dl = Convert.ToString(o["DriveLetter"]) ?? "(том)";
                            int ps = Convert.ToInt32(o["ProtectionStatus"] ?? 2);
                            int cs = Convert.ToInt32(o["ConversionStatus"] ?? 0);
                            int pct = Convert.ToInt32(o["EncryptionPercentage"] ?? 0);
                            string cText = cs == 1 ? "Зашифрован" : (cs == 2 ? "Шифруется (" + pct + "%)" : (cs == 3 ? "Расшифровывается (" + pct + "%)" : "Не зашифрован"));
                            string pText = ps == 1 ? "Защита вкл" : (ps == 0 ? "Защита выкл" : "Неизвестно");
                            add("Том " + dl, cText + " (" + pct + "%)", pText, ps == 1 ? (object)CGood : (cs > 0 ? (object)CWarn : CDim));
                        });
                    }
                    catch { }
                    if (!anyBl) add("BitLocker", "не установлен или нет прав доступа к WMI BitLocker", "", CDim);

                    // 4. Подключённые USB и сетевые диски
                    add("ПОДКЛЮЧЁННЫЕ USB И СЕТЕВЫЕ ДИСКИ", "", "", CAccent);
                    bool anyDev = false;
                    try
                    {
                        WmiEach(sc, "SELECT Model,Size FROM Win32_DiskDrive WHERE InterfaceType='USB'", delegate(ManagementObject o)
                        {
                            anyDev = true;
                            add("USB-накопитель", Convert.ToString(o["Model"]).Trim() + "  (" + Gb(Convert.ToDouble(o["Size"] ?? 0)) + ")", "Подключён", CWarn);
                        });
                    }
                    catch { }
                    try
                    {
                        WmiEach(sc, "SELECT DeviceID,DriveType,VolumeName,ProviderName,Size,FreeSpace FROM Win32_LogicalDisk WHERE DriveType=2 OR DriveType=4", delegate(ManagementObject o)
                        {
                            anyDev = true;
                            int dt = Convert.ToInt32(o["DriveType"] ?? 0);
                            string id = Convert.ToString(o["DeviceID"]);
                            if (dt == 2)
                            {
                                double sz = Convert.ToDouble(o["Size"] ?? 0);
                                add("Съёмный диск " + id, (Convert.ToString(o["VolumeName"]) ?? "") + (sz > 0 ? " (" + Gb(sz) + ")" : ""), "USB / флешка", CWarn);
                            }
                            else
                            {
                                add("Сетевой диск " + id, Convert.ToString(o["ProviderName"]) ?? "", "Сеть", null);
                            }
                        });
                    }
                    catch { }
                    if (!anyDev) add("Устройства", "съёмные USB-носители и сетевые диски не обнаружены", "Чисто", CDim);
                }
                catch (Exception ex) { err = ShortErr(ex); }
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        lv.BeginUpdate(); lv.Items.Clear();
                        lv.Items.AddRange(items.ToArray());
                        lv.EndUpdate();
                        lbl.Text = err != null ? err : "Обновлено " + DateTime.Now.ToString("HH:mm:ss");
                        lbl.ForeColor = err != null ? CBad : CDim;
                        btnRef.Enabled = true;
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        btnRef.Click += delegate { load(); };
        f.Shown += delegate { load(); };
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- 5. Проверка сетевой связи С удалённого ПК (Ping / TCP порт) ----------
    void ShowRemoteNetTest()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Проверка связи с " + pc, 720, 460, 580, 360);

        var lHost = new Label { Text = "Целевой хост или IP (проверяется со стороны " + pc + ")", ForeColor = CDim, AutoSize = true, Location = new Point(16, 12), Font = fSmall };
        var txtHost = MakeSearch(new Point(16, 32), 380);
        txtHost.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        SetPlaceholder(txtHost, "Например: srv-1c.corp.local или 10.0.0.5");

        var lPort = new Label { Text = "TCP порт (пусто — Ping)", ForeColor = CDim, AutoSize = true, Location = new Point(408, 12), Font = fSmall, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        var txtPort = new TextBox { Location = new Point(408, 32), Size = new Size(156, 28), BackColor = CField, ForeColor = CFg, BorderStyle = BorderStyle.FixedSingle, Font = fSearch, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        SetPlaceholder(txtPort, "Напр. 1541, 443, 389");
        SetTextBoxPadding(txtPort, 6);

        var btnGo = MakeButton("Проверить", CAccent, Color.White);
        btnGo.Location = new Point(574, 30); btnGo.Size = new Size(130, 32); btnGo.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        var outCard = new CardPanel { Location = new Point(16, 74), Size = new Size(688, 336), Padding = new Padding(10), Anchor = AnchorAll };
        var box = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            BorderStyle = BorderStyle.None,
            BackColor = CPanel,
            ForeColor = CFg,
            Font = fMono,
            Text = "Введите адрес сервера (и при необходимости TCP-порт) и нажмите «Проверить».\r\n\r\n" +
                   "Проверка выполняется непосредственно на " + pc + " — удобно для диагностики:\r\n" +
                   "  • видит ли ПК сервер 1С (порт 1541 / 1560)\r\n" +
                   "  • доступен ли контроллер домена (389 / 445) или почта (443 / 587)\r\n" +
                   "  • проходит ли DNS-разрешение имени на стороне пользователя"
        };
        outCard.Controls.Add(box);
        var lbl = MakeStatusLabel(new Point(16, 422), 688);
        f.Controls.AddRange(new Control[] { lHost, txtHost, lPort, txtPort, btnGo, outCard, lbl });
        f.AcceptButton = btnGo;

        btnGo.Click += delegate
        {
            string target = txtHost.Text.Trim();
            string portStr = txtPort.Text.Trim();
            if (!IsValidHost(target)) { lbl.Text = "Введите корректное имя хоста или IP-адрес"; lbl.ForeColor = CBad; return; }
            int port = 0;
            if (portStr.Length > 0 && (!int.TryParse(portStr, out port) || port < 1 || port > 65535))
            {
                lbl.Text = "Порт должен быть числом от 1 до 65535"; lbl.ForeColor = CBad; return;
            }

            string cmd = port > 0
                ? "powershell -NoProfile -Command \"$r = Test-NetConnection -ComputerName '" + target + "' -Port " + port + " -WarningAction SilentlyContinue; " +
                  "Write-Output ('Host: ' + $r.ComputerName); Write-Output ('RemoteAddress: ' + $r.RemoteAddress); " +
                  "Write-Output ('Port: ' + $r.RemotePort); Write-Output ('TcpTestSucceeded: ' + $r.TcpTestSucceeded); " +
                  "if ($r.PingReplyDetails) { Write-Output ('PingMs: ' + $r.PingReplyDetails.RoundtripTime) }\""
                : "ping -n 4 " + target;

            btnGo.Enabled = false;
            lbl.Text = "Выполняю проверку с " + pc + " до " + target + (port > 0 ? ":" + port : "") + " ...";
            lbl.ForeColor = CDim;
            box.Text = "Запуск на " + pc + "...";

            new Thread(delegate()
            {
                string outp;
                string err = RemoteCmdWithOutput(pc, cmd, 30000, out outp);
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        btnGo.Enabled = true;
                        Log("remote-nettest", pc, target + (port > 0 ? ":" + port : " ping") + (err.Length > 0 ? " ERR " + err : " ok"));
                        if (err.Length > 0)
                        {
                            lbl.Text = "Ошибка: " + err; lbl.ForeColor = CBad;
                            box.Text = (outp.Length > 0 ? outp + Environment.NewLine + Environment.NewLine : "") + "Ошибка: " + err;
                        }
                        else
                        {
                            box.Text = outp.Length > 0 ? outp : "(нет вывода)";
                            bool ok = port > 0
                                ? outp.IndexOf("TcpTestSucceeded: True", StringComparison.OrdinalIgnoreCase) >= 0
                                : (outp.IndexOf("TTL=", StringComparison.OrdinalIgnoreCase) >= 0);
                            lbl.Text = ok
                                ? ("✓ " + pc + " видит " + target + (port > 0 ? ":" + port : ""))
                                : ("✗ " + pc + " НЕ может подключиться к " + target + (port > 0 ? ":" + port : ""));
                            lbl.ForeColor = ok ? CGood : CBad;
                        }
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };

        f.Shown += delegate { txtHost.Focus(); };
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- 6. Анализ места на диске C: (крупные папки) ----------
    static long DirSizeCancel(string path, Func<bool> stop)
    {
        if (stop()) return 0;
        long sum = 0;
        try
        {
            var root = new DirectoryInfo(path);
            foreach (var fi in root.GetFiles())
            {
                if (stop()) return sum;
                try { sum += fi.Length; } catch { }
            }
            foreach (var di in root.GetDirectories())
            {
                if (stop()) return sum;
                if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                sum += DirSizeCancel(di.FullName, stop);
            }
        }
        catch { }
        return sum;
    }

    void ShowDiskSpace()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Анализ места на диске C: — " + pc, 820, 560, 640, 420);

        var info = new Label { Text = "Крупнейшие папки в C:\\Users, C:\\ProgramData, C:\\Windows\\Temp и корне C:\\ (двойной клик — открыть в Проводнике)", ForeColor = CDim, Font = fSmall, AutoSize = false, Size = new Size(788, 22), Location = new Point(16, 12), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
        var lv = MakeListView(false);
        var lvCard = WrapList(lv, new Point(16, 40), new Size(788, 434), AnchorAll);
        lv.Columns.Add("Папка", 410);
        lv.Columns.Add("Размер", 150);
        lv.Columns.Add("Путь UNC", 210);

        var btnOpen = MakeButton("Открыть в Проводнике", CTool, CFg);
        btnOpen.Location = new Point(16, 486); btnOpen.Size = new Size(192, 36); btnOpen.Anchor = AnchorBL;
        var btnRef = MakeButton("Пересчитать", CTool, CFg);
        btnRef.Location = new Point(216, 486); btnRef.Size = new Size(124, 36); btnRef.Anchor = AnchorBL;
        var btnStop = MakeButton("Остановить", CBad, Color.White);
        btnStop.Location = new Point(348, 486); btnStop.Size = new Size(116, 36); btnStop.Anchor = AnchorBL;
        btnStop.Enabled = false;
        var lbl = MakeStatusLabel(new Point(16, 530), 788);
        f.Controls.AddRange(new Control[] { info, lvCard, btnOpen, btnRef, btnStop, lbl });

        long maxBytes = 1;
        lv.DrawSubItem -= DrawSub;
        lv.DrawSubItem += delegate(object s, DrawListViewSubItemEventArgs e)
        {
            bool sel = e.Item.Selected;
            Color back = sel ? CAccentMuted : (e.ItemIndex % 2 == 0 ? CPanel : CAlt);
            using (var br = new SolidBrush(back)) e.Graphics.FillRectangle(br, e.Bounds);
            if (!sel)
                using (var pen = new Pen(CRowLine, 1f))
                    e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            if (e.ColumnIndex == 1 && e.Item.Tag is long)
            {
                long sz = (long)e.Item.Tag;
                int w = (int)((e.Bounds.Width - 8) * ((double)sz / Math.Max(1L, maxBytes)));
                if (w > 0)
                {
                    Color bc = sz >= 10L * 1073741824 ? CBad : (sz >= 2L * 1073741824 ? CWarn : CAccent);
                    using (var br = new SolidBrush(Color.FromArgb(sel ? 105 : 70, bc)))
                        e.Graphics.FillRectangle(br, e.Bounds.X + 3, e.Bounds.Y + 4, w, e.Bounds.Height - 8);
                }
            }
            Color fore = e.ColumnIndex == 2 ? CDim : CFg;
            var r = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, lv.Font, r, fore,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };

        Action openSel = delegate
        {
            if (lv.SelectedItems.Count == 0) return;
            string unc = lv.SelectedItems[0].SubItems[2].Text;
            if (string.IsNullOrEmpty(unc)) return;
            LaunchWithConn(pc, "explorer.exe", unc, "Открываю " + unc + " ...", "Открыто: " + unc, "disk-open", unc, false);
        };
        btnOpen.Click += delegate { openSel(); };
        lv.DoubleClick += delegate { openSel(); };

        bool stop = false;
        f.FormClosing += delegate { stop = true; };
        btnStop.Click += delegate { stop = true; btnStop.Enabled = false; lbl.Text = "Останавливаю сканирование ..."; lbl.ForeColor = CWarn; };

        Action load = delegate
        {
            stop = false;
            btnRef.Enabled = false; btnStop.Enabled = true;
            lv.Items.Clear();
            lbl.Text = "Сканирую папки на " + pc + " (это может занять 15–60 с) ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                var results = new List<object[]>(); // { label, sizeBytes, unc }
                string err = null;
                try
                {
                    string cerr = EnsureConn(pc);
                    if (cerr.Length > 0) throw new InvalidOperationException(cerr);
                    var scanTargets = new List<string[]>();

                    // Профили пользователей (главный источник переполнения C:)
                    string usersUnc = Unc(pc, @"C:\Users");
                    if (Directory.Exists(usersUnc))
                    {
                        foreach (var d in Directory.GetDirectories(usersUnc))
                        {
                            string u = Path.GetFileName(d);
                            if ((new DirectoryInfo(d).Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            if (u.Equals("Public", StringComparison.OrdinalIgnoreCase) || u.Equals("Default", StringComparison.OrdinalIgnoreCase) || u.Equals("All Users", StringComparison.OrdinalIgnoreCase)) continue;
                            scanTargets.Add(new string[] { @"C:\Users\" + u, d });
                        }
                    }
                    // Ключевые системные и корневые папки
                    string[] extra = { @"C:\Windows\Temp", @"C:\Windows\SoftwareDistribution", @"C:\Windows\Logs", @"C:\ProgramData", @"C:\Temp", @"C:\inetpub" };
                    foreach (var exPath in extra)
                    {
                        string u = Unc(pc, exPath);
                        if (Directory.Exists(u)) scanTargets.Add(new string[] { exPath, u });
                    }

                    int idx = 0;
                    foreach (var t in scanTargets)
                    {
                        if (stop) break;
                        idx++;
                        string curName = t[0];
                        int curIdx = idx, tot = scanTargets.Count;
                        try
                        {
                            if (!f.IsDisposed && f.IsHandleCreated)
                                f.BeginInvoke(new Action(delegate { lbl.Text = "Сканирую (" + curIdx + "/" + tot + "): " + curName + " ..."; }));
                        }
                        catch { break; }
                        long sz = DirSizeCancel(t[1], delegate { return stop; });
                        results.Add(new object[] { t[0], sz, t[1] });
                    }
                    results.Sort(delegate(object[] a, object[] b) { return ((long)b[1]).CompareTo((long)a[1]); });
                }
                catch (Exception ex) { err = ShortErr(ex); }

                try
                {
                    if (!f.IsDisposed && f.IsHandleCreated)
                        f.BeginInvoke(new Action(delegate
                        {
                            maxBytes = results.Count > 0 ? Math.Max(1L, (long)results[0][1]) : 1L;
                            long sum = 0;
                            lv.BeginUpdate();
                            lv.Items.Clear();
                            foreach (var r in results)
                            {
                                long sz = (long)r[1];
                                sum += sz;
                                var it = new ListViewItem((string)r[0]);
                                it.SubItems.Add(FmtSize(sz));
                                it.SubItems.Add((string)r[2]);
                                it.Tag = sz;
                                lv.Items.Add(it);
                            }
                            lv.EndUpdate();
                            if (err != null) { lbl.Text = "Ошибка: " + err; lbl.ForeColor = CBad; }
                            else
                            {
                                lbl.Text = (stop ? "Остановлено. " : "Готово. ") + "Просканировано папок: " + results.Count + "   ·   суммарно: " + FmtSize(sum);
                                lbl.ForeColor = stop ? CWarn : CGood;
                            }
                            btnRef.Enabled = true; btnStop.Enabled = false;
                        }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };

        btnRef.Click += delegate { load(); };
        f.Shown += delegate { load(); };
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- 7. Развёртывание службы датчиков температуры (LibreHardwareMonitor) ----------
    static string DownloadLatestLhmZip(out string savedPath, out string pawnNote)
    {
        savedPath = null;
        pawnNote = "";
        try
        {
            string json = HttpGetString("https://api.github.com/repos/LibreHardwareMonitor/LibreHardwareMonitor/releases/latest");
            var ser = new System.Web.Script.Serialization.JavaScriptSerializer();
            var root = ser.DeserializeObject(json) as Dictionary<string, object>;
            if (root == null) return "некорректный ответ GitHub API";
            object assetsObj;
            var assets = root.TryGetValue("assets", out assetsObj) ? assetsObj as System.Collections.IEnumerable : null;
            string url = null, fallbackUrl = null;
            if (assets != null)
            {
                foreach (var aObj in assets)
                {
                    var a = aObj as Dictionary<string, object>;
                    if (a == null) continue;
                    object uo, no;
                    string u = a.TryGetValue("browser_download_url", out uo) ? Convert.ToString(uo) : "";
                    string n = a.TryGetValue("name", out no) ? Convert.ToString(no) : "";
                    if (!n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!u.StartsWith("https://github.com/LibreHardwareMonitor/", StringComparison.OrdinalIgnoreCase)) continue;
                    // Выбираем сборку под .NET Framework (LibreHardwareMonitor.zip или *net472*), пропуская .NET 8/9/10
                    if (n.Equals("LibreHardwareMonitor.zip", StringComparison.OrdinalIgnoreCase) ||
                        n.IndexOf("net472", StringComparison.OrdinalIgnoreCase) >= 0) { url = u; break; }
                    if (n.IndexOf(".NET.", StringComparison.OrdinalIgnoreCase) < 0 && fallbackUrl == null) fallbackUrl = u;
                }
            }
            url = url ?? fallbackUrl;
            if (url == null) return "в последнем релизе LibreHardwareMonitor не найден .zip под .NET Framework";

            string cacheDir = Path.Combine(Dir, "cache");
            Directory.CreateDirectory(cacheDir);
            string dst = Path.Combine(cacheDir, "LibreHardwareMonitor.zip");
            string tmp = dst + ".tmp";
            using (var rs = GhRequest(url).GetResponse())
            using (var src = rs.GetResponseStream())
            using (var fs = File.Create(tmp)) { src.CopyTo(fs); }
            File.Copy(tmp, dst, true);
            try { File.Delete(tmp); } catch { }
            savedPath = dst;

            // Дополнительно скачиваем подписанный драйвер PawnIO (нужен LHM v0.9.5+ для чтения температуры ЦП)
            try
            {
                string pJson = HttpGetString("https://api.github.com/repos/namazso/PawnIO.Setup/releases/latest");
                var pRoot = ser.DeserializeObject(pJson) as Dictionary<string, object>;
                object pAssetsObj;
                var pAssets = pRoot != null && pRoot.TryGetValue("assets", out pAssetsObj) ? pAssetsObj as System.Collections.IEnumerable : null;
                string pUrl = null;
                if (pAssets != null)
                {
                    foreach (var aObj in pAssets)
                    {
                        var a = aObj as Dictionary<string, object>;
                        if (a == null) continue;
                        object uo, no;
                        string u = a.TryGetValue("browser_download_url", out uo) ? Convert.ToString(uo) : "";
                        string n = a.TryGetValue("name", out no) ? Convert.ToString(no) : "";
                        if (n.Equals("PawnIO_setup.exe", StringComparison.OrdinalIgnoreCase) &&
                            u.StartsWith("https://github.com/namazso/PawnIO.Setup/", StringComparison.OrdinalIgnoreCase)) { pUrl = u; break; }
                    }
                }
                if (pUrl != null)
                {
                    string pDst = Path.Combine(cacheDir, "PawnIO_setup.exe");
                    string pTmp = pDst + ".tmp";
                    using (var rs = GhRequest(pUrl).GetResponse())
                    using (var src = rs.GetResponseStream())
                    using (var fs = File.Create(pTmp)) { src.CopyTo(fs); }
                    File.Copy(pTmp, pDst, true);
                    try { File.Delete(pTmp); } catch { }
                    pawnNote = " + PawnIO";
                }
            }
            catch { }

            // Дополнительно скачиваем OpenHardwareMonitor (для Windows 7 / 8 без .NET 4.7.2 и PawnIO)
            try
            {
                string oDst = Path.Combine(cacheDir, "OpenHardwareMonitor.zip");
                string oTmp = oDst + ".tmp";
                using (var rs = GhRequest("https://openhardwaremonitor.org/files/openhardwaremonitor-v0.9.6.zip").GetResponse())
                using (var src = rs.GetResponseStream())
                using (var fs = File.Create(oTmp)) { src.CopyTo(fs); }
                if (new FileInfo(oTmp).Length > 100000)
                {
                    File.Copy(oTmp, oDst, true);
                    pawnNote += " + OHM (Win7)";
                }
                try { File.Delete(oTmp); } catch { }
            }
            catch { }
            return "";
        }
        catch (Exception ex) { return ex.Message; }
    }

    static void CopyDirRecursive(string srcDir, string dstDir)
    {
        Directory.CreateDirectory(dstDir);
        foreach (var file in Directory.GetFiles(srcDir))
            File.Copy(file, Path.Combine(dstDir, Path.GetFileName(file)), true);
        foreach (var sub in Directory.GetDirectories(srcDir))
            CopyDirRecursive(sub, Path.Combine(dstDir, Path.GetFileName(sub)));
    }

    static void StopLhmOnPc(string pc)
    {
        try
        {
            WmiEach(Scope(pc, @"root\cimv2"), "SELECT * FROM Win32_Process WHERE Name='LibreHardwareMonitor.exe' OR Name='OpenHardwareMonitor.exe'", delegate(ManagementObject o)
            {
                try { o.InvokeMethod("Terminate", new object[] { 0u }); } catch { }
            });
        }
        catch { }
    }

    static string DeployLhmToPc(string pc, string lhmSourceDir, string ohmSourceDir, Action<string> progress, out string details)
    {
        details = "";
        const string taskName = "ShadowRDP-Sensors";
        try
        {
            progress("подключение...");
            string cerr = EnsureConn(pc);
            if (cerr.Length > 0) return cerr;

            // Определяем сборку ОС: Win 7/8 (< 10240) -> OpenHardwareMonitor, Win 10/11 -> LibreHardwareMonitor + PawnIO
            int osBuild = 0;
            try
            {
                WmiEach(Scope(pc, @"root\cimv2"), "SELECT BuildNumber FROM Win32_OperatingSystem", delegate(ManagementObject mo)
                {
                    int.TryParse(Convert.ToString(mo["BuildNumber"]), out osBuild);
                    return false;
                });
            }
            catch { }

            bool useOhm = (osBuild > 0 && osBuild < 10240 && !string.IsNullOrEmpty(ohmSourceDir));
            string srcDir = useOhm ? ohmSourceDir : lhmSourceDir;
            string localDir = useOhm ? @"C:\ProgramData\OpenHardwareMonitor" : @"C:\ProgramData\LibreHardwareMonitor";
            string exeName = useOhm ? "OpenHardwareMonitor.exe" : "LibreHardwareMonitor.exe";
            string cfgName = useOhm ? "OpenHardwareMonitor.config" : "LibreHardwareMonitor.config";
            string wmiNs = useOhm ? @"root\OpenHardwareMonitor" : @"root\LibreHardwareMonitor";
            string uncDir = Unc(pc, localDir);

            progress("остановка старого...");
            StopLhmOnPc(pc);
            Thread.Sleep(500);

            progress(useOhm ? "копирование OHM (Win7)..." : "копирование LHM...");
            CopyDirRecursive(srcDir, uncDir);

            // Тихая установка драйвера PawnIO (только для Win10/11 + LHM)
            if (!useOhm)
            {
                string cachedPawn = Path.Combine(Path.Combine(Dir, "cache"), "PawnIO_setup.exe");
                string remotePawnCheck = Unc(pc, @"C:\Program Files\PawnIO\PawnIO.sys");
                if (File.Exists(cachedPawn) && !File.Exists(remotePawnCheck))
                {
                    progress("драйвер PawnIO...");
                    string localPawn = @"C:\Windows\Temp\srdp_pawnio.exe";
                    string uncPawn = Unc(pc, localPawn);
                    try
                    {
                        File.Copy(cachedPawn, uncPawn, true);
                        uint pid = 0;
                        var scP = Scope(pc, @"root\cimv2");
                        scP.Connect();
                        using (var mc = new ManagementClass(scP, new ManagementPath("Win32_Process"), null))
                        using (var p = mc.GetMethodParameters("Create"))
                        {
                            p["CommandLine"] = "\"" + localPawn + "\" -install -silent";
                            using (var r = mc.InvokeMethod("Create", p, null))
                                pid = Convert.ToUInt32(r["ProcessId"] ?? 0);
                        }
                        var swP = System.Diagnostics.Stopwatch.StartNew();
                        while (pid != 0 && swP.ElapsedMilliseconds < 20000)
                        {
                            bool alive = false;
                            WmiEach(scP, "SELECT ProcessId FROM Win32_Process WHERE ProcessId=" + pid, delegate(ManagementObject mo2) { alive = true; return false; });
                            if (!alive) break;
                            Thread.Sleep(500);
                        }
                    }
                    catch { }
                    finally { try { if (File.Exists(uncPawn)) File.Delete(uncPawn); } catch { } }
                }
            }

            string cfgPath = Path.Combine(uncDir, cfgName);
            if (useOhm)
            {
                if (!File.Exists(cfgPath))
                {
                    File.WriteAllText(cfgPath,
                        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<configuration>\r\n  <appSettings>\r\n" +
                        "    <add key=\"startMinMenuItem\" value=\"true\" />\r\n" +
                        "    <add key=\"minTrayMenuItem\" value=\"true\" />\r\n" +
                        "  </appSettings>\r\n</configuration>\r\n", Encoding.UTF8);
                }
            }
            else
            {
                // Для LHM v0.9.5+ включаем встроенный HTTP JSON сервер на порту 8085 (WMI удалён в v0.9.5+)
                File.WriteAllText(cfgPath,
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<configuration>\r\n  <appSettings>\r\n" +
                    "    <add key=\"startMinMenuItem\" value=\"true\" />\r\n" +
                    "    <add key=\"minTrayMenuItem\" value=\"true\" />\r\n" +
                    "    <add key=\"runWebServerMenuItem\" value=\"true\" />\r\n" +
                    "    <add key=\"listenerPort\" value=\"8085\" />\r\n" +
                    "    <add key=\"listenerIp\" value=\"+\" />\r\n" +
                    "  </appSettings>\r\n</configuration>\r\n", Encoding.UTF8);
                try
                {
                    RemoteCmd(pc, "netsh.exe advfirewall firewall delete rule name=\"ShadowRDP Sensors (8085)\"");
                    RemoteCmd(pc, "netsh.exe advfirewall firewall add rule name=\"ShadowRDP Sensors (8085)\" dir=in action=allow protocol=TCP localport=8085 profile=any");
                }
                catch { }
            }

            progress("создание задачи...");
            string sFlag = IsLocalPc(pc) ? "" : (" /s " + pc);
            string o;
            int rc = RunEx("schtasks.exe", "/create" + sFlag + " /tn \"" + taskName + "\" /tr \"" + localDir + "\\" + exeName + "\" /sc onstart /ru SYSTEM /rl HIGHEST /f", out o, 25000);
            if (rc != 0) return "schtasks /create: " + o.Trim().Replace("\r", " ").Replace("\n", " ");

            progress("запуск...");
            rc = RunEx("schtasks.exe", "/run" + sFlag + " /tn \"" + taskName + "\"", out o, 20000);
            if (rc != 0) return "schtasks /run: " + o.Trim().Replace("\r", " ").Replace("\n", " ");

            progress("проверка датчиков...");
            Thread.Sleep(3000);
            bool running = false;
            try
            {
                WmiEach(Scope(pc, @"root\cimv2"), "SELECT ProcessId FROM Win32_Process WHERE Name='" + exeName + "'", delegate(ManagementObject mo) { running = true; return false; });
            }
            catch { }
            if (!running) return "процесс " + exeName + " завершился сразу после запуска (проверьте .NET и антивирус)";

            double? t = useOhm ? ReadHwMonitorCpuTemp(pc, wmiNs) : (ReadLhmHttpCpuTemp(pc) ?? ReadHwMonitorCpuTemp(pc, wmiNs));
            string kind = useOhm ? "OHM (Win7)" : "LHM";
            details = t.HasValue ? (kind + " работает · ЦП " + t.Value.ToString("0.0") + " °C") : (kind + " запущен, но датчик ЦП не ответил (проверьте порт 8085)");
            return "";
        }
        catch (Exception ex) { return ShortErr(ex); }
    }

    static string RemoveLhmFromPc(string pc, Action<string> progress)
    {
        const string taskName = "ShadowRDP-Sensors";
        try
        {
            progress("подключение...");
            string cerr = EnsureConn(pc);
            if (cerr.Length > 0) return cerr;

            progress("остановка...");
            StopLhmOnPc(pc);
            Thread.Sleep(500);

            progress("удаление задачи...");
            string sFlag = IsLocalPc(pc) ? "" : (" /s " + pc);
            string o;
            RunEx("schtasks.exe", "/delete" + sFlag + " /tn \"" + taskName + "\" /f", out o, 20000);
            try { RemoteCmd(pc, "netsh.exe advfirewall firewall delete rule name=\"ShadowRDP Sensors (8085)\""); } catch { }

            progress("удаление файлов...");
            foreach (var d in new string[] { @"C:\ProgramData\LibreHardwareMonitor", @"C:\ProgramData\OpenHardwareMonitor" })
            {
                string u = Unc(pc, d);
                if (Directory.Exists(u)) try { Directory.Delete(u, true); } catch { }
            }
            return "";
        }
        catch (Exception ex) { return ShortErr(ex); }
    }

    void ShowDeploySensors()
    {
        string curPc = txtPc.Text.Trim();
        string cachedZip = Path.Combine(Path.Combine(Dir, "cache"), "LibreHardwareMonitor.zip");

        var f = MakeDlg("Датчики температуры (LibreHardwareMonitor)", 840, 560, 680, 440);

        var lSrc = new Label { Text = "Архив LibreHardwareMonitor (.zip) — распаковывается в C:\\ProgramData\\LibreHardwareMonitor и запускается от SYSTEM", ForeColor = CDim, AutoSize = true, Location = new Point(16, 12), Font = fSmall };
        var txtZip = new TextBox { Location = new Point(16, 32), Size = new Size(510, 28), BackColor = CField, ForeColor = CFg, BorderStyle = BorderStyle.FixedSingle, Font = fSearch, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right, Text = File.Exists(cachedZip) ? cachedZip : "" };
        SetPlaceholder(txtZip, "Нажмите «Скачать с GitHub» или выберите .zip...");
        SetTextBoxPadding(txtZip, 6);

        var btnBrowse = MakeButton("Обзор...", CTool, CFg);
        btnBrowse.Location = new Point(534, 30); btnBrowse.Size = new Size(92, 32); btnBrowse.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        var btnDl = MakeButton("Скачать с GitHub", CAccent, Color.White);
        btnDl.Location = new Point(634, 30); btnDl.Size = new Size(190, 32); btnDl.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        var lTarget = new Label { Text = "Целевой ПК или группа", ForeColor = CDim, AutoSize = true, Location = new Point(16, 72), Font = fSmall };
        var cbTarget = new ComboBox { Location = new Point(16, 92), Size = new Size(380, 28), DropDownStyle = ComboBoxStyle.DropDownList, BackColor = CField, ForeColor = CFg, FlatStyle = FlatStyle.Flat };
        if (curPc.Length > 0) cbTarget.Items.Add("Текущий ПК: " + curPc);
        if (pcs.Count > 0)
        {
            var uniq = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in pcs) uniq.Add(p.Name);
            cbTarget.Items.Add("Все ПК (" + uniq.Count + " шт.)");
        }
        foreach (var g in GroupNames()) cbTarget.Items.Add("Группа: " + g);
        if (cbTarget.Items.Count > 0) cbTarget.SelectedIndex = 0;

        var lv = MakeListView();
        var lvCard = WrapList(lv, new Point(16, 132), new Size(808, 336), AnchorAll);
        lv.Columns.Add("ПК", 180); lv.Columns.Add("Статус", 170); lv.Columns.Add("Подробности", 440);

        var btnInstall = MakeButton("Установить и запустить", CGoodBtn, Color.White);
        btnInstall.Location = new Point(16, 480); btnInstall.Size = new Size(206, 36); btnInstall.Anchor = AnchorBL;
        var btnRemove = MakeButton("Удалить с ПК / группы", CBad, Color.White);
        btnRemove.Location = new Point(230, 480); btnRemove.Size = new Size(194, 36); btnRemove.Anchor = AnchorBL;
        var lbl = MakeStatusLabel(new Point(16, 526), 808);
        lbl.Text = "LibreHardwareMonitor — бесплатный open-source агент датчиков (работает в фоне без окна у пользователя).";
        f.Controls.AddRange(new Control[] { lSrc, txtZip, btnBrowse, btnDl, lTarget, cbTarget, lvCard, btnInstall, btnRemove, lbl });

        btnBrowse.Click += delegate
        {
            using (var d = new OpenFileDialog { Title = "Выберите архив LibreHardwareMonitor (.zip)", Filter = "ZIP архив (*.zip)|*.zip|Все файлы|*.*" })
            {
                if (d.ShowDialog(f) == DialogResult.OK) txtZip.Text = d.FileName;
            }
        };

        btnDl.Click += delegate
        {
            btnDl.Enabled = false; btnInstall.Enabled = false;
            lbl.Text = "Скачиваю последний релиз LibreHardwareMonitor с GitHub ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                string saved, pawnNote;
                string err = DownloadLatestLhmZip(out saved, out pawnNote);
                try
                {
                    if (!f.IsDisposed && f.IsHandleCreated)
                        f.BeginInvoke(new Action(delegate
                        {
                            btnDl.Enabled = true; btnInstall.Enabled = true;
                            if (err.Length > 0) { lbl.Text = "Ошибка загрузки: " + err; lbl.ForeColor = CBad; }
                            else { txtZip.Text = saved; lbl.Text = "Скачано: LibreHardwareMonitor (.NET Framework)" + pawnNote; lbl.ForeColor = CGood; }
                        }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };

        Func<List<string>> getTargets = delegate
        {
            var targets = new List<string>();
            if (cbTarget.SelectedItem == null) return targets;
            string sel = cbTarget.SelectedItem.ToString();
            if (sel.StartsWith("Текущий ПК: "))
            {
                string pc = sel.Substring("Текущий ПК: ".Length).Trim();
                if (IsValidHost(pc)) targets.Add(pc);
            }
            else if (sel.StartsWith("Все ПК"))
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in pcs) if (seen.Add(p.Name)) targets.Add(p.Name);
            }
            else if (sel.StartsWith("Группа: "))
            {
                string grp = sel.Substring("Группа: ".Length);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in pcs) if (p.Group == grp && seen.Add(p.Name)) targets.Add(p.Name);
            }
            return targets;
        };

        bool stop = false;
        f.FormClosing += delegate { stop = true; };

        btnInstall.Click += delegate
        {
            string zip = txtZip.Text.Trim();
            if (!File.Exists(zip)) { lbl.Text = "Сначала скачайте с GitHub или выберите .zip архив LibreHardwareMonitor"; lbl.ForeColor = CWarn; return; }
            var targets = getTargets();
            if (targets.Count == 0) { lbl.Text = "Выберите ПК (в главном окне) или группу"; lbl.ForeColor = CWarn; return; }
            if (MessageBox.Show(f, "Развернуть LibreHardwareMonitor (фоновая задача SYSTEM «ShadowRDP-Sensors») на " +
                (targets.Count == 1 ? targets[0] : (targets.Count + " ПК")) + "?", "Подтверждение",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            stop = false;
            btnInstall.Enabled = false; btnRemove.Enabled = false; btnDl.Enabled = false;
            var rows = new Dictionary<string, ListViewItem>(StringComparer.OrdinalIgnoreCase);
            lv.BeginUpdate(); lv.Items.Clear();
            foreach (var nm in targets) { var it = new ListViewItem(nm); it.SubItems.Add("в очереди"); it.SubItems.Add(""); lv.Items.Add(it); rows[nm] = it; }
            lv.EndUpdate();
            lbl.Text = "Распаковываю архив ..."; lbl.ForeColor = CDim;

            new Thread(delegate()
            {
                string tmpDir = Path.Combine(Path.GetTempPath(), "srdp_lhm_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                string ohmTmpDir = Path.Combine(Path.GetTempPath(), "srdp_ohm_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                string extractErr = "";
                string exeDir = null, ohmExeDir = null;
                try
                {
                    Directory.CreateDirectory(tmpDir);
                    string psOut;
                    int rc = RunEx("powershell.exe", "-NoProfile -Command \"Expand-Archive -LiteralPath '" + zip.Replace("'", "''") + "' -DestinationPath '" + tmpDir.Replace("'", "''") + "' -Force\"", out psOut, 30000);
                    if (rc != 0) extractErr = "не удалось распаковать .zip: " + psOut.Trim();
                    else
                    {
                        var found = Directory.GetFiles(tmpDir, "LibreHardwareMonitor.exe", SearchOption.AllDirectories);
                        if (found.Length == 0) extractErr = "в архиве не найден файл LibreHardwareMonitor.exe";
                        else exeDir = Path.GetDirectoryName(found[0]);
                    }
                    string cachedOhm = Path.Combine(Path.Combine(Dir, "cache"), "OpenHardwareMonitor.zip");
                    if (extractErr.Length == 0 && File.Exists(cachedOhm))
                    {
                        try
                        {
                            Directory.CreateDirectory(ohmTmpDir);
                            string psOut2;
                            if (RunEx("powershell.exe", "-NoProfile -Command \"Expand-Archive -LiteralPath '" + cachedOhm.Replace("'", "''") + "' -DestinationPath '" + ohmTmpDir.Replace("'", "''") + "' -Force\"", out psOut2, 30000) == 0)
                            {
                                var foundOhm = Directory.GetFiles(ohmTmpDir, "OpenHardwareMonitor.exe", SearchOption.AllDirectories);
                                if (foundOhm.Length > 0) ohmExeDir = Path.GetDirectoryName(foundOhm[0]);
                            }
                        }
                        catch { }
                    }
                }
                catch (Exception ex) { extractErr = ex.Message; }

                if (extractErr.Length > 0)
                {
                    try { Directory.Delete(tmpDir, true); } catch { }
                    try { if (Directory.Exists(ohmTmpDir)) Directory.Delete(ohmTmpDir, true); } catch { }
                    try
                    {
                        if (!f.IsDisposed && f.IsHandleCreated)
                            f.BeginInvoke(new Action(delegate { lbl.Text = extractErr; lbl.ForeColor = CBad; btnInstall.Enabled = true; btnRemove.Enabled = true; btnDl.Enabled = true; }));
                    }
                    catch { }
                    return;
                }

                int done = 0, okCnt = 0, badCnt = 0;
                object sync = new object();
                RunLimited(targets, 4, delegate { return stop; }, delegate(string nm)
                {
                    Action<string> prog = delegate(string stText)
                    {
                        try { if (!f.IsDisposed && f.IsHandleCreated) f.BeginInvoke(new Action(delegate { rows[nm].SubItems[1].Text = stText; })); } catch { }
                    };
                    string det;
                    string err = DeployLhmToPc(nm, exeDir, ohmExeDir, prog, out det);
                    int cD, cOk, cBad;
                    lock (sync) { done++; if (err.Length == 0) okCnt++; else badCnt++; cD = done; cOk = okCnt; cBad = badCnt; }
                    try
                    {
                        if (!f.IsDisposed && f.IsHandleCreated)
                            f.BeginInvoke(new Action(delegate
                            {
                                var it = rows[nm];
                                it.SubItems[1].Text = err.Length == 0 ? "Установлено" : "Ошибка";
                                it.SubItems[2].Text = err.Length == 0 ? det : err;
                                it.Tag = err.Length == 0 ? (object)CGood : CBad;
                                lv.Invalidate(it.Bounds);
                                lbl.Text = "Готово: " + cD + " из " + targets.Count + "   ·   успешно: " + cOk + "   ошибок: " + cBad;
                                lbl.ForeColor = cBad > 0 ? CWarn : CGood;
                                Log("lhm-deploy", nm, err.Length > 0 ? "ERR " + err : det);
                            }));
                    }
                    catch { }
                }, delegate
                {
                    try { Directory.Delete(tmpDir, true); } catch { }
                    try { if (Directory.Exists(ohmTmpDir)) Directory.Delete(ohmTmpDir, true); } catch { }
                    try
                    {
                        if (!f.IsDisposed && f.IsHandleCreated)
                            f.BeginInvoke(new Action(delegate { btnInstall.Enabled = true; btnRemove.Enabled = true; btnDl.Enabled = true; }));
                    }
                    catch { }
                });
            }) { IsBackground = true }.Start();
        };

        btnRemove.Click += delegate
        {
            var targets = getTargets();
            if (targets.Count == 0) { lbl.Text = "Выберите ПК (в главном окне) или группу"; lbl.ForeColor = CWarn; return; }
            if (MessageBox.Show(f, "Остановить и удалить LibreHardwareMonitor (задачу «ShadowRDP-Sensors» и C:\\ProgramData\\LibreHardwareMonitor) с " +
                (targets.Count == 1 ? targets[0] : (targets.Count + " ПК")) + "?", "Подтверждение",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            stop = false;
            btnInstall.Enabled = false; btnRemove.Enabled = false; btnDl.Enabled = false;
            var rows = new Dictionary<string, ListViewItem>(StringComparer.OrdinalIgnoreCase);
            lv.BeginUpdate(); lv.Items.Clear();
            foreach (var nm in targets) { var it = new ListViewItem(nm); it.SubItems.Add("в очереди"); it.SubItems.Add(""); lv.Items.Add(it); rows[nm] = it; }
            lv.EndUpdate();

            int done = 0, okCnt = 0, badCnt = 0;
            object sync = new object();
            RunLimited(targets, 4, delegate { return stop; }, delegate(string nm)
            {
                Action<string> prog = delegate(string stText)
                {
                    try { if (!f.IsDisposed && f.IsHandleCreated) f.BeginInvoke(new Action(delegate { rows[nm].SubItems[1].Text = stText; })); } catch { }
                };
                string err = RemoveLhmFromPc(nm, prog);
                int cD, cOk, cBad;
                lock (sync) { done++; if (err.Length == 0) okCnt++; else badCnt++; cD = done; cOk = okCnt; cBad = badCnt; }
                try
                {
                    if (!f.IsDisposed && f.IsHandleCreated)
                        f.BeginInvoke(new Action(delegate
                        {
                            var it = rows[nm];
                            it.SubItems[1].Text = err.Length == 0 ? "Удалено" : "Ошибка";
                            it.SubItems[2].Text = err.Length == 0 ? "Служба и файлы удалены" : err;
                            it.Tag = err.Length == 0 ? (object)CGood : CBad;
                            lv.Invalidate(it.Bounds);
                            lbl.Text = "Удалено: " + cD + " из " + targets.Count + "   ·   успешно: " + cOk + "   ошибок: " + cBad;
                            lbl.ForeColor = cBad > 0 ? CWarn : CGood;
                            Log("lhm-remove", nm, err.Length > 0 ? "ERR " + err : "ok");
                        }));
                }
                catch { }
            }, delegate
            {
                try
                {
                    if (!f.IsDisposed && f.IsHandleCreated)
                        f.BeginInvoke(new Action(delegate { btnInstall.Enabled = true; btnRemove.Enabled = true; btnDl.Enabled = true; }));
                }
                catch { }
            });
        };

        f.ShowDialog(this);
        f.Dispose();
    }
}
