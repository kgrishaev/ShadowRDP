using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

partial class MainForm
{
    // ---------- сеть ----------
    void ShowNetwork()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Сеть: " + pc, 980, 690, 760, 520);
        var lblA = new Label { Text = "Сетевые адаптеры", ForeColor = CDim, AutoSize = true, Location = new Point(16, 12), Font = fSmall };
        var lvA = MakeListView();
        var cardA = WrapList(lvA, new Point(16, 32), new Size(948, 134), AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right);
        lvA.Columns.Add("Адаптер", 230); lvA.Columns.Add("IP", 130); lvA.Columns.Add("Маска", 115); lvA.Columns.Add("Шлюз", 115);
        lvA.Columns.Add("DNS", 150); lvA.Columns.Add("MAC", 130); lvA.Columns.Add("DHCP", 60);
        var lblC = new Label { Text = "TCP-соединения (с процессом)", ForeColor = CDim, AutoSize = true, Location = new Point(16, 178), Font = fSmall };
        var txt = MakeSearch(new Point(16, 198), 420);
        txt.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        var chk = MakeCheck("Только установленные", true);
        chk.Location = new Point(456, 202); chk.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        var lvC = MakeListView();
        var cardC = WrapList(lvC, new Point(16, 234), new Size(948, 336), AnchorAll);
        lvC.Columns.Add("Процесс", 200); lvC.Columns.Add("PID", 70); lvC.Columns.Add("Локальный адрес", 210); lvC.Columns.Add("Удалённый адрес", 250); lvC.Columns.Add("Состояние", 130);
        var btnRef = MakeButton("Обновить", CTool, CFg);
        btnRef.Location = new Point(16, 582); btnRef.Size = new Size(112, 36); btnRef.Anchor = AnchorBL;
        var btnDns = MakeButton("Сбросить DNS-кэш", CTool, CFg);
        btnDns.Location = new Point(136, 582); btnDns.Size = new Size(164, 36); btnDns.Anchor = AnchorBL;
        var btnRenew = MakeButton("Обновить IP (DHCP)", CTool, CFg);
        btnRenew.Location = new Point(308, 582); btnRenew.Size = new Size(180, 36); btnRenew.Anchor = AnchorBL;
        var btnAdp = MakeButton("Перезапустить адаптер", CBad, Color.White);
        btnAdp.Location = new Point(496, 582); btnAdp.Size = new Size(204, 36); btnAdp.Anchor = AnchorBL;
        var lbl = MakeStatusLabel(new Point(16, 632), 948);
        f.Controls.AddRange(new Control[] { lblA, cardA, lblC, txt, chk, cardC, btnRef, btnDns, btnRenew, btnAdp, lbl });

        Action<string, string, Func<string>> netAct = delegate(string kind, string okText, Func<string> work)
        {
            lbl.Text = "Выполняю ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                string e;
                try { e = work(); } catch (Exception ex) { e = ShortErr(ex); }
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        Log(kind, pc, okText + (e.Length > 0 ? " ERR " + e : " ok"));
                        lbl.Text = e.Length > 0 ? e : okText; lbl.ForeColor = e.Length > 0 ? CBad : CGood;
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        btnDns.Click += delegate { netAct("dns-flush", "Кэш DNS сброшен на " + pc, delegate { return RemoteCmd(pc, "ipconfig.exe /flushdns"); }); };
        btnRenew.Click += delegate
        {
            if (MessageBox.Show(f, "Обновить IP-адрес по DHCP на " + pc + "?\nСвязь с ПК на несколько секунд прервётся.", "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            netAct("dhcp-renew", "Запрос нового IP отправлен на " + pc, delegate { return RemoteCmd(pc, "cmd.exe /c ipconfig /release & ipconfig /renew"); });
        };
        btnAdp.Click += delegate
        {
            if (lvA.SelectedItems.Count == 0) { lbl.Text = "Выберите адаптер в верхнем списке"; lbl.ForeColor = CWarn; return; }
            string idx = lvA.SelectedItems[0].Name, dsc = lvA.SelectedItems[0].Text;
            if (MessageBox.Show(f, "Отключить и снова включить адаптер «" + dsc + "» на " + pc + "?\nСвязь с ПК пропадёт на несколько секунд.", "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            netAct("adapter-restart", "Адаптер «" + dsc + "» перезапускается на " + pc, delegate
            {
                string conn = null;
                WmiEach(Scope(pc, @"root\cimv2"), "SELECT NetConnectionID FROM Win32_NetworkAdapter WHERE Index=" + int.Parse(idx), delegate(ManagementObject o)
                {
                    conn = Convert.ToString(o["NetConnectionID"]);
                });
                if (string.IsNullOrEmpty(conn) || Regex.IsMatch(conn, "[\"&|<>^%]")) return "не удалось безопасно определить имя подключения";
                return RemoteCmd(pc, "cmd.exe /c netsh interface set interface name=\"" + conn + "\" admin=disabled & ping -n 5 127.0.0.1 >nul & netsh interface set interface name=\"" + conn + "\" admin=enabled");
            });
        };

        var conns = new List<string[]>();
        string connErr = null;
        Action render = delegate
        {
            string q = txt.Text.Trim();
            lvC.BeginUpdate(); lvC.Items.Clear();
            int n = 0;
            foreach (var c in conns)
            {
                if (chk.Checked && c[5] != "5") continue;
                if (q.Length > 0 && (c[0] + " " + c[1] + " " + c[2] + " " + c[3]).IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var it = new ListViewItem(c[0]);
                it.SubItems.Add(c[1]); it.SubItems.Add(c[2]); it.SubItems.Add(c[3]); it.SubItems.Add(c[4]);
                if (c[5] == "5") it.Tag = CFg; else if (c[5] == "2") it.Tag = CDim; else it.Tag = CWarn;
                lvC.Items.Add(it); n++;
            }
            lvC.EndUpdate();
            lbl.Text = connErr != null ? "Соединения: " + connErr : "Показано соединений: " + n + " из " + conns.Count;
            lbl.ForeColor = connErr != null ? CWarn : CDim;
        };
        txt.TextChanged += delegate { render(); };
        chk.CheckedChanged += delegate { render(); };

        Action load = delegate
        {
            btnRef.Enabled = false; lbl.Text = "Загрузка ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                var adapters = new List<string[]>();
                var list2 = new List<string[]>();
                string err = null, cerr = null;
                try
                {
                    var sc = Scope(pc, @"root\cimv2");
                    WmiEach(sc, "SELECT Index,Description,IPAddress,IPSubnet,DefaultIPGateway,DNSServerSearchOrder,MACAddress,DHCPEnabled FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled=True", delegate(ManagementObject o)
                    {
                        adapters.Add(new string[] { Convert.ToString(o["Description"]), JoinArr(o["IPAddress"], true), JoinArr(o["IPSubnet"], true),
                            JoinArr(o["DefaultIPGateway"], true), JoinArr(o["DNSServerSearchOrder"], true), Convert.ToString(o["MACAddress"]),
                            Convert.ToBoolean(o["DHCPEnabled"] ?? false) ? "да" : "нет", Convert.ToString(o["Index"]) });
                    });
                    var names = new Dictionary<uint, string>();
                    WmiEach(sc, "SELECT ProcessId,Name FROM Win32_Process", delegate(ManagementObject o)
                    {
                        names[Convert.ToUInt32(o["ProcessId"])] = Convert.ToString(o["Name"]);
                    });
                    try
                    {
                        WmiEach(Scope(pc, @"root\StandardCimv2"), "SELECT LocalAddress,LocalPort,RemoteAddress,RemotePort,State,OwningProcess FROM MSFT_NetTCPConnection", delegate(ManagementObject o)
                        {
                            uint pid = Convert.ToUInt32(o["OwningProcess"] ?? 0);
                            string nm; if (!names.TryGetValue(pid, out nm)) nm = pid == 0 ? "System Idle" : "?";
                            int st = Convert.ToInt32(o["State"] ?? 0);
                            string ra = Convert.ToString(o["RemoteAddress"]);
                            string remote = (st == 2 || ra == "0.0.0.0" || ra == "::") ? "—" : ra + ":" + Convert.ToString(o["RemotePort"]);
                            list2.Add(new string[] { nm, pid.ToString(), Convert.ToString(o["LocalAddress"]) + ":" + Convert.ToString(o["LocalPort"]), remote, TcpState(st), st.ToString() });
                        });
                    }
                    catch (Exception ex2) { cerr = "недоступны (нужна Windows 8 / Server 2012 или новее): " + ShortErr(ex2); }
                }
                catch (Exception ex) { err = ShortErr(ex); }
                list2.Sort(delegate(string[] a, string[] b)
                {
                    int r = string.Compare(a[0], b[0], StringComparison.OrdinalIgnoreCase);
                    return r != 0 ? r : string.Compare(a[3], b[3], StringComparison.Ordinal);
                });
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        lvA.BeginUpdate();
                        lvA.Items.Clear();
                        foreach (var a in adapters) { var it = new ListViewItem(a[0]); for (int i = 1; i < a.Length - 1; i++) it.SubItems.Add(a[i]); it.Name = a[a.Length - 1]; lvA.Items.Add(it); }
                        lvA.EndUpdate();
                        conns = list2; connErr = cerr;
                        render();
                        if (err != null) { lbl.Text = err; lbl.ForeColor = CBad; }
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

    // ---------- принтеры ----------
    void ShowPrinters()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Принтеры: " + pc, 900, 670, 760, 520);
        var lblP = new Label { Text = "Принтеры", ForeColor = CDim, AutoSize = true, Location = new Point(16, 12), Font = fSmall };
        var lvP = MakeListView();
        var cardP = WrapList(lvP, new Point(16, 32), new Size(868, 210), AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right);
        lvP.Columns.Add("Принтер", 280); lvP.Columns.Add("Состояние", 110); lvP.Columns.Add("Заданий", 70); lvP.Columns.Add("Порт", 200); lvP.Columns.Add("Драйвер", 200);
        var lblJ = new Label { Text = "Очередь печати", ForeColor = CDim, AutoSize = true, Location = new Point(16, 254), Font = fSmall };
        var lvJ = MakeListView();
        var cardJ = WrapList(lvJ, new Point(16, 274), new Size(868, 232), AnchorAll);
        lvJ.Columns.Add("Документ", 280); lvJ.Columns.Add("Принтер", 220); lvJ.Columns.Add("Владелец", 130); lvJ.Columns.Add("Стр.", 50); lvJ.Columns.Add("Статус", 160);
        var btnJob = MakeButton("Отменить задание", CBad, Color.White);
        btnJob.Location = new Point(16, 518); btnJob.Size = new Size(164, 36); btnJob.Anchor = AnchorBL;
        var btnAll = MakeButton("Очистить очередь принтера", CBad, Color.White);
        btnAll.Location = new Point(188, 518); btnAll.Size = new Size(214, 36); btnAll.Anchor = AnchorBL;
        var btnSpool = MakeButton("Перезапустить спулер", CTool, CFg);
        btnSpool.Location = new Point(410, 518); btnSpool.Size = new Size(184, 36); btnSpool.Anchor = AnchorBL;
        var btnRef = MakeButton("Обновить", CTool, CFg);
        btnRef.Location = new Point(602, 518); btnRef.Size = new Size(112, 36); btnRef.Anchor = AnchorBL;
        var btnAddPr = MakeButton("Подключить принтер...", CGoodBtn, Color.White);
        btnAddPr.Location = new Point(16, 564); btnAddPr.Size = new Size(204, 36); btnAddPr.Anchor = AnchorBL;
        var btnDelPr = MakeButton("Удалить принтер...", CBad, Color.White);
        btnDelPr.Location = new Point(228, 564); btnDelPr.Size = new Size(190, 36); btnDelPr.Anchor = AnchorBL;
        var lbl = MakeStatusLabel(new Point(16, 616), 860);
        var btns = new Button[] { btnJob, btnAll, btnSpool, btnRef, btnAddPr, btnDelPr };
        f.Controls.AddRange(new Control[] { lblP, cardP, lblJ, cardJ, btnJob, btnAll, btnSpool, btnRef, btnAddPr, btnDelPr, lbl });

        string after = null;
        Action load = null;
        load = delegate
        {
            lbl.Text = "Загрузка ..."; lbl.ForeColor = CDim;
            foreach (var b in btns) b.Enabled = false;
            new Thread(delegate()
            {
                var printers = new List<string[]>();
                var jobs = new List<string[]>();
                string err = null;
                try
                {
                    var sc = Scope(pc, @"root\cimv2");
                    WmiEach(sc, "SELECT Name,PrinterStatus,WorkOffline,PortName,DriverName FROM Win32_Printer", delegate(ManagementObject o)
                    {
                        int st = Convert.ToInt32(o["PrinterStatus"] ?? 2);
                        bool off = Convert.ToBoolean(o["WorkOffline"] ?? false);
                        printers.Add(new string[] { Convert.ToString(o["Name"]), PrinterStateText(st, off), Convert.ToString(o["PortName"]), Convert.ToString(o["DriverName"]), (off || st == 7 || st == 6) ? "bad" : (st == 4 ? "busy" : "ok") });
                    });
                    WmiEach(sc, "SELECT Document,Owner,TotalPages,JobStatus,Status,Name FROM Win32_PrintJob", delegate(ManagementObject o)
                    {
                        string full = Convert.ToString(o["Name"]);
                        int ix = full.LastIndexOf(',');
                        string pr = ix > 0 ? full.Substring(0, ix) : full;
                        string js = Convert.ToString(o["JobStatus"]); if (string.IsNullOrEmpty(js)) js = Convert.ToString(o["Status"]);
                        jobs.Add(new string[] { Convert.ToString(o["Document"]), pr, Convert.ToString(o["Owner"]), Convert.ToString(o["TotalPages"]), js, full });
                    });
                }
                catch (Exception ex) { err = ShortErr(ex); }
                printers.Sort(delegate(string[] a, string[] b) { return string.Compare(a[0], b[0], StringComparison.OrdinalIgnoreCase); });
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        lvP.BeginUpdate(); lvJ.BeginUpdate();
                        lvP.Items.Clear(); lvJ.Items.Clear();
                        foreach (var p in printers)
                        {
                            int cnt = 0; foreach (var j in jobs) if (j[1] == p[0]) cnt++;
                            var it = new ListViewItem(p[0]); it.SubItems.Add(p[1]); it.SubItems.Add(cnt.ToString()); it.SubItems.Add(p[2]); it.SubItems.Add(p[3]);
                            it.Tag = p[4] == "bad" ? CBad : (p[4] == "busy" ? (object)CAccent : (cnt > 0 ? (object)CWarn : null));
                            lvP.Items.Add(it);
                        }
                        foreach (var j in jobs)
                        {
                            var it = new ListViewItem(j[0]); it.SubItems.Add(j[1]); it.SubItems.Add(j[2]); it.SubItems.Add(j[3]); it.SubItems.Add(j[4]);
                            it.Name = j[5];
                            if ((j[4] ?? "").ToLowerInvariant().Contains("error") || (j[4] ?? "").ToLowerInvariant().Contains("ошиб")) it.Tag = CBad;
                            lvJ.Items.Add(it);
                        }
                        lvP.EndUpdate(); lvJ.EndUpdate();
                        string tail = "Принтеров: " + printers.Count + ", заданий в очередях: " + jobs.Count;
                        lbl.Text = err != null ? err : (after != null ? after + "   ·   " + tail : tail);
                        lbl.ForeColor = err != null ? CBad : CDim;
                        after = null;
                        foreach (var b in btns) b.Enabled = true;
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        Action<string, string, Func<string>> doIt = delegate(string logKind, string logText, Func<string> work)
        {
            lbl.Text = "Выполняю ..."; lbl.ForeColor = CDim;
            foreach (var b in btns) b.Enabled = false;
            new Thread(delegate()
            {
                string e;
                try { e = work(); } catch (Exception ex) { e = ShortErr(ex); }
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        Log(logKind, pc, logText + (e.Length > 0 ? " ERR " + e : " ok"));
                        if (e.Length > 0) { lbl.Text = e; lbl.ForeColor = CBad; foreach (var b in btns) b.Enabled = true; }
                        else { after = "Готово"; load(); }
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        btnRef.Click += delegate { load(); };
        btnJob.Click += delegate
        {
            if (lvJ.SelectedItems.Count == 0) { lbl.Text = "Выберите задание в очереди"; lbl.ForeColor = CWarn; return; }
            string full = lvJ.SelectedItems[0].Name, doc = lvJ.SelectedItems[0].Text;
            if (MessageBox.Show(f, "Отменить печать «" + doc + "» на " + pc + "?", "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            doIt("print-cancel", doc, delegate
            {
                string e = "задание не найдено (возможно, уже напечатано)";
                WmiEach(Scope(pc, @"root\cimv2"), "SELECT * FROM Win32_PrintJob", delegate(ManagementObject o)
                {
                    if (Convert.ToString(o["Name"]) == full)
                    {
                        uint rc = Convert.ToUInt32(o.InvokeMethod("Delete", null));
                        e = rc == 0 ? "" : (rc == 5 || rc == 2 ? "нет прав" : "код ошибки " + rc);
                        return false;
                    }
                    return true;
                });
                return e;
            });
        };
        btnAll.Click += delegate
        {
            if (lvP.SelectedItems.Count == 0) { lbl.Text = "Выберите принтер в верхнем списке"; lbl.ForeColor = CWarn; return; }
            string pn = lvP.SelectedItems[0].Text;
            if (MessageBox.Show(f, "Удалить ВСЕ задания из очереди принтера «" + pn + "» на " + pc + "?", "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            doIt("print-clear", pn, delegate
            {
                string e = "принтер не найден";
                WmiEach(Scope(pc, @"root\cimv2"), "SELECT * FROM Win32_Printer", delegate(ManagementObject o)
                {
                    if (Convert.ToString(o["Name"]) == pn)
                    {
                        uint rc = Convert.ToUInt32(o.InvokeMethod("CancelAllJobs", null));
                        e = rc == 0 ? "" : (rc == 5 || rc == 2 ? "нет прав" : "код ошибки " + rc);
                        return false;
                    }
                    return true;
                });
                return e;
            });
        };
        btnAddPr.Click += delegate
        {
            string path = Prompt("Подключить сетевой принтер", "Путь к принтеру (\\\\сервер\\принтер):", null, "\\\\", "Подключить");
            if (string.IsNullOrWhiteSpace(path)) return;
            path = path.Trim();
            if (!Regex.IsMatch(path, "^\\\\\\\\[\\w.\\-]+\\\\[^\"&|<>^%\\\\/:*?]+$")) { lbl.Text = "Нужен путь вида \\\\сервер\\принтер"; lbl.ForeColor = CBad; return; }
            if (MessageBox.Show(f, "Подключить " + path + " на " + pc + " для всех пользователей?\nПринтер появится после перезапуска спулера или нового входа пользователя.", "Подтверждение",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            doIt("printer-add", path, delegate { return RemoteCmd(pc, "rundll32.exe printui.dll,PrintUIEntry /ga /n\"" + path + "\""); });
        };
        btnDelPr.Click += delegate
        {
            if (lvP.SelectedItems.Count == 0) { lbl.Text = "Выберите принтер в верхнем списке"; lbl.ForeColor = CWarn; return; }
            string pn = lvP.SelectedItems[0].Text;
            if (MessageBox.Show(f, "Удалить принтер «" + pn + "» с " + pc + "?", "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            doIt("printer-remove", pn, delegate
            {
                string e = "принтер не найден";
                WmiEach(Scope(pc, @"root\cimv2"), "SELECT * FROM Win32_Printer", delegate(ManagementObject o)
                {
                    if (Convert.ToString(o["Name"]) == pn)
                    {
                        try { o.Delete(); e = ""; } catch (Exception ex) { e = ShortErr(ex); }
                        return false;
                    }
                    return true;
                });
                if (pn.StartsWith("\\\\") && pn.IndexOf('"') < 0)
                {
                    string r2 = RemoteCmd(pc, "rundll32.exe printui.dll,PrintUIEntry /gd /n\"" + pn + "\"");
                    if (e.Length > 0) e = r2;
                }
                return e;
            });
        };
        btnSpool.Click += delegate
        {
            if (MessageBox.Show(f, "Перезапустить службу печати (Spooler) на " + pc + "?\nВсе текущие задания печати будут сброшены.", "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            doIt("spooler-restart", "Spooler", delegate
            {
                string e = "служба Spooler не найдена";
                WmiEach(Scope(pc, @"root\cimv2"), "SELECT * FROM Win32_Service WHERE Name='Spooler'", delegate(ManagementObject o)
                {
                    uint rc = Convert.ToUInt32(o.InvokeMethod("StopService", null));
                    if (rc != 0 && rc != 5 && rc != 6) { e = SvcErr(rc); return false; }
                    for (int i = 0; i < 40; i++) { o.Get(); if (Convert.ToString(o["State"]) == "Stopped") break; Thread.Sleep(500); }
                    e = SvcErr(Convert.ToUInt32(o.InvokeMethod("StartService", null)));
                    return false;
                });
                return e;
            });
        };
        f.Shown += delegate { load(); };
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- диспетчер сеансов ----------
    void ShowSessions()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Сеансы: " + pc, 800, 490, 660, 340);
        var lv = MakeListView();
        var lvCard = WrapList(lv, new Point(16, 16), new Size(768, 366), AnchorAll);
        lv.Columns.Add("ID", 60); lv.Columns.Add("Пользователь", 230); lv.Columns.Add("Состояние", 120); lv.Columns.Add("Простой", 120); lv.Columns.Add("Имя сеанса", 200);
        var btnMsg = MakeButton("Сообщение...", CTool, CFg);
        btnMsg.Location = new Point(16, 396); btnMsg.Size = new Size(140, 36); btnMsg.Anchor = AnchorBL;
        var btnDisc = MakeButton("Отключить", CTool, CFg);
        btnDisc.Location = new Point(164, 396); btnDisc.Size = new Size(120, 36); btnDisc.Anchor = AnchorBL;
        var btnOff = MakeButton("Завершить сеанс...", CBad, Color.White);
        btnOff.Location = new Point(292, 396); btnOff.Size = new Size(174, 36); btnOff.Anchor = AnchorBL;
        var btnRef = MakeButton("Обновить", CTool, CFg);
        btnRef.Location = new Point(474, 396); btnRef.Size = new Size(112, 36); btnRef.Anchor = AnchorBL;
        var lbl = MakeStatusLabel(new Point(16, 448), 760);
        var btns = new Button[] { btnMsg, btnDisc, btnOff, btnRef };
        f.Controls.AddRange(new Control[] { lvCard, btnMsg, btnDisc, btnOff, btnRef, lbl });

        string after = null;
        Action load = null;
        load = delegate
        {
            lbl.Text = "Загрузка ..."; lbl.ForeColor = CDim;
            foreach (var b in btns) b.Enabled = false;
            new Thread(delegate()
            {
                string o;
                int qCode = RunEx("query.exe", "session /server:" + pc, out o, 25000);
                var found = qCode >= 0 ? Parse(o) : new List<Sess>();
                var idle = new Dictionary<string, string>();
                if (found.Count > 0)
                {
                    try
                    {
                        string uOut;
                        if (RunEx("query.exe", "user /server:" + pc, out uOut, 20000) >= 0)
                            idle = ParseIdle(uOut);
                    }
                    catch { }
                }
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        lv.BeginUpdate();
                        lv.Items.Clear();
                        foreach (var x in found)
                        {
                            string iv; idle.TryGetValue(x.Id, out iv);
                            var it = new ListViewItem(x.Id); it.SubItems.Add(x.User); it.SubItems.Add(x.State); it.SubItems.Add(iv ?? ""); it.SubItems.Add(x.Name);
                            string st = x.State.ToLowerInvariant();
                            it.Tag = (st.StartsWith("act") || st.StartsWith("акт")) ? (object)CGood : CDim;
                            lv.Items.Add(it);
                        }
                        lv.EndUpdate();
                        if (found.Count == 0)
                        {
                            lbl.Text = FormatQueryError(o, qCode);
                            lbl.ForeColor = CBad;
                        }
                        else
                        {
                            string tail = "Сеансов: " + found.Count;
                            lbl.Text = after != null ? after + "   ·   " + tail : tail; lbl.ForeColor = CDim;
                        }
                        after = null;
                        foreach (var b in btns) b.Enabled = true;
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        Action<string, string, string, string> run = delegate(string logKind, string exe, string args, string okText)
        {
            lbl.Text = "Выполняю ..."; lbl.ForeColor = CDim;
            foreach (var b in btns) b.Enabled = false;
            new Thread(delegate()
            {
                string o = Run(exe, args).Trim();
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        Log(logKind, pc, args + (o.Length > 0 ? " ERR " + o : ""));
                        if (o.Length > 0) { lbl.Text = o.Replace("\r", " ").Replace("\n", " "); lbl.ForeColor = CBad; foreach (var b in btns) b.Enabled = true; }
                        else { after = okText; load(); }
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        btnRef.Click += delegate { load(); };
        btnMsg.Click += delegate
        {
            if (lv.SelectedItems.Count == 0) return;
            string id = lv.SelectedItems[0].Text;
            string text = Prompt("Сообщение пользователю", "Текст сообщения для сеанса " + id + " на " + pc + ":", null, "", "Отправить");
            if (string.IsNullOrWhiteSpace(text)) return;
            text = SafeQuoteArg(text);
            if (text.Length == 0) return;
            run("msg", "msg.exe", id + " /server:" + pc + " /time:0 \"" + text + "\"", "Сообщение отправлено");
        };
        btnDisc.Click += delegate
        {
            if (lv.SelectedItems.Count == 0) return;
            string id = lv.SelectedItems[0].Text, user = lv.SelectedItems[0].SubItems[1].Text;
            if (MessageBox.Show(f, "Отключить сеанс " + id + " (" + user + ") на " + pc + "?\nПрограммы пользователя продолжат работать, он сможет переподключиться.", "Подтверждение",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            run("session-disconnect", "tsdiscon.exe", id + " /server:" + pc, "Сеанс отключён");
        };
        btnOff.Click += delegate
        {
            if (lv.SelectedItems.Count == 0) return;
            string id = lv.SelectedItems[0].Text, user = lv.SelectedItems[0].SubItems[1].Text;
            if (MessageBox.Show(f, "Завершить сеанс " + id + " (" + user + ") на " + pc + "?\nНесохранённые данные пользователя будут потеряны.", "Подтверждение",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            run("logoff", "logoff.exe", id + " /server:" + pc, "Сеанс завершён");
        };
        f.Shown += delegate { load(); };
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- локальные администраторы (прямой запуск net.exe без cmd.exe /c) ----------
    List<string[]> ListAdmins(string pc, out string group, out string err)
    {
        group = null; err = null;
        var res = new List<string[]>();
        try
        {
            var sc = Scope(pc, @"root\cimv2");
            string rel = null, machine = null;
            string foundGroup = null;
            WmiEach(sc, "SELECT Name,Domain FROM Win32_Group WHERE SID='S-1-5-32-544'", delegate(ManagementObject g)
            {
                foundGroup = Convert.ToString(g["Name"]);
                machine = Convert.ToString(g["Domain"]);
                rel = g.Path.RelativePath;
                return false;
            });
            group = foundGroup;
            if (rel == null) { err = "группа администраторов не найдена"; return res; }
            WmiEach(sc, "ASSOCIATORS OF {" + rel + "} WHERE AssocClass=Win32_GroupUser Role=GroupComponent", delegate(ManagementObject m)
            {
                string cls = m.ClassPath.ClassName, nm = Convert.ToString(m["Name"]), dom = Convert.ToString(m["Domain"]), sid = Convert.ToString(m["SID"]);
                bool local = false;
                string full = dom.Length > 0 ? dom + "\\" + nm : nm;
                string type;
                if (cls == "Win32_Group") type = "Группа";
                else if (cls == "Win32_SystemAccount") type = "Системная";
                else
                {
                    local = machine != null && string.Equals(dom, machine, StringComparison.OrdinalIgnoreCase);
                    type = local ? "Локальный пользователь" : "Доменный пользователь";
                }
                bool warn = local && !sid.EndsWith("-500");
                res.Add(new string[] { full, type, full, warn ? "1" : "0" });
            });
        }
        catch (Exception ex) { err = ShortErr(ex); }
        res.Sort(delegate(string[] a, string[] b) { return string.Compare(a[0], b[0], StringComparison.OrdinalIgnoreCase); });
        return res;
    }

    void ShowAdmins()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Локальные администраторы: " + pc, 680, 510, 560, 360);
        var lblI = new Label { Text = "Загрузка ...", ForeColor = CDim, AutoSize = true, Location = new Point(16, 12), Font = fSmall };
        var lv = MakeListView(false);
        var lvCard = WrapList(lv, new Point(16, 36), new Size(648, 356), AnchorAll);
        lv.Columns.Add("Учётная запись", 350); lv.Columns.Add("Тип", 210);
        var btnAdd = MakeButton("Добавить...", CGoodBtn, Color.White);
        btnAdd.Location = new Point(16, 404); btnAdd.Size = new Size(132, 36); btnAdd.Anchor = AnchorBL;
        var btnDel = MakeButton("Убрать...", CBad, Color.White);
        btnDel.Location = new Point(156, 404); btnDel.Size = new Size(122, 36); btnDel.Anchor = AnchorBL;
        var btnRef = MakeButton("Обновить", CTool, CFg);
        btnRef.Location = new Point(286, 404); btnRef.Size = new Size(112, 36); btnRef.Anchor = AnchorBL;
        var lbl = MakeStatusLabel(new Point(16, 456), 640);
        var btns = new Button[] { btnAdd, btnDel, btnRef };
        f.Controls.AddRange(new Control[] { lblI, lvCard, btnAdd, btnDel, btnRef, lbl });

        string group = null;
        List<string[]> cur = new List<string[]>();
        Action<List<string[]>, string, string, string> show = delegate(List<string[]> rows, string grp, string err, string msg)
        {
            cur = rows; if (grp != null) group = grp;
            lv.BeginUpdate();
            lv.Items.Clear();
            foreach (var r in rows)
            {
                var it = new ListViewItem(r[0]); it.SubItems.Add(r[1]);
                if (r[3] == "1") it.Tag = CWarn;
                lv.Items.Add(it);
            }
            lv.EndUpdate();
            lblI.Text = group != null ? "Группа: «" + group + "».  Жёлтым выделены нестандартные локальные учётные записи." : "";
            if (err != null) { lbl.Text = err; lbl.ForeColor = CBad; }
            else { lbl.Text = (msg != null ? msg + "   ·   " : "") + "Участников: " + rows.Count; lbl.ForeColor = msg != null && msg.StartsWith("Не") ? CWarn : CDim; }
            foreach (var b in btns) b.Enabled = true;
        };
        Action<string> load = delegate(string msg)
        {
            lbl.Text = "Загрузка ..."; lbl.ForeColor = CDim;
            foreach (var b in btns) b.Enabled = false;
            new Thread(delegate()
            {
                string g, e;
                var rows = ListAdmins(pc, out g, out e);
                try { f.BeginInvoke(new Action(delegate { show(rows, g, e, msg); })); } catch { }
            }) { IsBackground = true }.Start();
        };
        Action<bool, string> change = delegate(bool add, string acct)
        {
            if (group == null) return;
            if (acct.IndexOf('"') >= 0 || group.IndexOf('"') >= 0) { lbl.Text = "Недопустимые символы в имени"; lbl.ForeColor = CBad; return; }
            lbl.Text = "Выполняю ..."; lbl.ForeColor = CDim;
            foreach (var b in btns) b.Enabled = false;
            string grp = group;
            new Thread(delegate()
            {
                // Запускаем net.exe напрямую (без cmd.exe /c — нет интерпретации спецсимволов шелла)
                string rc = RemoteCmd(pc, "net.exe localgroup \"" + grp + "\" \"" + acct + "\" " + (add ? "/add" : "/delete"));
                Thread.Sleep(2500);
                string g, e;
                var rows = ListAdmins(pc, out g, out e);
                bool present = false;
                foreach (var r in rows)
                    if (string.Equals(r[0], acct, StringComparison.OrdinalIgnoreCase) || r[0].EndsWith("\\" + acct, StringComparison.OrdinalIgnoreCase)) present = true;
                bool ok = rc.Length == 0 && (present == add);
                string msg = ok ? (add ? "Добавлено: " : "Убрано: ") + acct
                                : "Не удалось " + (add ? "добавить " : "убрать ") + acct + (rc.Length > 0 ? " (" + rc + ")" : " — проверьте имя и права");
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        Log(add ? "admin-add" : "admin-remove", pc, acct + (ok ? " ok" : " ERR"));
                        show(rows, g, e, msg);
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        btnRef.Click += delegate { load(null); };
        btnAdd.Click += delegate
        {
            string acct = Prompt("Добавить в администраторы", "Учётная запись (ДОМЕН\\пользователь или пользователь):", null, "", "Добавить");
            if (string.IsNullOrWhiteSpace(acct)) return;
            acct = acct.Trim();
            if (!Regex.IsMatch(acct, "^[^\"&|<>^%\\r\\n]+$")) { lbl.Text = "Недопустимые символы в имени"; lbl.ForeColor = CBad; return; }
            if (MessageBox.Show(f, "Добавить «" + acct + "» в локальные администраторы на " + pc + "?", "Подтверждение",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            change(true, acct);
        };
        btnDel.Click += delegate
        {
            if (lv.SelectedItems.Count == 0) { lbl.Text = "Выберите учётную запись"; lbl.ForeColor = CWarn; return; }
            string acct = cur[lv.SelectedItems[0].Index][2];
            if (MessageBox.Show(f, "Убрать «" + acct + "» из локальных администраторов на " + pc + "?", "Подтверждение",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            change(false, acct);
        };
        f.Shown += delegate { load(null); };
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- ошибки из журналов событий ----------
    static List<string[]> RecentEvents(string pc, int perLog, out string err)
    {
        var res = new List<string[]>();
        err = "";
        bool local = IsLocalPc(pc);
        foreach (var logName in new string[] { "System", "Application" })
        {
            try
            {
                using (var log = new EventLog(logName, local ? "." : pc))
                {
                    int n = log.Entries.Count, found = 0;
                    for (int i = n - 1; i >= 0 && found < perLog && n - i <= 5000; i--)
                    {
                        EventLogEntry e;
                        try { e = log.Entries[i]; } catch { continue; }
                        if (e.EntryType != EventLogEntryType.Error && e.EntryType != EventLogEntryType.Warning) continue;
                        string msg;
                        try { msg = e.Message ?? ""; } catch { msg = ""; }
                        res.Add(new string[] {
                            e.TimeGenerated.ToString("yyyy-MM-dd HH:mm:ss"),
                            e.EntryType == EventLogEntryType.Error ? "Ошибка" : "Предупреждение",
                            logName, e.Source, msg, e.TimeGenerated.Ticks.ToString() });
                        found++;
                    }
                }
            }
            catch
            {
                try
                {
                    string since = ManagementDateTimeConverter.ToDmtfDateTime(DateTime.Now.AddDays(-3));
                    var part = new List<string[]>();
                    WmiEach(Scope(pc, @"root\cimv2"),
                        "SELECT TimeGenerated,SourceName,Message,EventType FROM Win32_NTLogEvent WHERE Logfile='" + logName +
                        "' AND (EventType=1 OR EventType=2) AND TimeGenerated >= '" + since + "'", delegate(ManagementObject o)
                    {
                        DateTime t = ManagementDateTimeConverter.ToDateTime(Convert.ToString(o["TimeGenerated"]));
                        part.Add(new string[] { t.ToString("yyyy-MM-dd HH:mm:ss"),
                            Convert.ToInt32(o["EventType"]) == 1 ? "Ошибка" : "Предупреждение",
                            logName, Convert.ToString(o["SourceName"]), Convert.ToString(o["Message"]) ?? "", t.Ticks.ToString() });
                    });
                    part.Sort(delegate(string[] a, string[] b) { return long.Parse(b[5]).CompareTo(long.Parse(a[5])); });
                    if (part.Count > perLog) part.RemoveRange(perLog, part.Count - perLog);
                    res.AddRange(part);
                }
                catch (Exception ex2) { err += (err.Length > 0 ? "; " : "") + logName + ": " + ShortErr(ex2); }
            }
        }
        res.Sort(delegate(string[] a, string[] b) { return long.Parse(b[5]).CompareTo(long.Parse(a[5])); });
        return res;
    }

    void ShowEvents()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Ошибки журнала событий: " + pc, 840, 570, 640, 440);
        var lv = MakeListView();
        var lvCard = WrapList(lv, new Point(16, 16), new Size(808, 336), AnchorAll);
        lv.Columns.Add("Время", 170); lv.Columns.Add("Тип", 140); lv.Columns.Add("Журнал", 100); lv.Columns.Add("Источник", 380);
        var detCard = new CardPanel { Location = new Point(16, 362), Size = new Size(808, 124), Padding = new Padding(8), Anchor = AnchorBL | AnchorStyles.Right };
        var detail = new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
            BackColor = CPanel, ForeColor = CFg, BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 9.5f)
        };
        detCard.Controls.Add(detail);
        var btnRef = MakeButton("Обновить", CTool, CFg);
        btnRef.Location = new Point(16, 498); btnRef.Size = new Size(112, 36); btnRef.Anchor = AnchorBL;
        var lbl = MakeStatusLabel(new Point(140, 504), 670);
        f.Controls.AddRange(new Control[] { lvCard, detCard, btnRef, lbl });
        lv.SelectedIndexChanged += delegate { detail.Text = lv.SelectedItems.Count > 0 ? lv.SelectedItems[0].Name : ""; };

        Action load = delegate
        {
            lbl.Text = "Читаю журналы (на большом журнале это может занять до минуты) ..."; lbl.ForeColor = CDim;
            btnRef.Enabled = false;
            new Thread(delegate()
            {
                string err;
                var rows = new List<string[]>();
                try { rows = RecentEvents(pc, 60, out err); } catch (Exception ex) { err = ShortErr(ex); }
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        lv.BeginUpdate();
                        lv.Items.Clear();
                        foreach (var r in rows)
                        {
                            var it = new ListViewItem(r[0]);
                            it.SubItems.Add(r[1]); it.SubItems.Add(r[2]); it.SubItems.Add(r[3]);
                            it.Tag = r[1] == "Ошибка" ? CBad : CWarn;
                            it.Name = r[4];
                            lv.Items.Add(it);
                        }
                        lv.EndUpdate();
                        lbl.Text = err.Length > 0 ? err : "Показаны последние ошибки и предупреждения: " + rows.Count;
                        lbl.ForeColor = err.Length > 0 ? CBad : CDim;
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

    // ---------- последние входы пользователей ----------
    void ShowLastLogons()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Последние входы: " + pc, 680, 440, 520, 320);
        var lv = MakeListView();
        var lvCard = WrapList(lv, new Point(16, 16), new Size(648, 344), AnchorAll);
        lv.Columns.Add("Пользователь", 200); lv.Columns.Add("Профиль использовался", 180); lv.Columns.Add("Давность", 130); lv.Columns.Add("Сейчас", 100);
        var btnRef = MakeButton("Обновить", CTool, CFg);
        btnRef.Location = new Point(16, 372); btnRef.Size = new Size(112, 36); btnRef.Anchor = AnchorBL;
        var lbl = MakeStatusLabel(new Point(140, 378), 520);
        f.Controls.AddRange(new Control[] { lvCard, btnRef, lbl });

        Action load = delegate
        {
            lbl.Text = "Загрузка ..."; lbl.ForeColor = CDim;
            btnRef.Enabled = false;
            new Thread(delegate()
            {
                var rows = new List<object[]>();
                string err = null;
                try
                {
                    WmiEach(Scope(pc, @"root\cimv2"), "SELECT LocalPath,LastUseTime,Special,Loaded FROM Win32_UserProfile", delegate(ManagementObject o)
                    {
                        if (Convert.ToBoolean(o["Special"])) return;
                        string path = Convert.ToString(o["LocalPath"]) ?? "";
                        string name = path.Substring(path.LastIndexOf('\\') + 1);
                        DateTime? dt = null;
                        try { string lu = Convert.ToString(o["LastUseTime"]); if (!string.IsNullOrEmpty(lu)) dt = ManagementDateTimeConverter.ToDateTime(lu); } catch { }
                        rows.Add(new object[] { name, dt, Convert.ToBoolean(o["Loaded"]) });
                    });
                }
                catch (Exception ex) { err = ShortErr(ex); }
                rows.Sort(delegate(object[] a, object[] b)
                {
                    long ta = a[1] != null ? ((DateTime)a[1]).Ticks : 0, tb = b[1] != null ? ((DateTime)b[1]).Ticks : 0;
                    return tb.CompareTo(ta);
                });
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        lv.BeginUpdate();
                        lv.Items.Clear();
                        foreach (var r in rows)
                        {
                            var it = new ListViewItem((string)r[0]);
                            var d = r[1] as DateTime?;
                            it.SubItems.Add(d.HasValue ? d.Value.ToString("yyyy-MM-dd HH:mm") : "неизвестно");
                            it.SubItems.Add(d.HasValue ? Ago(d.Value) : "");
                            it.SubItems.Add((bool)r[2] ? "в системе" : "");
                            if ((bool)r[2]) it.Tag = CGood;
                            lv.Items.Add(it);
                        }
                        lv.EndUpdate();
                        lbl.Text = err != null ? err : "Профилей: " + rows.Count + ". Время — когда профиль последний раз использовался";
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

    // ---------- общие папки и открытые файлы (закрытие файла в фоне) ----------
    void ShowShares()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Общие папки и открытые файлы: " + pc, 880, 640, 720, 480);
        var lblS = new Label { Text = "Общие ресурсы", ForeColor = CDim, AutoSize = true, Location = new Point(16, 12), Font = fSmall };
        var lvS = MakeListView();
        var cardS = WrapList(lvS, new Point(16, 32), new Size(848, 190), AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right);
        lvS.Columns.Add("Имя", 150); lvS.Columns.Add("Путь", 300); lvS.Columns.Add("Описание", 230); lvS.Columns.Add("Тип", 140);
        var lblF = new Label { Text = "Открытые по сети файлы", ForeColor = CDim, AutoSize = true, Location = new Point(16, 234), Font = fSmall };
        var lvF = MakeListView();
        var cardF = WrapList(lvF, new Point(16, 254), new Size(848, 290), AnchorAll);
        lvF.Columns.Add("ID", 70); lvF.Columns.Add("Пользователь", 200); lvF.Columns.Add("Тип", 90); lvF.Columns.Add("Файл", 480);
        var btnClose = MakeButton("Закрыть файл...", CBad, Color.White);
        btnClose.Location = new Point(16, 556); btnClose.Size = new Size(164, 36); btnClose.Anchor = AnchorBL;
        var btnRef = MakeButton("Обновить", CTool, CFg);
        btnRef.Location = new Point(188, 556); btnRef.Size = new Size(112, 36); btnRef.Anchor = AnchorBL;
        var lbl = MakeStatusLabel(new Point(16, 604), 848);
        f.Controls.AddRange(new Control[] { lblS, cardS, lblF, cardF, btnClose, btnRef, lbl });

        Action load = null;
        load = delegate
        {
            btnRef.Enabled = false; btnClose.Enabled = false; lbl.Text = "Загрузка ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                var shares = new List<string[]>(); var files = new List<string[]>();
                string e = null, fileMsg = null; int conns = -1;
                try
                {
                    var sc = Scope(pc, @"root\cimv2");
                    WmiEach(sc, "SELECT Name,Path,Description,Type FROM Win32_Share", delegate(ManagementObject o)
                    {
                        uint t = Convert.ToUInt32(o["Type"] ?? 0);
                        bool adm = (t & 0x80000000u) != 0;
                        string kind;
                        switch (t & 0x0FFFFFFFu) { case 0: kind = "Папка"; break; case 1: kind = "Очередь печати"; break; case 2: kind = "Устройство"; break; default: kind = "IPC"; break; }
                        shares.Add(new string[] { Convert.ToString(o["Name"]), Convert.ToString(o["Path"]), Convert.ToString(o["Description"]), kind + (adm ? " (админ.)" : ""), adm ? "1" : "0" });
                    });
                    try { conns = 0; WmiEach(sc, "SELECT ComputerName FROM Win32_ServerConnection", delegate(ManagementObject o) { conns++; }); } catch { conns = -1; }
                }
                catch (Exception ex) { e = ShortErr(ex); }
                if (e == null)
                {
                    string outp;
                    int code = RunEx("openfiles.exe", "/query" + (IsLocalPc(pc) ? "" : " /s " + pc) + " /fo csv /nh /v", out outp, 30000);
                    var rows = ParseCsv(outp);
                    foreach (var r in rows) if (r.Length >= 7) files.Add(new string[] { r[1], r[2], r[3], r[6] });
                    if (files.Count == 0) fileMsg = outp.Trim().Replace("\r", " ").Replace("\n", " ");
                    if (code != 0 && files.Count == 0 && fileMsg.Length == 0) fileMsg = "openfiles вернул код " + code;
                }
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        lvS.BeginUpdate(); lvF.BeginUpdate();
                        lvS.Items.Clear(); lvF.Items.Clear();
                        foreach (var s in shares) { var it = new ListViewItem(s[0]); it.SubItems.Add(s[1]); it.SubItems.Add(s[2]); it.SubItems.Add(s[3]); if (s[4] == "1") it.Tag = CDim; lvS.Items.Add(it); }
                        foreach (var r in files) { var it = new ListViewItem(r[0]); it.SubItems.Add(r[1]); it.SubItems.Add(r[2]); it.SubItems.Add(r[3]); lvF.Items.Add(it); }
                        lvS.EndUpdate(); lvF.EndUpdate();
                        if (e != null) { lbl.Text = e; lbl.ForeColor = CBad; }
                        else
                        {
                            lbl.Text = "Ресурсов: " + shares.Count + (conns >= 0 ? "   ·   подключений клиентов: " + conns : "") + "   ·   открытых файлов: " + files.Count +
                                (files.Count == 0 && fileMsg != null && fileMsg.Length > 0 ? "   (" + fileMsg + ")" : "");
                            lbl.ForeColor = CDim;
                        }
                        btnRef.Enabled = true; btnClose.Enabled = true;
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        btnRef.Click += delegate { load(); };
        btnClose.Click += delegate
        {
            if (lvF.SelectedItems.Count == 0) { lbl.Text = "Выберите файл в нижнем списке"; lbl.ForeColor = CWarn; return; }
            string id = lvF.SelectedItems[0].Text, file = lvF.SelectedItems[0].SubItems[3].Text, user = lvF.SelectedItems[0].SubItems[1].Text;
            if (MessageBox.Show(f, "Принудительно закрыть файл\n" + file + "\nу пользователя " + user + " на " + pc + "?\nНесохранённые изменения пользователя могут пропасть.", "Подтверждение",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            btnClose.Enabled = false; btnRef.Enabled = false; lbl.Text = "Закрываю файл ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                string outp;
                int code = RunEx("openfiles.exe", "/disconnect" + (IsLocalPc(pc) ? "" : " /s " + pc) + " /id " + id, out outp, 20000);
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        Log("close-open-file", pc, file + " (" + user + ")" + (code == 0 ? " ok" : " ERR " + outp.Trim()));
                        if (code != 0) { lbl.Text = outp.Trim().Replace("\r", " ").Replace("\n", " "); lbl.ForeColor = CBad; btnClose.Enabled = true; btnRef.Enabled = true; }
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

    // ---------- запланированные задачи ----------
    void ShowTasks()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Запланированные задачи: " + pc, 1000, 610, 780, 420);
        var lblS = new Label { Text = "Поиск по имени / команде", ForeColor = CDim, AutoSize = true, Location = new Point(16, 12), Font = fSmall };
        var txt = MakeSearch(new Point(16, 32), 560);
        txt.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        var chk = MakeCheck("Скрыть задачи Microsoft", true);
        chk.Location = new Point(596, 36); chk.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        var lv = MakeListView();
        var lvCard = WrapList(lv, new Point(16, 70), new Size(968, 464), AnchorAll);
        lv.Columns.Add("Задача", 330); lv.Columns.Add("Состояние", 110); lv.Columns.Add("След. запуск", 140); lv.Columns.Add("Посл. запуск", 140); lv.Columns.Add("Код", 70); lv.Columns.Add("Команда", 200);
        var btnRun = MakeButton("Запустить сейчас", CTool, CFg);
        btnRun.Location = new Point(16, 546); btnRun.Size = new Size(164, 36); btnRun.Anchor = AnchorBL;
        var btnOn = MakeButton("Включить", CGoodBtn, Color.White);
        btnOn.Location = new Point(188, 546); btnOn.Size = new Size(112, 36); btnOn.Anchor = AnchorBL;
        var btnOff = MakeButton("Отключить", CBad, Color.White);
        btnOff.Location = new Point(308, 546); btnOff.Size = new Size(122, 36); btnOff.Anchor = AnchorBL;
        var btnRef = MakeButton("Обновить", CTool, CFg);
        btnRef.Location = new Point(438, 546); btnRef.Size = new Size(112, 36); btnRef.Anchor = AnchorBL;
        var lbl = MakeStatusLabel(new Point(562, 552), 422);
        var btns = new Button[] { btnRun, btnOn, btnOff, btnRef };
        f.Controls.AddRange(new Control[] { lblS, txt, chk, lvCard, btnRun, btnOn, btnOff, btnRef, lbl });

        var all = new List<string[]>();
        string err = null, after = null;
        Action render = delegate
        {
            string q = txt.Text.Trim();
            lv.BeginUpdate(); lv.Items.Clear();
            int n = 0;
            foreach (var r in all)
            {
                if (chk.Checked && r[0].StartsWith("\\Microsoft\\", StringComparison.OrdinalIgnoreCase)) continue;
                if (q.Length > 0 && (r[0] + " " + r[5]).IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var it = new ListViewItem(r[0]); it.SubItems.Add(r[6] == "1" ? "Отключена" : r[1]); it.SubItems.Add(r[2]); it.SubItems.Add(r[3]); it.SubItems.Add(r[4]); it.SubItems.Add(r[5]);
                if (r[6] == "1") it.Tag = CDim;
                else if (r[7] == "1") it.Tag = CGood;
                else if (r[4] != "0" && r[4] != "" && r[4] != "267008" && r[4] != "267009" && r[4] != "267010" && r[4] != "267011" && r[4] != "267014") it.Tag = CWarn;
                lv.Items.Add(it); n++;
            }
            lv.EndUpdate();
            lbl.Text = err != null ? err : (after != null ? after + "   ·   " : "") + "Показано задач: " + n + " из " + all.Count;
            lbl.ForeColor = err != null ? CBad : CDim;
            after = null;
        };
        txt.TextChanged += delegate { render(); };
        chk.CheckedChanged += delegate { render(); };
        Action load = delegate
        {
            foreach (var b in btns) b.Enabled = false; lbl.Text = "Загрузка (может занять до минуты) ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                var rows = new List<string[]>(); string e = null;
                string outp; var seen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                int code = RunEx("schtasks.exe", "/query" + (IsLocalPc(pc) ? "" : " /s " + pc) + " /fo csv /v /nh", out outp, 90000);
                foreach (var r in ParseCsv(outp))
                {
                    if (r.Length < 12 || !r[1].StartsWith("\\")) continue;
                    if (seen.ContainsKey(r[1])) continue; seen[r[1]] = true;
                    string st = r[3].ToLowerInvariant(), en = r[11].ToLowerInvariant();
                    bool dis = en.Contains("disabl") || en.Contains("отключ") || st.Contains("disabl") || st.Contains("отключ");
                    bool run = st.Contains("running") || st.Contains("выполня");
                    rows.Add(new string[] { r[1], r[3], r[2], r[5], r[6], r[8], dis ? "1" : "0", run ? "1" : "0" });
                }
                if (rows.Count == 0) e = outp.Trim().Replace("\r", " ").Replace("\n", " ");
                if (rows.Count == 0 && string.IsNullOrEmpty(e)) e = "schtasks вернул код " + code;
                rows.Sort(delegate(string[] a, string[] b) { return string.Compare(a[0], b[0], StringComparison.OrdinalIgnoreCase); });
                try
                {
                    f.BeginInvoke(new Action(delegate { all = rows; err = e; render(); foreach (var b in btns) b.Enabled = true; }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        Action<string, string, string> act = delegate(string kind, string flags, string okText)
        {
            if (lv.SelectedItems.Count == 0) { lbl.Text = "Выберите задачу"; lbl.ForeColor = CWarn; return; }
            string name = lv.SelectedItems[0].Text;
            if (name.IndexOf('"') >= 0) { lbl.Text = "Недопустимые символы в имени задачи"; lbl.ForeColor = CBad; return; }
            if (kind != "run-now" && kind != "enable" && MessageBox.Show(f, "Отключить задачу " + name + " на " + pc + "?", "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            if (kind == "run-now" && MessageBox.Show(f, "Запустить задачу " + name + " на " + pc + " прямо сейчас?", "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            foreach (var b in btns) b.Enabled = false; lbl.Text = "Выполняю ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                string outp;
                int code = RunEx("schtasks.exe", flags + (IsLocalPc(pc) ? "" : " /s " + pc) + " /tn \"" + name + "\"", out outp, 30000);
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        Log("task-" + kind, pc, name + (code == 0 ? " ok" : " ERR " + outp.Trim()));
                        if (code != 0) { lbl.Text = outp.Trim().Replace("\r", " ").Replace("\n", " "); lbl.ForeColor = CBad; foreach (var b in btns) b.Enabled = true; }
                        else { after = okText; load(); }
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        btnRef.Click += delegate { load(); };
        btnRun.Click += delegate { act("run-now", "/run", "Задача запущена"); };
        btnOn.Click += delegate { act("enable", "/change /enable", "Задача включена"); };
        btnOff.Click += delegate { act("disable", "/change /disable", "Задача отключена"); };
        f.Shown += delegate { load(); };
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- RDP-входы на ПК ----------
    void ShowRdpLogins()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("RDP-входы: " + pc, 820, 560, 660, 380);
        var lblS = new Label { Text = "Поиск (пользователь, адрес)", ForeColor = CDim, AutoSize = true, Location = new Point(16, 12), Font = fSmall };
        var txt = MakeSearch(new Point(16, 32), 788);
        var lv = MakeListView();
        var lvCard = WrapList(lv, new Point(16, 70), new Size(788, 424), AnchorAll);
        lv.Columns.Add("Время", 150); lv.Columns.Add("Событие", 140); lv.Columns.Add("Пользователь", 230); lv.Columns.Add("Адрес источника", 170); lv.Columns.Add("Сеанс", 70);
        var btnRef = MakeButton("Обновить", CTool, CFg);
        btnRef.Location = new Point(16, 506); btnRef.Size = new Size(112, 36); btnRef.Anchor = AnchorBL;
        var lbl = MakeStatusLabel(new Point(140, 512), 660);
        f.Controls.AddRange(new Control[] { lblS, txt, lvCard, btnRef, lbl });

        var all = new List<string[]>();
        string err = null;
        Action render = delegate
        {
            string q = txt.Text.Trim();
            lv.BeginUpdate(); lv.Items.Clear();
            foreach (var r in all)
            {
                if (q.Length > 0 && (r[2] + " " + r[3]).IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var it = new ListViewItem(r[0]); it.SubItems.Add(r[1]); it.SubItems.Add(r[2]); it.SubItems.Add(r[3]); it.SubItems.Add(r[4]);
                it.Tag = r[5] == "21" ? CGood : (r[5] == "23" ? CDim : (r[5] == "24" ? CWarn : (object)CAccent));
                lv.Items.Add(it);
            }
            lv.EndUpdate();
            lbl.Text = err != null ? err : "Событий: " + lv.Items.Count + " из " + all.Count + " (последние 400)";
            lbl.ForeColor = err != null ? CBad : CDim;
        };
        txt.TextChanged += delegate { render(); };
        Action load = delegate
        {
            btnRef.Enabled = false; lbl.Text = "Загрузка ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                var rows = new List<string[]>(); string e = null;
                string outp;
                int code = RunEx("wevtutil.exe", "qe Microsoft-Windows-TerminalServices-LocalSessionManager/Operational" + (IsLocalPc(pc) ? "" : " /r:" + pc) +
                    " /c:400 /rd:true /f:xml \"/q:*[System[(EventID=21 or EventID=23 or EventID=24 or EventID=25)]]\"", out outp, 45000, System.Text.Encoding.Default);
                if (outp.IndexOf("<Event", StringComparison.Ordinal) < 0)
                    e = outp.Trim().Length > 0 ? outp.Trim().Replace("\r", " ").Replace("\n", " ") : (code == 0 ? "Событий RDP-входов не найдено" : "wevtutil вернул код " + code);
                else
                {
                    try
                    {
                        var doc = new System.Xml.XmlDocument { XmlResolver = null };
                        doc.LoadXml("<Events>" + outp + "</Events>");
                        foreach (System.Xml.XmlNode ev in doc.SelectNodes("//*[local-name()='Event']"))
                        {
                            var idn = ev.SelectSingleNode(".//*[local-name()='EventID']");
                            var tn = ev.SelectSingleNode(".//*[local-name()='TimeCreated']");
                            var un = ev.SelectSingleNode(".//*[local-name()='User']");
                            var an = ev.SelectSingleNode(".//*[local-name()='Address']");
                            var sn = ev.SelectSingleNode(".//*[local-name()='SessionID']");
                            string id = idn != null ? idn.InnerText : "";
                            string kind = id == "21" ? "Вход" : (id == "23" ? "Выход" : (id == "24" ? "Отключение" : (id == "25" ? "Переподключение" : id)));
                            string time = "";
                            if (tn != null && tn.Attributes["SystemTime"] != null)
                                time = DateTime.Parse(tn.Attributes["SystemTime"].Value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal).ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss");
                            string addr = an != null ? an.InnerText : "";
                            if (addr.Equals("LOCAL", StringComparison.OrdinalIgnoreCase)) addr = "локально";
                            rows.Add(new string[] { time, kind, un != null ? un.InnerText : "", addr, sn != null ? sn.InnerText : "", id });
                        }
                    }
                    catch (Exception ex) { e = "не удалось разобрать ответ: " + ex.Message; }
                }
                try { f.BeginInvoke(new Action(delegate { all = rows; err = e; render(); btnRef.Enabled = true; })); } catch { }
            }) { IsBackground = true }.Start();
        };
        btnRef.Click += delegate { load(); };
        f.Shown += delegate { load(); };
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- сравнение двух ПК (с валидацией имени второго ПК) ----------
    public string TestOther;
    void ShowCompare()
    {
        string a = GetPc(); if (a == null) return;
        string b = TestOther;
        if (b == null) b = Prompt("Сравнить ПК", "С каким ПК сравнить " + a + " (имя)?", null, "", "Сравнить");
        if (string.IsNullOrWhiteSpace(b)) return;
        b = b.Trim();
        if (!IsValidHost(b)) { SetStatus("Недопустимые символы в имени второго ПК", CBad); return; }

        var f = MakeDlg("Сравнение: " + a + "  ↔  " + b, 940, 620, 760, 420);
        var lblS = new Label { Text = "Поиск по имени", ForeColor = CDim, AutoSize = true, Location = new Point(16, 12), Font = fSmall };
        var txt = MakeSearch(new Point(16, 32), 420);
        txt.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        var chkP = MakeCheck("Программы", true); chkP.Location = new Point(456, 36); chkP.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        var chkS = MakeCheck("Службы", true); chkS.Location = new Point(580, 36); chkS.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        var lv = MakeListView();
        var lvCard = WrapList(lv, new Point(16, 70), new Size(908, 486), AnchorAll);
        lv.Columns.Add("Тип", 100); lv.Columns.Add("Имя", 330); lv.Columns.Add(a, 230); lv.Columns.Add(b, 230);
        var lbl = MakeStatusLabel(new Point(16, 570), 908);
        f.Controls.AddRange(new Control[] { lblS, txt, chkP, chkS, lvCard, lbl });

        var diffs = new List<string[]>();
        string err = null;
        Action render = delegate
        {
            string q = txt.Text.Trim();
            lv.BeginUpdate(); lv.Items.Clear();
            int ca = 0, cb = 0, cd = 0;
            foreach (var r in diffs)
            {
                if (r[0] == "Программа" && !chkP.Checked) continue;
                if (r[0] == "Служба" && !chkS.Checked) continue;
                if (q.Length > 0 && r[1].IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var it = new ListViewItem(r[0]); it.SubItems.Add(r[1]); it.SubItems.Add(r[2]); it.SubItems.Add(r[3]);
                if (r[4] == "A") { it.Tag = CAccent; ca++; } else if (r[4] == "B") { it.Tag = CWarn; cb++; } else cd++;
                lv.Items.Add(it);
            }
            lv.EndUpdate();
            lbl.Text = err != null ? err : "Только на " + a + " (синим): " + ca + "   ·   только на " + b + " (жёлтым): " + cb + "   ·   отличаются: " + cd;
            lbl.ForeColor = err != null ? CBad : CDim;
        };
        txt.TextChanged += delegate { render(); };
        chkP.CheckedChanged += delegate { render(); };
        chkS.CheckedChanged += delegate { render(); };
        f.Shown += delegate
        {
            lbl.Text = "Загрузка данных с обоих ПК ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                var res = new List<string[]>(); string e = null;
                try
                {
                    Func<string, Dictionary<string, string>> apps = delegate(string pc)
                    {
                        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var x in ListApps(pc)) if (!d.ContainsKey(x.Name)) d[x.Name] = string.IsNullOrEmpty(x.Version) ? "есть" : x.Version;
                        return d;
                    };
                    Func<string, Dictionary<string, string>> svcs = delegate(string pc)
                    {
                        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        WmiEach(Scope(pc, @"root\cimv2"), "SELECT Name,DisplayName,State,StartMode FROM Win32_Service", delegate(ManagementObject o)
                        {
                            d[Convert.ToString(o["DisplayName"]) + "  [" + Convert.ToString(o["Name"]) + "]"] = SvcMode(Convert.ToString(o["StartMode"])) + " / " + SvcState(Convert.ToString(o["State"]));
                        });
                        return d;
                    };
                    Dictionary<string, string> aA = null, aB = null, sA = null, sB = null; Exception exA = null, exB = null;
                    var tA = new Thread(delegate() { try { aA = apps(a); sA = svcs(a); } catch (Exception ex) { exA = ex; } }) { IsBackground = true };
                    var tB = new Thread(delegate() { try { aB = apps(b); sB = svcs(b); } catch (Exception ex) { exB = ex; } }) { IsBackground = true };
                    tA.Start(); tB.Start(); tA.Join(); tB.Join();
                    if (exA != null) e = a + ": " + ShortErr(exA); else if (exB != null) e = b + ": " + ShortErr(exB);
                    else
                    {
                        Action<string, Dictionary<string, string>, Dictionary<string, string>> cmp = delegate(string type, Dictionary<string, string> x, Dictionary<string, string> y)
                        {
                            foreach (var kv in x)
                            {
                                string v;
                                if (!y.TryGetValue(kv.Key, out v)) res.Add(new string[] { type, kv.Key, kv.Value, "—", "A" });
                                else if (v != kv.Value) res.Add(new string[] { type, kv.Key, kv.Value, v, "D" });
                            }
                            foreach (var kv in y) if (!x.ContainsKey(kv.Key)) res.Add(new string[] { type, kv.Key, "—", kv.Value, "B" });
                        };
                        cmp("Программа", aA, aB); cmp("Служба", sA, sB);
                        res.Sort(delegate(string[] p, string[] q) { int r = string.Compare(p[0], q[0], StringComparison.Ordinal); return r != 0 ? r : string.Compare(p[1], q[1], StringComparison.OrdinalIgnoreCase); });
                    }
                }
                catch (Exception ex) { e = ShortErr(ex); }
                try { f.BeginInvoke(new Action(delegate { diffs = res; err = e; render(); })); } catch { }
            }) { IsBackground = true }.Start();
        };
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- перезагрузка / выключение по таймеру ----------
    void ShowPowerTimer()
    {
        string pc = GetPc(); if (pc == null) return;
        var f = MakeDlg("Питание по таймеру: " + pc, 464, 306, 464, 306);
        f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MaximizeBox = false; f.MinimizeBox = false;
        var l1 = new Label { Text = "Действие", ForeColor = CDim, AutoSize = true, Location = new Point(16, 14), Font = fSmall };
        var cb = new ComboBox { Location = new Point(16, 34), Size = new Size(200, 28), DropDownStyle = ComboBoxStyle.DropDownList, BackColor = CField, ForeColor = CFg, FlatStyle = FlatStyle.Flat, Font = fSearch };
        cb.Items.Add("Перезагрузка"); cb.Items.Add("Выключение"); cb.SelectedIndex = 0;
        var l2 = new Label { Text = "Через сколько минут", ForeColor = CDim, AutoSize = true, Location = new Point(240, 14), Font = fSmall };
        var nud = new NumericUpDown { Location = new Point(240, 34), Size = new Size(120, 28), Minimum = 1, Maximum = 1440, Value = 10, BackColor = CField, ForeColor = CFg, BorderStyle = BorderStyle.FixedSingle, Font = fSearch };
        var l3 = new Label { Text = "Сообщение пользователю (появится на экране с отсчётом)", ForeColor = CDim, AutoSize = true, Location = new Point(16, 78), Font = fSmall };
        var msg = new TextBox { Location = new Point(16, 98), Size = new Size(432, 28), BackColor = CField, ForeColor = CFg, BorderStyle = BorderStyle.FixedSingle, Font = fSearch, MaxLength = 500, Text = "Администратор запланировал перезагрузку. Сохраните свою работу." };
        var res = new Label { Text = "Отменить можно: Действия → Питание и обслуживание → Отменить.", ForeColor = CDim, AutoSize = false, Size = new Size(432, 44), Location = new Point(16, 140), Font = fSmall };
        var ok = MakeButton("Запланировать", CAccent, Color.White);
        ok.Location = new Point(16, 248); ok.Size = new Size(174, 38);
        var cancel = MakeButton("Закрыть", CTool, CFg);
        cancel.Location = new Point(198, 248); cancel.Size = new Size(112, 38);
        cancel.Click += delegate { f.Close(); };
        cb.SelectedIndexChanged += delegate { msg.Text = cb.SelectedIndex == 0 ? "Администратор запланировал перезагрузку. Сохраните свою работу." : "Администратор запланировал выключение. Сохраните свою работу."; };
        ok.Click += delegate
        {
            int mins = (int)nud.Value; bool reboot = cb.SelectedIndex == 0;
            string text = SafeQuoteArg(msg.Text);
            if (text.Length > 500) text = text.Substring(0, 500);
            if (MessageBox.Show(f, (reboot ? "Перезагрузить " : "Выключить ") + pc + " через " + mins + " мин?", "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            ok.Enabled = false; res.Text = "Выполняю ..."; res.ForeColor = CDim;
            new Thread(delegate()
            {
                string o = Run("shutdown.exe", (reboot ? "/r" : "/s") + " /t " + (mins * 60) + " /m \\\\" + pc + " /c \"" + text + "\"").Trim();
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        Log("power-timer", pc, (reboot ? "reboot" : "shutdown") + " через " + mins + " мин" + (o.Length > 0 ? " ERR " + o : " ok"));
                        res.Text = o.Length > 0 ? o.Replace("\r", " ").Replace("\n", " ") : "Запланировано: " + (reboot ? "перезагрузка" : "выключение") + " через " + mins + " мин.";
                        res.ForeColor = o.Length > 0 ? CBad : CGood;
                        ok.Enabled = true;
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        f.Controls.AddRange(new Control[] { l1, cb, l2, nud, l3, msg, res, ok, cancel });
        f.ShowDialog(this);
        f.Dispose();
    }
}
