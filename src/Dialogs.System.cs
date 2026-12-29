using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

partial class MainForm
{
    CardPanel WrapList(ListView lv, Point loc, Size sz, AnchorStyles anchor)
    {
        var card = new CardPanel { Location = loc, Size = sz, Padding = new Padding(2), Anchor = anchor };
        lv.Dock = DockStyle.Fill;
        card.Controls.Add(lv);
        return card;
    }

    // ---------- процессы ----------
    void Procs()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Процессы: " + pc, 920, 600, 680, 420);
        var lblSearch = new Label { Text = "Поиск по имени / пути", ForeColor = CDim, AutoSize = true, Location = new Point(16, 12), Font = fSmall };
        var txt = MakeSearch(new Point(16, 32), 888);
        var lv = MakeListView(false);
        var lvCard = WrapList(lv, new Point(16, 70), new Size(888, 464), AnchorAll);
        lv.Columns.Add("Имя", 200);
        lv.Columns.Add("PID", 70);
        lv.Columns.Add("ЦП, %", 80);
        lv.Columns.Add("Память, МБ", 150);
        lv.Columns.Add("Потоки", 75);
        lv.Columns.Add("Сессия", 75);
        lv.Columns.Add("Работает", 110);
        lv.Columns.Add("Путь", 200);
        var btnKill = MakeButton("Завершить процесс", CBad, Color.White);
        btnKill.Location = new Point(16, 546); btnKill.Size = new Size(176, 36); btnKill.Anchor = AnchorBL;
        var btnRef = MakeButton("Обновить", CTool, CFg);
        btnRef.Location = new Point(200, 546); btnRef.Size = new Size(112, 36); btnRef.Anchor = AnchorBL;
        var chkAuto = MakeCheck("Автообновление (3 с)", false);
        chkAuto.Location = new Point(324, 554); chkAuto.Anchor = AnchorBL;
        var lbl = new Label { Text = "Загрузка ...", ForeColor = CDim, AutoSize = false, Size = new Size(380, 24), Location = new Point(524, 552), Font = fSmall, Anchor = AnchorStyles.Bottom | AnchorStyles.Right, TextAlign = ContentAlignment.MiddleRight };
        f.Controls.AddRange(new Control[] { lblSearch, txt, lvCard, btnKill, btnRef, chkAuto, lbl });

        var all = new List<ProcEntry>();
        var shown = new List<ProcEntry>();
        int sortCol = 3; bool sortAsc = false;
        double maxMem = 1;
        int cores = 1;
        bool coresLoaded = false;
        string err = null;
        bool busy = false;
        bool closed = false;
        bool needSecondSample = true;
        System.Windows.Forms.Timer once = null;
        var prevCpu = new Dictionary<uint, ulong>();
        long prevStamp = 0;

        Comparison<ProcEntry> cmp = delegate(ProcEntry a, ProcEntry b)
        {
            int r;
            switch (sortCol)
            {
                case 0: r = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); break;
                case 1: r = a.Pid.CompareTo(b.Pid); break;
                case 2: r = a.Cpu.CompareTo(b.Cpu); break;
                case 3: r = a.Mem.CompareTo(b.Mem); break;
                case 4: r = a.Threads.CompareTo(b.Threads); break;
                case 5: r = a.Session.CompareTo(b.Session); break;
                case 6: r = a.Started.CompareTo(b.Started) * -1; break;
                default: r = string.Compare(a.Path ?? "", b.Path ?? "", StringComparison.OrdinalIgnoreCase); break;
            }
            if (r == 0) r = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            if (r == 0) r = a.Pid.CompareTo(b.Pid);
            return sortAsc ? r : -r;
        };

        Action render = delegate
        {
            uint selPid = 0; bool hadSel = false;
            if (lv.SelectedItems.Count > 0) { selPid = ((ProcEntry)lv.SelectedItems[0].Tag).Pid; hadSel = true; }
            int topIdx = lv.TopItem != null ? lv.TopItem.Index : 0;
            string q = txt.Text.Trim();
            shown.Clear();
            maxMem = 1;
            foreach (var p in all)
            {
                if (q.Length > 0 && p.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (p.Path ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                shown.Add(p);
                if (p.Mem > maxMem) maxMem = p.Mem;
            }
            shown.Sort(cmp);
            lv.BeginUpdate();
            lv.Items.Clear();
            ListViewItem selItem = null;
            foreach (var p in shown)
            {
                var it = new ListViewItem(p.Name);
                it.SubItems.Add(p.Pid.ToString());
                it.SubItems.Add(p.Cpu < 0 ? "—" : p.Cpu.ToString("0.0"));
                it.SubItems.Add(p.Mem.ToString("N1"));
                it.SubItems.Add(p.Threads.ToString());
                it.SubItems.Add(p.Session.ToString());
                it.SubItems.Add(FmtUptime(p.Started));
                it.SubItems.Add(p.Path ?? "");
                it.Tag = p;
                lv.Items.Add(it);
                if (hadSel && p.Pid == selPid) selItem = it;
            }
            if (selItem != null) selItem.Selected = true;
            if (topIdx > 0 && topIdx < lv.Items.Count) lv.TopItem = lv.Items[topIdx];
            lv.EndUpdate();
            lv.Invalidate();
            if (err != null) { lbl.Text = err; lbl.ForeColor = CBad; }
            else
            {
                double tot = 0; foreach (var p in all) tot += p.Mem;
                lbl.Text = "Процессов: " + (q.Length > 0 ? shown.Count + " из " + all.Count : all.Count.ToString()) + "  •  память: " + (tot / 1024.0).ToString("0.0") + " ГБ";
                lbl.ForeColor = CDim;
            }
        };

        lv.DrawColumnHeader -= DrawHeader;
        lv.DrawColumnHeader += delegate(object s, DrawListViewColumnHeaderEventArgs e)
        {
            using (var br = new SolidBrush(CField)) e.Graphics.FillRectangle(br, e.Bounds);
            using (var pen = new Pen(CBorder, 1f))
                e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            string t = e.Header.Text + (e.ColumnIndex == sortCol ? (sortAsc ? "  ▲" : "  ▼") : "");
            var r = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, t, fHead, r, e.ColumnIndex == sortCol ? CFg : CDim,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        };
        lv.DrawSubItem -= DrawSub;
        lv.DrawSubItem += delegate(object s, DrawListViewSubItemEventArgs e)
        {
            var p = e.Item.Tag as ProcEntry;
            bool sel = e.Item.Selected;
            Color back = sel ? CAccentDark : (e.ItemIndex % 2 == 0 ? CPanel : CAlt);
            using (var br = new SolidBrush(back)) e.Graphics.FillRectangle(br, e.Bounds);
            if (!sel)
                using (var pen = new Pen(CRowLine, 1f))
                    e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            Color fore = sel ? Color.White : CFg;
            if (p != null)
            {
                if (e.ColumnIndex == 3)
                {
                    int w = (int)((e.Bounds.Width - 8) * (p.Mem / maxMem));
                    if (w > 0)
                    {
                        Color bc = p.Mem >= 1024 ? CBad : (p.Mem >= 400 ? CWarn : CGood);
                        using (var br = new SolidBrush(Color.FromArgb(sel ? 110 : 75, bc)))
                            e.Graphics.FillRectangle(br, e.Bounds.X + 3, e.Bounds.Y + 4, w, e.Bounds.Height - 8);
                    }
                }
                else if (e.ColumnIndex == 2 && !sel)
                {
                    if (p.Cpu >= 50) fore = CBad;
                    else if (p.Cpu >= 15) fore = CWarn;
                    else if (p.Cpu < 0.05) fore = CDim;
                }
                else if ((e.ColumnIndex == 1 || e.ColumnIndex == 4 || e.ColumnIndex == 5 || e.ColumnIndex == 6 || e.ColumnIndex == 7) && !sel) fore = CDim;
            }
            var r = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, lv.Font, r, fore,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        lv.ColumnClick += delegate(object s, ColumnClickEventArgs e)
        {
            if (e.Column == sortCol) sortAsc = !sortAsc;
            else { sortCol = e.Column; sortAsc = (e.Column == 0 || e.Column == 1 || e.Column == 7); }
            render();
        };
        txt.TextChanged += delegate { render(); };

        Action load = null;
        load = delegate
        {
            if (busy || closed) return;
            busy = true;
            if (all.Count == 0) lbl.Text = "Загрузка ...";
            new Thread(delegate()
            {
                var list2 = new List<ProcEntry>();
                string e2 = null;
                long stamp = Stopwatch.GetTimestamp();
                int cr = cores;
                bool crLoaded = coresLoaded;
                try
                {
                    var scope = Scope(pc, @"root\cimv2");
                    if (!crLoaded)
                    {
                        WmiEach(scope, "SELECT NumberOfLogicalProcessors FROM Win32_ComputerSystem", delegate(ManagementObject o)
                        {
                            try { cr = Math.Max(1, Convert.ToInt32(o["NumberOfLogicalProcessors"])); crLoaded = true; } catch { }
                        });
                    }
                    WmiEach(scope, "SELECT Name,ProcessId,WorkingSetSize,ThreadCount,SessionId,ExecutablePath,CreationDate,KernelModeTime,UserModeTime FROM Win32_Process", delegate(ManagementObject o)
                    {
                        var p = new ProcEntry();
                        p.Name = Convert.ToString(o["Name"]);
                        p.Pid = Convert.ToUInt32(o["ProcessId"] ?? 0);
                        p.Mem = Convert.ToDouble(o["WorkingSetSize"] ?? 0) / 1048576.0;
                        p.Threads = Convert.ToUInt32(o["ThreadCount"] ?? 0);
                        p.Session = Convert.ToUInt32(o["SessionId"] ?? 0);
                        p.Path = o["ExecutablePath"] as string;
                        p.Started = DateTime.MinValue;
                        try { string cd = o["CreationDate"] as string; if (!string.IsNullOrEmpty(cd)) p.Started = ManagementDateTimeConverter.ToDateTime(cd); } catch { }
                        try { p.CpuTime = Convert.ToUInt64(o["KernelModeTime"] ?? 0) + Convert.ToUInt64(o["UserModeTime"] ?? 0); } catch { }
                        p.Cpu = -1;
                        list2.Add(p);
                    });
                }
                catch (Exception ex) { e2 = ShortErr(ex); }
                try
                {
                    if (!closed && f.IsHandleCreated)
                        f.BeginInvoke(new Action(delegate
                        {
                            busy = false;
                            if (closed) return;
                            cores = cr;
                            coresLoaded = crLoaded;
                            err = e2;
                            if (e2 == null)
                            {
                                double secs = prevStamp == 0 ? 0 : (stamp - prevStamp) / (double)Stopwatch.Frequency;
                                var cur = new Dictionary<uint, ulong>();
                                foreach (var p in list2)
                                {
                                    cur[p.Pid] = p.CpuTime;
                                    ulong prev;
                                    if (p.Pid != 0 && secs > 0.3 && prevCpu.TryGetValue(p.Pid, out prev) && p.CpuTime >= prev)
                                        p.Cpu = Math.Min(100.0, (p.CpuTime - prev) / 1e7 / secs / cores * 100.0);
                                }
                                prevCpu = cur; prevStamp = stamp;
                                all = list2;
                                if (needSecondSample)
                                {
                                    needSecondSample = false;
                                    once = new System.Windows.Forms.Timer { Interval = 1200 };
                                    once.Tick += delegate { if (once != null) { once.Stop(); once.Dispose(); once = null; } if (!closed) load(); };
                                    once.Start();
                                }
                            }
                            render();
                        }));
                    else busy = false;
                }
                catch { busy = false; }
            }) { IsBackground = true }.Start();
        };

        var tmr = new System.Windows.Forms.Timer { Interval = 3000 };
        tmr.Tick += delegate { if (chkAuto.Checked && !closed) load(); };
        tmr.Start();
        chkAuto.CheckedChanged += delegate { if (chkAuto.Checked) load(); };
        btnRef.Click += delegate { load(); };

        // Завершение процесса в фоновом потоке (UI не подвисает)
        btnKill.Click += delegate
        {
            if (lv.SelectedItems.Count == 0) return;
            var sp = (ProcEntry)lv.SelectedItems[0].Tag;
            string name = sp.Name; uint pid = sp.Pid;
            if (MessageBox.Show(f, "Завершить процесс " + name + " (PID " + pid + ") на " + pc + "?", "Подтверждение",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            btnKill.Enabled = false; lbl.Text = "Завершаю " + name + " ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                string kerr = "";
                try
                {
                    bool found = false;
                    WmiEach(Scope(pc, @"root\cimv2"), "SELECT * FROM Win32_Process WHERE ProcessId=" + pid, delegate(ManagementObject o)
                    {
                        found = true;
                        uint rc = Convert.ToUInt32(o.InvokeMethod("Terminate", new object[] { 0u }));
                        if (rc != 0) kerr = "код ошибки " + rc;
                        return false;
                    });
                    if (!found) kerr = "процесс уже завершён";
                }
                catch (Exception ex) { kerr = ShortErr(ex); }
                try
                {
                    if (!closed && f.IsHandleCreated)
                        f.BeginInvoke(new Action(delegate
                        {
                            btnKill.Enabled = true;
                            Log("kill-process", pc, name + " PID " + pid + (kerr.Length > 0 ? " ERR " + kerr : " ok"));
                            if (kerr.Length > 0) { lbl.Text = kerr; lbl.ForeColor = CBad; }
                            else load();
                        }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };

        f.Shown += delegate { load(); };
        f.FormClosed += delegate
        {
            closed = true;
            tmr.Stop(); tmr.Dispose();
            if (once != null) { once.Stop(); once.Dispose(); once = null; }
        };
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- программы (поиск / удаление + умное тихое MSI-удаление) ----------
    static string BuildUninstallCommand(AppEntry a, bool quiet)
    {
        string cmd = (quiet && !string.IsNullOrEmpty(a.Quiet)) ? a.Quiet : a.Uninstall;
        if (string.IsNullOrEmpty(cmd)) return null;
        cmd = cmd.Trim();
        // Если это MSI с /I (интерактивный режим), при тихом удалении заменяем на /X + /qn /norestart
        if (quiet && string.IsNullOrEmpty(a.Quiet) &&
            Regex.IsMatch(cmd, @"msiexec(?:\.exe)?", RegexOptions.IgnoreCase))
        {
            cmd = Regex.Replace(cmd, @"(/|-)I\s*(\{[0-9A-Fa-f\-]+\})", "/X $2", RegexOptions.IgnoreCase);
            if (!Regex.IsMatch(cmd, @"(/|-)q", RegexOptions.IgnoreCase))
                cmd += " /qn /norestart";
        }
        return cmd;
    }

    void Apps()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Программы: " + pc, 740, 560, 580, 420);
        var lblSearch = new Label { Text = "Поиск по названию / издателю", ForeColor = CDim, AutoSize = true, Location = new Point(16, 12), Font = fSmall };
        var txt = MakeSearch(new Point(16, 32), 708);
        var lv = MakeListView();
        var lvCard = WrapList(lv, new Point(16, 70), new Size(708, 386), AnchorAll);
        lv.Columns.Add("Название", 330); lv.Columns.Add("Версия", 120); lv.Columns.Add("Издатель", 220);
        var btnUninst = MakeButton("Удалить...", CBad, Color.White);
        btnUninst.Location = new Point(16, 468); btnUninst.Size = new Size(140, 36); btnUninst.Anchor = AnchorBL;
        var btnRef = MakeButton("Обновить", CTool, CFg);
        btnRef.Location = new Point(164, 468); btnRef.Size = new Size(112, 36); btnRef.Anchor = AnchorBL;
        var chkQuiet = MakeCheck("Тихое удаление (использует QuietUninstallString или /qn для MSI)", true);
        chkQuiet.Location = new Point(16, 514); chkQuiet.Anchor = AnchorBL;
        var lbl = new Label { Text = "Загрузка ...", ForeColor = CDim, AutoSize = false, Size = new Size(420, 24), Location = new Point(290, 474), Font = fSmall, Anchor = AnchorBL | AnchorStyles.Right };
        f.Controls.AddRange(new Control[] { lblSearch, txt, lvCard, btnUninst, btnRef, chkQuiet, lbl });
        f.AcceptButton = null;

        List<AppEntry> all = new List<AppEntry>();
        Action<string> render = delegate(string q)
        {
            lv.BeginUpdate();
            lv.Items.Clear();
            foreach (var a in all)
            {
                if (q.Length > 0 && a.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (a.Publisher ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var it = new ListViewItem(a.Name);
                it.SubItems.Add(a.Version);
                it.SubItems.Add(a.Publisher);
                it.Tag = a;
                lv.Items.Add(it);
            }
            lv.EndUpdate();
        };
        Action load = delegate
        {
            lbl.Text = "Загрузка списка программ ..."; lbl.ForeColor = CDim;
            btnRef.Enabled = false; btnUninst.Enabled = false;
            new Thread(delegate()
            {
                List<AppEntry> rows = new List<AppEntry>();
                string err = null;
                try { rows = ListApps(pc); } catch (Exception ex) { err = ShortErr(ex); }
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        all = rows;
                        render(txt.Text.Trim());
                        lbl.Text = err != null ? err : "Программ: " + rows.Count;
                        lbl.ForeColor = err != null ? CBad : CDim;
                        btnRef.Enabled = true; btnUninst.Enabled = true;
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        txt.TextChanged += delegate { render(txt.Text.Trim()); };
        btnRef.Click += delegate { load(); };
        btnUninst.Click += delegate
        {
            if (lv.SelectedItems.Count == 0) return;
            var a = (AppEntry)lv.SelectedItems[0].Tag;
            string cmd = BuildUninstallCommand(a, chkQuiet.Checked);
            if (string.IsNullOrEmpty(cmd)) { lbl.Text = "У программы нет команды удаления в реестре"; lbl.ForeColor = CBad; return; }
            if (MessageBox.Show(f, "Удалить «" + a.Name + "» на " + pc + "?\n\nБудет запущена штатная программа удаления:\n" + cmd,
                "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            lbl.Text = "Запускаю удаление ..."; lbl.ForeColor = CDim; btnUninst.Enabled = false;
            new Thread(delegate()
            {
                // Запускаем команду напрямую через Win32_Process.Create (без обрезки кавычек в cmd.exe /c)
                string err = RemoteCmd(pc, cmd);
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        Log("uninstall-app", pc, a.Name + (err.Length > 0 ? " ERR " + err : " запущено"));
                        lbl.Text = err.Length > 0 ? err : "Удаление «" + a.Name + "» запущено на " + pc + ". Обновите список через некоторое время.";
                        lbl.ForeColor = err.Length > 0 ? CBad : CGood;
                        btnUninst.Enabled = true;
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        f.Shown += delegate { txt.Focus(); load(); };
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- службы ----------
    void ShowServices()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Службы: " + pc, 760, 560, 620, 420);
        var lblS = new Label { Text = "Поиск по имени службы", ForeColor = CDim, AutoSize = true, Location = new Point(16, 12), Font = fSmall };
        var txt = MakeSearch(new Point(16, 32), 728);
        var lv = MakeListView();
        var lvCard = WrapList(lv, new Point(16, 70), new Size(728, 386), AnchorAll);
        lv.Columns.Add("Служба", 170); lv.Columns.Add("Отображаемое имя", 300); lv.Columns.Add("Состояние", 115); lv.Columns.Add("Запуск", 120);
        var btnStart = MakeButton("Запустить", CGoodBtn, Color.White);
        btnStart.Location = new Point(16, 468); btnStart.Size = new Size(120, 36); btnStart.Anchor = AnchorBL;
        var btnStop = MakeButton("Остановить", CBad, Color.White);
        btnStop.Location = new Point(144, 468); btnStop.Size = new Size(120, 36); btnStop.Anchor = AnchorBL;
        var btnRestart = MakeButton("Перезапустить", CTool, CFg);
        btnRestart.Location = new Point(272, 468); btnRestart.Size = new Size(134, 36); btnRestart.Anchor = AnchorBL;
        var btnRef = MakeButton("Обновить", CTool, CFg);
        btnRef.Location = new Point(414, 468); btnRef.Size = new Size(110, 36); btnRef.Anchor = AnchorBL;
        var lbl = MakeStatusLabel(new Point(16, 516), 728);
        var btns = new Button[] { btnStart, btnStop, btnRestart, btnRef };
        f.Controls.AddRange(new Control[] { lblS, txt, lvCard, btnStart, btnStop, btnRestart, btnRef, lbl });

        List<string[]> all = new List<string[]>();
        string after = null;
        Action<string> render = delegate(string q)
        {
            lv.BeginUpdate();
            lv.Items.Clear();
            foreach (var r in all)
            {
                if (q.Length > 0 && r[0].IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 && r[1].IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var it = new ListViewItem(r[0]);
                it.SubItems.Add(r[1]); it.SubItems.Add(SvcState(r[2])); it.SubItems.Add(SvcMode(r[3]));
                if (r[2] == "Running") it.Tag = CGood;
                lv.Items.Add(it);
            }
            lv.EndUpdate();
        };
        Action load = delegate
        {
            lbl.Text = "Загрузка списка служб ..."; lbl.ForeColor = CDim;
            foreach (var b in btns) b.Enabled = false;
            new Thread(delegate()
            {
                var rows = new List<string[]>();
                string err = null;
                try
                {
                    WmiEach(Scope(pc, @"root\cimv2"), "SELECT Name,DisplayName,State,StartMode FROM Win32_Service", delegate(ManagementObject o)
                    {
                        rows.Add(new string[] { Convert.ToString(o["Name"]), Convert.ToString(o["DisplayName"]), Convert.ToString(o["State"]), Convert.ToString(o["StartMode"]) });
                    });
                }
                catch (Exception ex) { err = ShortErr(ex); }
                rows.Sort(delegate(string[] a, string[] b) { return string.Compare(a[0], b[0], StringComparison.OrdinalIgnoreCase); });
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        all = rows;
                        render(txt.Text.Trim());
                        string tail = "Служб: " + rows.Count;
                        lbl.Text = err != null ? err : (after != null ? after + "   ·   " + tail : tail);
                        lbl.ForeColor = err != null ? CBad : CDim;
                        after = null;
                        foreach (var b in btns) b.Enabled = true;
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        Action<string> act = delegate(string kind)
        {
            if (lv.SelectedItems.Count == 0) return;
            string name = lv.SelectedItems[0].Text, disp = lv.SelectedItems[0].SubItems[1].Text;
            if (kind != "start" && MessageBox.Show(f, (kind == "stop" ? "Остановить" : "Перезапустить") + " службу «" + disp + "» (" + name + ") на " + pc + "?",
                "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            lbl.Text = "Выполняю ..."; lbl.ForeColor = CDim;
            foreach (var b in btns) b.Enabled = false;
            new Thread(delegate()
            {
                string err = "";
                try
                {
                    bool found = false;
                    WmiEach(Scope(pc, @"root\cimv2"), "SELECT * FROM Win32_Service WHERE Name='" + name.Replace("\\", "\\\\").Replace("'", "\\'") + "'", delegate(ManagementObject o)
                    {
                        found = true;
                        if (kind == "start") err = SvcErr(Convert.ToUInt32(o.InvokeMethod("StartService", null)));
                        else if (kind == "stop") err = SvcErr(Convert.ToUInt32(o.InvokeMethod("StopService", null)));
                        else
                        {
                            uint rc = Convert.ToUInt32(o.InvokeMethod("StopService", null));
                            if (rc != 0 && rc != 5 && rc != 6) err = SvcErr(rc);
                            else
                            {
                                for (int i = 0; i < 40; i++)
                                {
                                    o.Get();
                                    if (Convert.ToString(o["State"]) == "Stopped") break;
                                    Thread.Sleep(500);
                                }
                                err = SvcErr(Convert.ToUInt32(o.InvokeMethod("StartService", null)));
                            }
                        }
                        return false;
                    });
                    if (!found) err = "служба не найдена";
                }
                catch (Exception ex) { err = ShortErr(ex); }
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        Log("service-" + kind, pc, name + (err.Length > 0 ? " ERR " + err : " ok"));
                        if (err.Length > 0) { lbl.Text = disp + ": " + err; lbl.ForeColor = CBad; foreach (var b in btns) b.Enabled = true; }
                        else { after = "Готово: " + disp; load(); }
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        txt.TextChanged += delegate { render(txt.Text.Trim()); };
        btnRef.Click += delegate { load(); };
        btnStart.Click += delegate { act("start"); };
        btnStop.Click += delegate { act("stop"); };
        btnRestart.Click += delegate { act("restart"); };
        f.Shown += delegate { txt.Focus(); load(); };
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- автозагрузка (удаление в фоне) ----------
    void ShowAutostart()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Автозагрузка: " + pc, 780, 500, 620, 360);
        var note = new Label { Text = "Программы, запускаемые при входе любого пользователя (HKLM + общая папка Startup).", ForeColor = CDim, Font = fSmall, AutoSize = false, Size = new Size(748, 24), Location = new Point(16, 12), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
        var lv = MakeListView(false);
        var lvCard = WrapList(lv, new Point(16, 42), new Size(748, 376), AnchorAll);
        lv.Columns.Add("Источник", 190); lv.Columns.Add("Имя", 170); lv.Columns.Add("Команда", 370);
        var btnDelA = MakeButton("Убрать из автозагрузки...", CBad, Color.White);
        btnDelA.Location = new Point(16, 430); btnDelA.Size = new Size(216, 36); btnDelA.Anchor = AnchorBL;
        var btnRef = MakeButton("Обновить", CTool, CFg);
        btnRef.Location = new Point(240, 430); btnRef.Size = new Size(112, 36); btnRef.Anchor = AnchorBL;
        var lbl = new Label { Text = "Загрузка ...", ForeColor = CDim, AutoSize = false, Size = new Size(400, 24), Location = new Point(364, 436), Font = fSmall, Anchor = AnchorBL | AnchorStyles.Right };
        f.Controls.AddRange(new Control[] { note, lvCard, btnDelA, btnRef, lbl });

        Action load = delegate
        {
            lbl.Text = "Загрузка ..."; lbl.ForeColor = CDim;
            btnRef.Enabled = false; btnDelA.Enabled = false;
            new Thread(delegate()
            {
                List<AutoEntry> rows = new List<AutoEntry>();
                string err = null;
                try { rows = ListAuto(pc); } catch (Exception ex) { err = ShortErr(ex); }
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        lv.BeginUpdate();
                        lv.Items.Clear();
                        foreach (var a in rows)
                        {
                            var it = new ListViewItem(a.Source);
                            it.SubItems.Add(a.Name); it.SubItems.Add(a.Command);
                            lv.Items.Add(it);
                        }
                        lv.EndUpdate();
                        lv.Tag = rows;
                        lbl.Text = err != null ? err : "Записей: " + rows.Count;
                        lbl.ForeColor = err != null ? CBad : CDim;
                        btnRef.Enabled = true; btnDelA.Enabled = true;
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        btnRef.Click += delegate { load(); };
        btnDelA.Click += delegate
        {
            if (lv.SelectedItems.Count == 0) return;
            var rows = lv.Tag as List<AutoEntry>;
            int idx = lv.SelectedItems[0].Index;
            if (rows == null || idx < 0 || idx >= rows.Count) return;
            var a = rows[idx];
            if (MessageBox.Show(f, "Убрать «" + a.Name + "» из автозагрузки на " + pc + "?\n\n" + a.Command +
                "\n\nСама программа останется установленной, просто перестанет запускаться при входе.",
                "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            btnDelA.Enabled = false; btnRef.Enabled = false; lbl.Text = "Удаляю ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                string err = "";
                try
                {
                    if (a.RegSub != null)
                    {
                        uint rc = DelValue(pc, a.RegSub, a.Name);
                        if (rc != 0) err = "не удалось удалить значение реестра, код " + rc;
                    }
                    else { EnsureConn(pc); File.Delete(a.FilePath); }
                }
                catch (Exception ex) { err = ShortErr(ex); }
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        Log("autostart-remove", pc, a.Source + " / " + a.Name + (err.Length > 0 ? " ERR " + err : " ok"));
                        if (err.Length > 0) { lbl.Text = err; lbl.ForeColor = CBad; btnDelA.Enabled = true; btnRef.Enabled = true; }
                        else load();
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        f.Shown += delegate { load(); };
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- ресурсы и состояние ----------
    void ShowHardware()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Ресурсы и состояние: " + pc, 740, 590, 580, 420);
        var lv = MakeListView(false);
        var lvCard = WrapList(lv, new Point(16, 16), new Size(708, 502), AnchorAll);
        lv.Columns.Add("Параметр", 230); lv.Columns.Add("Значение", 340); lv.Columns.Add("Состояние", 120);
        var btnRef = MakeButton("Обновить", CTool, CFg);
        btnRef.Location = new Point(16, 530); btnRef.Size = new Size(112, 36); btnRef.Anchor = AnchorBL;
        var btnLhm = MakeButton("Датчики (LHM)...", CTool, CFg);
        btnLhm.Location = new Point(136, 530); btnLhm.Size = new Size(146, 36); btnLhm.Anchor = AnchorBL;
        var lbl = MakeStatusLabel(new Point(294, 536), 426);
        f.Controls.AddRange(new Control[] { lvCard, btnRef, btnLhm, lbl });

        Action load = delegate
        {
            btnRef.Enabled = false; lbl.Text = "Загрузка ..."; lbl.ForeColor = CDim;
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
                    add("СИСТЕМА", "", "", CAccent);
                    WmiEach(sc, "SELECT Manufacturer,Model,UserName FROM Win32_ComputerSystem", delegate(ManagementObject o)
                    {
                        add("Модель", (Convert.ToString(o["Manufacturer"]) + " " + Convert.ToString(o["Model"])).Trim(), "", null);
                        string u = Convert.ToString(o["UserName"]);
                        add("Вошёл пользователь", u.Length > 0 ? u : "никто (консоль свободна)", "", null);
                    });
                    try { WmiEach(sc, "SELECT SerialNumber FROM Win32_BIOS", delegate(ManagementObject o) { add("Серийный номер", Convert.ToString(o["SerialNumber"]), "", null); }); } catch { }
                    WmiEach(sc, "SELECT Caption,LastBootUpTime,FreePhysicalMemory,TotalVisibleMemorySize FROM Win32_OperatingSystem", delegate(ManagementObject o)
                    {
                        add("ОС", Convert.ToString(o["Caption"]).Trim(), "", null);
                        DateTime boot = ManagementDateTimeConverter.ToDateTime(Convert.ToString(o["LastBootUpTime"]));
                        TimeSpan up = DateTime.Now - boot;
                        string upTxt = up.TotalDays >= 1 ? (int)up.TotalDays + " д " + up.Hours + " ч" : up.Hours + " ч " + up.Minutes + " мин";
                        bool old = up.TotalDays >= 30;
                        add("Аптайм", upTxt + "  (с " + boot.ToString("dd.MM.yyyy HH:mm") + ")", old ? "Давно без перезагрузки" : "Норма", old ? (object)CWarn : null);
                        double tot = Convert.ToDouble(o["TotalVisibleMemorySize"]) * 1024, free = Convert.ToDouble(o["FreePhysicalMemory"]) * 1024;
                        double pct = tot > 0 ? (tot - free) / tot * 100 : 0;
                        add("Оперативная память", "занято " + Gb(tot - free) + " из " + Gb(tot) + " (" + pct.ToString("0") + "%)", PctWord(pct), PctColor(pct));
                    });
                    add("ПРОЦЕССОР", "", "", CAccent);
                    WmiEach(sc, "SELECT Name,LoadPercentage,NumberOfLogicalProcessors FROM Win32_Processor", delegate(ManagementObject o)
                    {
                        double ld = o["LoadPercentage"] == null ? 0 : Convert.ToDouble(o["LoadPercentage"]);
                        add(Convert.ToString(o["Name"]).Trim(), "загрузка " + ld.ToString("0") + "%, потоков: " + Convert.ToString(o["NumberOfLogicalProcessors"]), PctWord(ld), PctColor(ld));
                    });
                    add("ЛОГИЧЕСКИЕ ДИСКИ", "", "", CAccent);
                    WmiEach(sc, "SELECT DeviceID,VolumeName,Size,FreeSpace FROM Win32_LogicalDisk WHERE DriveType=3", delegate(ManagementObject o)
                    {
                        double size = Convert.ToDouble(o["Size"] ?? 0), fr = Convert.ToDouble(o["FreeSpace"] ?? 0);
                        if (size <= 0) return;
                        double used = (size - fr) / size * 100;
                        string vol = Convert.ToString(o["VolumeName"]);
                        add("Диск " + Convert.ToString(o["DeviceID"]) + (vol.Length > 0 ? "  (" + vol + ")" : ""),
                            "свободно " + Gb(fr) + " из " + Gb(size) + " (занято " + used.ToString("0") + "%)",
                            (fr < 5368709120.0 && used >= 75) ? "Мало места" : PctWord(used), (fr < 5368709120.0 && used >= 75) ? CBad : PctColor(used));
                    });
                    add("ФИЗИЧЕСКИЕ ДИСКИ И ЗДОРОВЬЕ (SMART)", "", "", CAccent);
                    bool gotStorage = false;
                    try
                    {
                        var st = Scope(pc, @"root\Microsoft\Windows\Storage");
                        st.Connect();
                        var rel = new Dictionary<string, string>();
                        try
                        {
                            WmiEach(st, "SELECT DeviceId,Temperature,Wear,PowerOnHours,ReadErrorsTotal,WriteErrorsTotal FROM MSFT_StorageReliabilityCounter", delegate(ManagementObject o)
                            {
                                string did = Convert.ToString(o["DeviceId"]) ?? "";
                                var parts = new List<string>();
                                int dt = Convert.ToInt32(o["Temperature"] ?? 0);
                                if (dt > 5 && dt < 110) parts.Add(dt + " °C");
                                int wear = Convert.ToInt32(o["Wear"] ?? 0);
                                if (wear > 0 && wear <= 100) parts.Add("износ " + wear + "%");
                                ulong hrs = Convert.ToUInt64(o["PowerOnHours"] ?? 0);
                                if (hrs > 0) parts.Add(hrs + " ч");
                                ulong rerr = Convert.ToUInt64(o["ReadErrorsTotal"] ?? 0);
                                ulong werr = Convert.ToUInt64(o["WriteErrorsTotal"] ?? 0);
                                if (rerr + werr > 0) parts.Add("ошибок: " + (rerr + werr));
                                if (parts.Count > 0) rel[did] = string.Join(", ", parts.ToArray());
                            });
                        }
                        catch { }
                        WmiEach(st, "SELECT DeviceId,FriendlyName,MediaType,HealthStatus,Size FROM MSFT_PhysicalDisk", delegate(ManagementObject o)
                        {
                            gotStorage = true;
                            string did = Convert.ToString(o["DeviceId"]) ?? "";
                            string name = (Convert.ToString(o["FriendlyName"]) ?? "").Trim();
                            string mt = MediaTypeName(Convert.ToInt32(o["MediaType"] ?? 0));
                            int hs = Convert.ToInt32(o["HealthStatus"] ?? 5);
                            string val = Gb(Convert.ToDouble(o["Size"] ?? 0)) + (mt.Length > 0 ? "  " + mt : "");
                            string extra;
                            if (rel.TryGetValue(did, out extra) && extra.Length > 0) val += "  (" + extra + ")";
                            Color hc = hs == 0 ? CGood : (hs == 1 ? CWarn : (hs == 2 ? CBad : CDim));
                            add(name.Length > 0 ? name : ("Диск #" + did), val, DiskHealthWord(hs), hc);
                        });
                    }
                    catch { }
                    if (!gotStorage)
                    {
                        WmiEach(sc, "SELECT Model,Status,Size,InterfaceType FROM Win32_DiskDrive", delegate(ManagementObject o)
                        {
                            string st = Convert.ToString(o["Status"]);
                            bool ok = string.Equals(st, "OK", StringComparison.OrdinalIgnoreCase);
                            add(Convert.ToString(o["Model"]).Trim(), Gb(Convert.ToDouble(o["Size"] ?? 0)) + "  " + Convert.ToString(o["InterfaceType"]), ok ? "OK" : st, ok ? (object)CGood : CBad);
                        });
                    }
                    try
                    {
                        bool any = false, fail = false;
                        WmiEach(Scope(pc, @"root\wmi"), "SELECT PredictFailure FROM MSStorageDriver_FailureStatus", delegate(ManagementObject o)
                        { any = true; if (Convert.ToBoolean(o["PredictFailure"])) fail = true; });
                        if (any) add("SMART: прогноз отказа", fail ? "ДИСК СООБЩАЕТ О СКОРОМ ОТКАЗЕ" : "нет предупреждений", fail ? "Опасно" : "OK", fail ? CBad : CGood);
                        else add("SMART: прогноз отказа", "нет данных", "", CDim);
                    }
                    catch { add("SMART: прогноз отказа", "нет данных", "", CDim); }
                    add("ТЕМПЕРАТУРА ЦП И ДАТЧИКИ", "", "", CAccent);
                    bool anyTemp = false, acpiDenied = false;
                    var httpTemps = ReadLhmHttpTemps(pc);
                    foreach (var kv in httpTemps)
                    {
                        anyTemp = true;
                        add(kv.Key, kv.Value.ToString("0.0") + " °C", kv.Value >= 85 ? "Перегрев" : (kv.Value >= 70 ? "Высокая" : "Норма"), TempColor(kv.Value));
                    }
                    foreach (var hwmNs in new string[] { @"root\LibreHardwareMonitor", @"root\OpenHardwareMonitor" })
                    {
                        if (anyTemp) break;
                        try
                        {
                            var hsc = Scope(pc, hwmNs);
                            hsc.Connect();
                            WmiEach(hsc, "SELECT Name,Value FROM Sensor WHERE SensorType='Temperature'", delegate(ManagementObject o)
                            {
                                double t = Convert.ToDouble(o["Value"] ?? 0);
                                if (t <= 5 || t >= 130) return;
                                anyTemp = true;
                                add(Convert.ToString(o["Name"]), t.ToString("0.0") + " °C", t >= 85 ? "Перегрев" : (t >= 70 ? "Высокая" : "Норма"), TempColor(t));
                            });
                        }
                        catch { }
                    }
                    if (!anyTemp)
                    {
                        try
                        {
                            WmiEach(Scope(pc, @"root\wmi"), "SELECT CurrentTemperature,InstanceName FROM MSAcpi_ThermalZoneTemperature", delegate(ManagementObject o)
                            {
                                double t = Convert.ToDouble(o["CurrentTemperature"] ?? 0) / 10.0 - 273.15;
                                if (t <= 5 || t >= 130) return;
                                anyTemp = true;
                                add("Тепловая зона (ACPI)", t.ToString("0") + " °C", t >= 85 ? "Перегрев" : (t >= 70 ? "Высокая" : "Норма"), TempColor(t));
                            });
                        }
                        catch (UnauthorizedAccessException) { acpiDenied = true; }
                        catch (ManagementException mex) { if (mex.ErrorCode == ManagementStatus.AccessDenied) acpiDenied = true; }
                        catch { }
                    }
                    if (!anyTemp)
                    {
                        try
                        {
                            WmiEach(sc, "SELECT Name,Temperature,HighPrecisionTemperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation", delegate(ManagementObject o)
                            {
                                double hp = Convert.ToDouble(o["HighPrecisionTemperature"] ?? 0);
                                double t = hp > 2000 ? (hp / 10.0 - 273.15) : (Convert.ToDouble(o["Temperature"] ?? 0) - 273.15);
                                if (t <= 5 || t >= 130) return;
                                anyTemp = true;
                                add("Тепловая зона (" + Convert.ToString(o["Name"]) + ")", t.ToString("0.0") + " °C", t >= 85 ? "Перегрев" : (t >= 70 ? "Высокая" : "Норма"), TempColor(t));
                            });
                        }
                        catch { }
                    }
                    if (!anyTemp)
                    {
                        try
                        {
                            WmiEach(sc, "SELECT Name,CurrentReading FROM Win32_TemperatureProbe", delegate(ManagementObject o)
                            {
                                if (o["CurrentReading"] == null) return;
                                double t = Convert.ToDouble(o["CurrentReading"]) / 10.0;
                                if (t <= 5 || t >= 130) return;
                                anyTemp = true;
                                add(Convert.ToString(o["Name"]) ?? "Датчик температуры", t.ToString("0.0") + " °C", t >= 85 ? "Перегрев" : (t >= 70 ? "Высокая" : "Норма"), TempColor(t));
                            });
                        }
                        catch { }
                    }
                    if (!anyTemp)
                    {
                        string msg = acpiDenied
                            ? "Нет прав администратора для чтения ACPI-датчиков (или нажмите «Датчики (LHM)...»)"
                            : "BIOS/ACPI не отдаёт датчик — нажмите «Датчики (LHM)...» для установки LibreHardwareMonitor";
                        add("Температура ЦП", msg, "", acpiDenied ? (object)CWarn : CDim);
                    }
                }
                catch (Exception ex) { err = ShortErr(ex); }
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        lv.BeginUpdate();
                        lv.Items.Clear();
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
        btnLhm.Click += delegate { ShowDeploySensors(); load(); };
        f.Shown += delegate { load(); };
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- обновления Windows ----------
    void ShowUpdates()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Обновления Windows: " + pc, 780, 550, 620, 380);
        var lblS = new Label { Text = "Поиск (KB, описание)", ForeColor = CDim, AutoSize = true, Location = new Point(16, 12), Font = fSmall };
        var txt = MakeSearch(new Point(16, 32), 748);
        var lv = MakeListView();
        var lvCard = WrapList(lv, new Point(16, 70), new Size(748, 418), AnchorAll);
        lv.Columns.Add("KB", 110); lv.Columns.Add("Описание", 190); lv.Columns.Add("Установлено", 140); lv.Columns.Add("Кем", 260);
        var btnRef = MakeButton("Обновить", CTool, CFg);
        btnRef.Location = new Point(16, 500); btnRef.Size = new Size(112, 36); btnRef.Anchor = AnchorBL;
        var lbl = MakeStatusLabel(new Point(140, 506), 620);
        f.Controls.AddRange(new Control[] { lblS, txt, lvCard, btnRef, lbl });

        var all = new List<string[]>();
        string summary = "", err = null;
        Action render = delegate
        {
            string q = txt.Text.Trim();
            lv.BeginUpdate(); lv.Items.Clear();
            foreach (var r in all)
            {
                if (q.Length > 0 && (r[0] + " " + r[1] + " " + r[3]).IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var it = new ListViewItem(r[0]); it.SubItems.Add(r[1]); it.SubItems.Add(r[2]); it.SubItems.Add(r[3]);
                lv.Items.Add(it);
            }
            lv.EndUpdate();
        };
        txt.TextChanged += delegate { render(); };
        Action load = delegate
        {
            btnRef.Enabled = false; lbl.Text = "Загрузка ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                var rows = new List<string[]>(); string e = null; DateTime last = DateTime.MinValue;
                try
                {
                    WmiEach(Scope(pc, @"root\cimv2"), "SELECT HotFixID,Description,InstalledOn,InstalledBy FROM Win32_QuickFixEngineering", delegate(ManagementObject o)
                    {
                        string ds = Convert.ToString(o["InstalledOn"]); DateTime d; long ticks = 0; string shown = ds;
                        if (DateTime.TryParse(ds, System.Globalization.CultureInfo.CurrentCulture, System.Globalization.DateTimeStyles.None, out d) ||
                            DateTime.TryParse(ds, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d))
                        { ticks = d.Ticks; shown = d.ToString("dd.MM.yyyy"); if (d > last) last = d; }
                        rows.Add(new string[] { Convert.ToString(o["HotFixID"]), Convert.ToString(o["Description"]), shown, Convert.ToString(o["InstalledBy"]), ticks.ToString() });
                    });
                }
                catch (Exception ex) { e = ShortErr(ex); }
                rows.Sort(delegate(string[] a, string[] b) { return long.Parse(b[4]).CompareTo(long.Parse(a[4])); });
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        all = rows; err = e; render();
                        bool stale = last != DateTime.MinValue && (DateTime.Now - last).TotalDays > 60;
                        summary = "Обновлений: " + rows.Count + (last != DateTime.MinValue ? ".  Последнее: " + last.ToString("dd.MM.yyyy") + " (" + (int)(DateTime.Now - last).TotalDays + " дн назад)" : "");
                        lbl.Text = err != null ? err : summary;
                        lbl.ForeColor = err != null ? CBad : (stale ? CWarn : CDim);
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

    // ---------- лицензии и активация ----------
    void ShowLicenses()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Лицензии и активация: " + pc, 900, 450, 700, 300);
        var lv = MakeListView();
        var lvCard = WrapList(lv, new Point(16, 16), new Size(868, 356), AnchorAll);
        lv.Columns.Add("Продукт", 320); lv.Columns.Add("Тип", 80); lv.Columns.Add("Состояние", 190); lv.Columns.Add("Ключ", 140); lv.Columns.Add("Примечание", 200);
        var btnRef = MakeButton("Обновить", CTool, CFg);
        btnRef.Location = new Point(16, 386); btnRef.Size = new Size(112, 36); btnRef.Anchor = AnchorBL;
        var lbl = MakeStatusLabel(new Point(140, 392), 740);
        f.Controls.AddRange(new Control[] { lvCard, btnRef, lbl });

        Action load = delegate
        {
            btnRef.Enabled = false; lbl.Text = "Загрузка ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                var items = new List<ListViewItem>();
                string err = null;
                int winStatus = -1;
                try
                {
                    var sc = Scope(pc, @"root\cimv2");
                    WmiEach(sc, "SELECT Name,Description,LicenseStatus,PartialProductKey,ApplicationId,GracePeriodRemaining,KeyManagementServiceMachine FROM SoftwareLicensingProduct WHERE PartialProductKey IS NOT NULL", delegate(ManagementObject o)
                    {
                        string app = Convert.ToString(o["ApplicationId"]).ToLowerInvariant();
                        string kind = app == "55c92734-d682-4d71-983e-d6ec3f16059f" ? "Windows" : (app == "0ff1ce15-a989-479d-af46-f275c6370663" ? "Office" : "Другое");
                        int st = Convert.ToInt32(o["LicenseStatus"]);
                        string desc = Convert.ToString(o["Description"]);
                        var mc = Regex.Match(desc, @",\s*([\w\-]+)\s+channel", RegexOptions.IgnoreCase);
                        var note = new List<string>();
                        if (mc.Success) note.Add(mc.Groups[1].Value);
                        string kms = Convert.ToString(o["KeyManagementServiceMachine"]);
                        if (kms.Length > 0) note.Add("KMS: " + kms);
                        uint grace = o["GracePeriodRemaining"] == null ? 0 : Convert.ToUInt32(o["GracePeriodRemaining"]);
                        if (st != 1 && grace > 0) note.Add("осталось " + (grace / 1440) + " дн");
                        var it = new ListViewItem(Convert.ToString(o["Name"]));
                        it.SubItems.Add(kind); it.SubItems.Add(LicWord(st));
                        it.SubItems.Add("…" + Convert.ToString(o["PartialProductKey"]));
                        it.SubItems.Add(string.Join(", ", note.ToArray()));
                        it.Tag = st == 1 ? (Color?)null : (Color?)(st == 0 || st == 5 ? CBad : CWarn);
                        items.Add(it);
                        if (kind == "Windows") winStatus = (winStatus == 1 || st == 1) ? 1 : st;
                    });
                    try
                    {
                        WmiEach(sc, "SELECT OA3xOriginalProductKey FROM SoftwareLicensingService", delegate(ManagementObject o)
                        {
                            string k = Convert.ToString(o["OA3xOriginalProductKey"]);
                            var it = new ListViewItem("Ключ, вшитый в BIOS/UEFI (OEM)");
                            it.SubItems.Add("Windows"); it.SubItems.Add(k.Length > 0 ? "есть" : "не вшит"); it.SubItems.Add(k); it.SubItems.Add("");
                            items.Add(it);
                        });
                    }
                    catch { }
                }
                catch (Exception ex) { err = ShortErr(ex); }
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        lv.BeginUpdate(); lv.Items.Clear();
                        foreach (var it in items) lv.Items.Add(it);
                        lv.EndUpdate();
                        if (err != null) { lbl.Text = err; lbl.ForeColor = CBad; }
                        else if (items.Count == 0) { lbl.Text = "Лицензионные записи не найдены"; lbl.ForeColor = CWarn; }
                        else if (winStatus == 1) { lbl.Text = "Windows активирована"; lbl.ForeColor = CGood; }
                        else if (winStatus >= 0) { lbl.Text = "Windows НЕ активирована: " + LicWord(winStatus); lbl.ForeColor = CBad; }
                        else { lbl.Text = "Записей: " + items.Count; lbl.ForeColor = CDim; }
                        btnRef.Enabled = true;
                        if (err == null) Log("licenses", pc, "windows=" + (winStatus >= 0 ? LicWord(winStatus) : "?"));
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

    // ---------- очистка Temp и кэша браузеров ----------
    static long DirSize(string path)
    {
        long sum = 0;
        try
        {
            var root = new DirectoryInfo(path);
            foreach (var fi in root.GetFiles()) { try { sum += fi.Length; } catch { } }
            foreach (var di in root.GetDirectories())
            {
                if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                sum += DirSize(di.FullName);
            }
        }
        catch { }
        return sum;
    }

    static void CleanDir(string path, ref long freed, ref int files)
    {
        DirectoryInfo root;
        try { root = new DirectoryInfo(path); if (!root.Exists || (root.Attributes & FileAttributes.ReparsePoint) != 0) return; }
        catch { return; }
        FileInfo[] fl;
        try { fl = root.GetFiles(); } catch { fl = new FileInfo[0]; }
        foreach (var fi in fl) { try { long len = fi.Length; fi.Delete(); freed += len; files++; } catch { } }
        DirectoryInfo[] dl;
        try { dl = root.GetDirectories(); } catch { dl = new DirectoryInfo[0]; }
        foreach (var di in dl)
        {
            if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            CleanDir(di.FullName, ref freed, ref files);
            try { di.Delete(false); } catch { }
        }
    }

    void ShowTempClean()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Очистка Temp / кэша: " + pc, 740, 510, 580, 380);
        var lv = MakeListView();
        var lvCard = WrapList(lv, new Point(16, 16), new Size(708, 386), AnchorAll);
        lv.Columns.Add("Что очищается", 490); lv.Columns.Add("Занимает", 200);
        var btnClean = MakeButton("Очистить выбранное...", CBad, Color.White);
        btnClean.Location = new Point(16, 414); btnClean.Size = new Size(216, 36); btnClean.Anchor = AnchorBL;
        var btnRef = MakeButton("Пересчитать", CTool, CFg);
        btnRef.Location = new Point(240, 414); btnRef.Size = new Size(124, 36); btnRef.Anchor = AnchorBL;
        var lbl = new Label { Text = "Загрузка ...", ForeColor = CDim, AutoSize = false, Size = new Size(348, 24), Location = new Point(376, 420), Font = fSmall, Anchor = AnchorBL | AnchorStyles.Right };
        var hint = new Label { Text = "Удаляются только временные файлы и кэш браузеров (Chrome, Edge). Документы и профиль не затрагиваются; занятые файлы пропускаются.", ForeColor = CDim, Font = fSmall, AutoSize = false, Size = new Size(708, 36), Location = new Point(16, 460), Anchor = AnchorBL | AnchorStyles.Right };
        f.Controls.AddRange(new Control[] { lvCard, btnClean, btnRef, lbl, hint });
        string doneMsg = null;

        Action load = delegate
        {
            lbl.Text = "Считаю размеры ..."; lbl.ForeColor = CDim;
            btnRef.Enabled = false; btnClean.Enabled = false;
            lv.Items.Clear();
            new Thread(delegate()
            {
                var targets = new List<string[]>();
                string err = null;
                try
                {
                    EnsureConn(pc);
                    targets.Add(new string[] { "Windows\\Temp (системный)", Unc(pc, @"C:\Windows\Temp") });
                    foreach (var d in Directory.GetDirectories(Unc(pc, @"C:\Users")))
                    {
                        string u = Path.GetFileName(d);
                        if ((new DirectoryInfo(d).Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        string[] skip = { "Public", "Default", "Default User", "All Users" };
                        if (Array.IndexOf(skip, u) >= 0 || u.StartsWith("defaultuser", StringComparison.OrdinalIgnoreCase)) continue;
                        string loc = Path.Combine(d, @"AppData\Local");
                        targets.Add(new string[] { "Профиль " + u + ": Temp и кэш браузеров",
                            string.Join("|", new string[] {
                                Path.Combine(loc, "Temp"),
                                Path.Combine(loc, @"Microsoft\Windows\INetCache"),
                                Path.Combine(loc, @"Google\Chrome\User Data\Default\Cache"),
                                Path.Combine(loc, @"Google\Chrome\User Data\Default\Code Cache"),
                                Path.Combine(loc, @"Microsoft\Edge\User Data\Default\Cache"),
                                Path.Combine(loc, @"Microsoft\Edge\User Data\Default\Code Cache") }) });
                    }
                }
                catch (Exception ex) { err = ShortErr(ex); }
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        lv.BeginUpdate();
                        foreach (var t in targets) { var it = new ListViewItem(t[0]); it.SubItems.Add("считаю ..."); it.Name = t[1]; lv.Items.Add(it); }
                        lv.EndUpdate();
                        if (err != null) { lbl.Text = err; lbl.ForeColor = CBad; btnRef.Enabled = true; }
                    }));
                }
                catch { return; }
                if (err != null) return;
                long total = 0;
                for (int i = 0; i < targets.Count; i++)
                {
                    long sz = 0;
                    foreach (var p in targets[i][1].Split('|')) sz += DirSize(p);
                    total += sz;
                    int idx = i; long szc = sz;
                    try { f.BeginInvoke(new Action(delegate { if (idx < lv.Items.Count) lv.Items[idx].SubItems[1].Text = FmtSize(szc); })); } catch { return; }
                }
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        lbl.Text = (doneMsg != null ? doneMsg + "   ·   осталось: " : "Всего можно освободить: ") + FmtSize(total);
                        lbl.ForeColor = doneMsg != null ? CGood : CDim;
                        doneMsg = null;
                        btnRef.Enabled = true; btnClean.Enabled = true;
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        btnRef.Click += delegate { load(); };
        btnClean.Click += delegate
        {
            if (lv.SelectedItems.Count == 0) return;
            string what = lv.SelectedItems[0].Text, paths = lv.SelectedItems[0].Name;
            if (MessageBox.Show(f, "Очистить: " + what + "\nна " + pc + "?\n\nФайлы, которые сейчас используются программами, будут пропущены.",
                "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            lbl.Text = "Очищаю ..."; lbl.ForeColor = CDim;
            btnRef.Enabled = false; btnClean.Enabled = false;
            new Thread(delegate()
            {
                long freed = 0; int files = 0;
                foreach (var p in paths.Split('|')) CleanDir(p, ref freed, ref files);
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        Log("temp-clean", pc, what + ": удалено файлов " + files + ", освобождено " + FmtSize(freed));
                        doneMsg = "Удалено файлов: " + files + ", освобождено " + FmtSize(freed);
                        load();
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        f.Shown += delegate { load(); };
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- журнал действий (tail-чтение + фильтр) ----------
    void ShowLog()
    {
        var f = MakeDlg("Журнал действий", 860, 520, 560, 340);
        var txtFilter = MakeSearch(new Point(16, 14), 828);
        SetPlaceholder(txtFilter, "Фильтр по ПК, пользователю или действию...");

        var card = new CardPanel { Location = new Point(16, 52), Size = new Size(828, 404), Padding = new Padding(8), Anchor = AnchorAll };
        var box = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            BackColor = CPanel,
            ForeColor = CFg,
            Font = fMono,
            WordWrap = false
        };
        card.Controls.Add(box);

        string[] tailLines = new string[0];
        try
        {
            string raw = ReadTailLines(LogFile, 1000);
            if (raw.Length > 0) tailLines = raw.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        }
        catch (Exception ex) { tailLines = new string[] { ex.Message }; }

        Action render = delegate
        {
            string q = txtFilter.Text.Trim();
            if (tailLines.Length == 0) { box.Text = "Журнал пуст"; return; }
            var sb = new StringBuilder();
            foreach (var l in tailLines)
                if (q.Length == 0 || l.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) sb.AppendLine(l);
            box.Text = sb.Length > 0 ? sb.ToString() : "Ничего не найдено";
            box.SelectionStart = box.TextLength;
            box.ScrollToCaret();
        };
        txtFilter.TextChanged += delegate { render(); };
        render();

        var open = MakeButton("Открыть файл", CTool, CFg);
        open.Location = new Point(16, 468); open.Size = new Size(146, 36); open.Anchor = AnchorBL;
        open.Click += delegate { try { if (File.Exists(LogFile)) Process.Start("notepad.exe", "\"" + LogFile + "\""); } catch { } };
        var lbl = MakeStatusLabel(new Point(176, 474), 668);
        lbl.Text = "Показаны последние записи (до 1000 строк). Авторотация при превышении 5 МБ.";
        f.Controls.AddRange(new Control[] { txtFilter, card, open, lbl });
        f.ShowDialog(this);
        f.Dispose();
    }
}
