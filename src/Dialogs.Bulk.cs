using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.Drawing;
using System.IO;
using System.Management;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

partial class MainForm
{
    // ---------- поиск пользователя по сети ----------
    void FindUser()
    {
        if (pcs.Count == 0) { SetStatus("Сначала добавьте ПК в список (или импортируйте из AD)", CWarn); return; }
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in pcs) if (seen.Add(p.Name)) names.Add(p.Name);

        using (var f = MakeDlg("Поиск пользователя по сети", 660, 510, 560, 400))
        {
            var lbl = new Label { Text = "Логин или часть логина. Пусто — показать всех, кто сейчас залогинен", ForeColor = CDim, Font = fSmall, AutoSize = false, Size = new Size(628, 20), Location = new Point(16, 12), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            var txt = MakeSearch(new Point(16, 36), 506);
            SetPlaceholder(txt, "Например: ivanov (или оставьте пустым)");
            var btn = MakeButton("Искать", CAccent, Color.White);
            btn.Location = new Point(530, 34); btn.Size = new Size(114, 32); btn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            var lv = MakeListView();
            var lvCard = WrapList(lv, new Point(16, 80), new Size(628, 378), AnchorAll);
            lv.Columns.Add("ПК", 180); lv.Columns.Add("Пользователь", 190); lv.Columns.Add("ID", 60); lv.Columns.Add("Состояние", 160);
            var info = MakeStatusLabel(new Point(16, 470), 628);
            info.Text = "ПК в списке: " + names.Count + ". Двойной клик по результату открывает ПК";
            f.Controls.AddRange(new Control[] { lbl, txt, btn, lvCard, info });
            f.AcceptButton = btn;

            bool stop = false;
            f.FormClosing += delegate { stop = true; };
            lv.DoubleClick += delegate
            {
                if (lv.SelectedItems.Count == 0) return;
                txtPc.Text = lv.SelectedItems[0].Text;
                f.DialogResult = DialogResult.OK;
                Find();
            };

            btn.Click += delegate
            {
                string q = txt.Text.Trim();
                btn.Enabled = false;
                lv.Items.Clear();
                int total = names.Count, done = 0, hits = 0;
                info.Text = "Проверяю 0 из " + total + " ..."; info.ForeColor = CDim;
                RunLimited(names, 12, delegate { return stop; }, delegate(string pc)
                {
                    var rows = new List<string[]>();
                    string ip, pi;
                    if (PingHost(pc, 800, out ip, out pi))
                    {
                        string o;
                        if (RunEx("query.exe", "user /server:" + pc, out o, 15000) >= 0)
                            foreach (var r in ParseUsers(o))
                                if (q.Length == 0 || r[0].IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) rows.Add(r);
                    }
                    try
                    {
                        if (!stop && f.IsHandleCreated)
                            f.BeginInvoke(new Action(delegate
                            {
                                if (rows.Count > 0)
                                {
                                    lv.BeginUpdate();
                                    foreach (var r in rows)
                                    {
                                        var it = new ListViewItem(pc);
                                        it.SubItems.Add(r[0]); it.SubItems.Add(r[1]); it.SubItems.Add(r[2]);
                                        lv.Items.Add(it);
                                        hits++;
                                    }
                                    lv.EndUpdate();
                                }
                                done++;
                                if (done >= total)
                                {
                                    btn.Enabled = true;
                                    info.Text = "Готово. Найдено: " + hits + " (проверено ПК: " + total + "). Двойной клик открывает ПК";
                                    info.ForeColor = hits > 0 ? CGood : CWarn;
                                }
                                else info.Text = "Проверяю " + done + " из " + total + " ... найдено: " + hits;
                            }));
                    }
                    catch { }
                }, null);
            };
            f.Shown += delegate { txt.Focus(); };
            f.ShowDialog(this);
        }
    }

    // ---------- импорт / экспорт ----------
    int[] AddImported(List<string[]> rows)
    {
        int added = 0, skipped = 0;
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in pcs) existing.Add(p.Name);
        foreach (var r in rows)
        {
            string g = (r[0] ?? "").Replace("|", " ").Trim();
            string n = (r[1] ?? "").Trim();
            if (g.Length == 0) g = "Импорт";
            if (!IsValidHost(n) || !existing.Add(n)) { skipped++; continue; }
            pcs.Add(new PcEntry { Group = g, Name = n });
            added++;
        }
        if (added > 0) { SavePcs(); BuildTree(); RefreshOnline(); }
        return new int[] { added, skipped };
    }

    static string OuOf(string dn)
    {
        var parts = Regex.Split(dn ?? "", @"(?<!\\),");
        for (int i = 1; i < parts.Length; i++)
            if (parts[i].StartsWith("OU=", StringComparison.OrdinalIgnoreCase))
                return parts[i].Substring(3).Replace("\\,", ",");
        return "Computers";
    }

    void ImportAd()
    {
        var found = new List<string[]>();
        using (var f = MakeDlg("Импорт из Active Directory", 680, 550, 580, 440))
        {
            var lblOu = new Label { Text = "OU (необязательно), например OU=Офис,DC=corp,DC=local. Пусто — весь домен", ForeColor = CDim, Font = fSmall, AutoSize = false, Size = new Size(648, 20), Location = new Point(16, 12), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            var txtOu = MakeSearch(new Point(16, 36), 526);
            SetPlaceholder(txtOu, "OU=... (пусто — весь домен)");
            var btnSearch = MakeButton("Найти", CAccent, Color.White);
            btnSearch.Location = new Point(550, 34); btnSearch.Size = new Size(114, 32); btnSearch.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            var chkEn = MakeCheck("Только включённые", true); chkEn.Location = new Point(16, 76);
            var chkSrv = MakeCheck("Без серверов", true); chkSrv.Location = new Point(204, 76);
            var lv = MakeListView();
            lv.MultiSelect = true;
            var lvCard = WrapList(lv, new Point(16, 108), new Size(648, 376), AnchorAll);
            lv.Columns.Add("Группа (OU)", 200); lv.Columns.Add("Имя", 180); lv.Columns.Add("ОС", 240);
            var info = new Label { Text = "Нажмите «Найти». Выделите нужные (Ctrl+A — все); без выделения импортируются все", ForeColor = CDim, Font = fSmall, AutoSize = false, Size = new Size(460, 36), Location = new Point(16, 498), Anchor = AnchorBL | AnchorStyles.Right };
            var btnImp = MakeButton("Импортировать", CGoodBtn, Color.White);
            btnImp.Location = new Point(508, 494); btnImp.Size = new Size(156, 38); btnImp.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            btnImp.Enabled = false;
            f.Controls.AddRange(new Control[] { lblOu, txtOu, btnSearch, chkEn, chkSrv, lvCard, info, btnImp });
            f.AcceptButton = btnSearch;

            lv.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Control && e.KeyCode == Keys.A) foreach (ListViewItem it in lv.Items) it.Selected = true;
            };

            Action search = delegate
            {
                string ou = txtOu.Text.Trim();
                bool onlyEn = chkEn.Checked, noSrv = chkSrv.Checked;
                btnSearch.Enabled = false; btnImp.Enabled = false;
                lv.Items.Clear(); found.Clear();
                info.Text = "Ищу в Active Directory ..."; info.ForeColor = CDim;
                new Thread(delegate()
                {
                    var rows = new List<string[]>();
                    string err = null;
                    try
                    {
                        string path;
                        if (ou.Length > 0) path = "LDAP://" + ou;
                        else
                        {
                            using (var rootDse = CreateDirectoryEntry("LDAP://RootDSE"))
                                path = "LDAP://" + Convert.ToString(rootDse.Properties["defaultNamingContext"][0]);
                        }
                        using (var root = CreateDirectoryEntry(path))
                        using (var ds = new DirectorySearcher(root))
                        {
                            ds.Filter = "(&(objectCategory=computer)(objectClass=computer))";
                            ds.PageSize = 1000;
                            ds.PropertiesToLoad.AddRange(new string[] { "name", "distinguishedName", "operatingSystem", "userAccountControl" });
                            using (var res = ds.FindAll())
                                foreach (SearchResult r in res)
                                {
                                    if (r.Properties["name"].Count == 0) continue;
                                    string name = Convert.ToString(r.Properties["name"][0]);
                                    string dn = r.Properties["distinguishedName"].Count > 0 ? Convert.ToString(r.Properties["distinguishedName"][0]) : "";
                                    string os = r.Properties["operatingSystem"].Count > 0 ? Convert.ToString(r.Properties["operatingSystem"][0]) : "";
                                    int uac = r.Properties["userAccountControl"].Count > 0 ? Convert.ToInt32(r.Properties["userAccountControl"][0]) : 0;
                                    if (onlyEn && (uac & 2) != 0) continue;
                                    if (noSrv && os.IndexOf("Server", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                                    rows.Add(new string[] { OuOf(dn), name, os });
                                }
                        }
                    }
                    catch (Exception ex)
                    {
                        err = ex.Message.Trim().Replace("\r", " ").Replace("\n", " ");
                        if (ex is System.Runtime.InteropServices.COMException)
                            err = "Active Directory недоступна (компьютер не в домене или неверный OU): " + err;
                    }
                    rows.Sort(delegate(string[] a, string[] b)
                    {
                        int c = string.Compare(a[0], b[0], StringComparison.OrdinalIgnoreCase);
                        return c != 0 ? c : string.Compare(a[1], b[1], StringComparison.OrdinalIgnoreCase);
                    });
                    try
                    {
                        f.BeginInvoke(new Action(delegate
                        {
                            btnSearch.Enabled = true;
                            if (err != null) { info.Text = err; info.ForeColor = CBad; return; }
                            found.AddRange(rows);
                            lv.BeginUpdate();
                            foreach (var r in rows) { var it = new ListViewItem(r[0]); it.SubItems.Add(r[1]); it.SubItems.Add(r[2]); lv.Items.Add(it); }
                            lv.EndUpdate();
                            btnImp.Enabled = rows.Count > 0;
                            info.Text = "Найдено: " + rows.Count + ". Выделите нужные (Ctrl+A — все); без выделения импортируются все";
                            info.ForeColor = rows.Count > 0 ? CGood : CWarn;
                        }));
                    }
                    catch { }
                }) { IsBackground = true }.Start();
            };
            btnSearch.Click += delegate { search(); };
            btnImp.Click += delegate
            {
                var take = new List<string[]>();
                if (lv.SelectedItems.Count > 0)
                    foreach (ListViewItem it in lv.SelectedItems) take.Add(new string[] { it.Text, it.SubItems[1].Text });
                else
                    foreach (var r in found) take.Add(new string[] { r[0], r[1] });
                var res = AddImported(take);
                Log("import-ad", "-", "added " + res[0] + ", skipped " + res[1]);
                f.DialogResult = DialogResult.OK;
                SetStatus("Импортировано из AD: " + res[0] + (res[1] > 0 ? " (пропущено: " + res[1] + ", уже есть или недопустимое имя)" : ""), CGood);
            };
            f.ShowDialog(this);
        }
    }

    void ImportCsv()
    {
        using (var d = new OpenFileDialog { Title = "Импорт списка ПК", Filter = "CSV / текст (*.csv;*.txt)|*.csv;*.txt|Все файлы|*.*" })
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            string text;
            try
            {
                byte[] bytes = File.ReadAllBytes(d.FileName);
                try { text = new UTF8Encoding(false, true).GetString(bytes); }
                catch { text = Encoding.GetEncoding(1251).GetString(bytes); }
            }
            catch (Exception ex) { SetStatus("Не удалось прочитать файл: " + ex.Message, CBad); return; }
            var rows = new List<string[]>();
            foreach (var line in text.Replace("\uFEFF", "").Split('\n'))
            {
                string l = line.Trim();
                if (l.Length == 0 || l.StartsWith("#")) continue;
                var p = l.Split(';', ',', '\t', '|');
                string g, n;
                if (p.Length >= 2) { g = p[0].Trim().Trim('"'); n = p[1].Trim().Trim('"'); }
                else { g = "Импорт"; n = p[0].Trim().Trim('"'); }
                if (rows.Count == 0)
                {
                    string ln = n.ToLowerInvariant();
                    if (ln == "name" || ln == "имя" || ln == "computer" || ln == "компьютер" || ln == "pc") continue;
                }
                rows.Add(new string[] { g, n });
            }
            var res = AddImported(rows);
            Log("import-csv", "-", Path.GetFileName(d.FileName) + ": added " + res[0] + ", skipped " + res[1]);
            SetStatus("Импорт из файла: добавлено " + res[0] + (res[1] > 0 ? ", пропущено " + res[1] + " (дубли или недопустимые имена)" : ""), res[0] > 0 ? CGood : CWarn);
        }
    }

    void ExportCsv()
    {
        if (pcs.Count == 0) { SetStatus("Список ПК пуст, экспортировать нечего", CWarn); return; }
        using (var d = new SaveFileDialog { Title = "Экспорт списка ПК", Filter = "CSV (*.csv)|*.csv", FileName = "shadowrdp-pcs.csv" })
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("Группа;Имя");
                foreach (var p in pcs) sb.AppendLine(CsvCell(p.Group) + ";" + CsvCell(p.Name));
                File.WriteAllText(d.FileName, sb.ToString(), new UTF8Encoding(true));
                Log("export-csv", "-", pcs.Count + " -> " + Path.GetFileName(d.FileName));
                SetStatus("Экспортировано ПК: " + pcs.Count, CGood);
            }
            catch (Exception ex) { SetStatus("Ошибка экспорта: " + ex.Message, CBad); }
        }
    }

    // ---------- массовые действия по группе (ограниченный параллелизм + потокобезопасные счётчики) ----------
    void BulkGroupAction(Form f, string group, List<string> names, Dictionary<string, ListViewItem> rows, Label info,
        string actionLabel, string logAction, Func<string, string> work)
    {
        if (MessageBox.Show(f, "Выполнить «" + actionLabel + "» на всех ПК группы «" + group + "» (" + names.Count + ")?",
            "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        int d = 0, ok = 0, bad = 0;
        object sync = new object();
        RunLimited(names, 8, delegate { return f.IsDisposed; }, delegate(string nm)
        {
            string err = "";
            try { err = work(nm) ?? ""; } catch (Exception ex) { err = ShortErr(ex); }
            int curD, curOk, curBad;
            lock (sync) { d++; if (err.Length == 0) ok++; else bad++; curD = d; curOk = ok; curBad = bad; }
            try
            {
                if (!f.IsDisposed && f.IsHandleCreated)
                    f.BeginInvoke(new Action(delegate
                    {
                        ListViewItem it;
                        if (rows.TryGetValue(nm, out it)) it.SubItems[4].Text = err.Length == 0 ? actionLabel + ": ок" : actionLabel + ": " + err;
                        info.Text = actionLabel + ": " + curD + " из " + names.Count + "   ·   успешно: " + curOk + "   ошибок: " + curBad;
                        info.ForeColor = curBad > 0 ? CWarn : CGood;
                        if (curD >= names.Count) Log(logAction, "-", group + ": ok=" + curOk + " err=" + curBad);
                    }));
            }
            catch { }
        }, null);
    }

    // ---------- групповая проверка состояния ----------
    void CheckGroup()
    {
        var n = tree.SelectedNode;
        if (n == null || (n.Tag as string) == null) return;
        string group = ((string)n.Tag).Substring(2);
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in pcs) if (p.Group == group && seen.Add(p.Name)) names.Add(p.Name);
        if (names.Count == 0) { SetStatus("В группе «" + group + "» нет ПК", CWarn); return; }

        using (var f = MakeDlg("Проверка группы: " + group, 720, 500, 620, 420))
        {
            var lv = MakeListView();
            var lvCard = WrapList(lv, new Point(16, 16), new Size(688, 372), AnchorAll);
            lv.Columns.Add("ПК", 160); lv.Columns.Add("Статус", 100); lv.Columns.Add("Диск C:", 140); lv.Columns.Add("Аптайм", 110); lv.Columns.Add("Примечание", 400);
            var info = MakeStatusLabel(new Point(16, 456), 688);
            info.Text = "Проверяю 0 из " + names.Count + " ...";
            var rows = new Dictionary<string, ListViewItem>(StringComparer.OrdinalIgnoreCase);
            var infos = new Dictionary<string, Info>(StringComparer.OrdinalIgnoreCase);
            lv.DoubleClick += delegate
            {
                if (lv.SelectedItems.Count == 0) return;
                txtPc.Text = lv.SelectedItems[0].Text;
                f.Close();
                Find();
            };

            var btnGp = MakeButton("gpupdate всем", CTool, CFg);
            btnGp.Location = new Point(16, 400); btnGp.Size = new Size(150, 36); btnGp.Anchor = AnchorBL;
            btnGp.Click += delegate
            {
                BulkGroupAction(f, group, names, rows, info, "gpupdate", "bulk-gpupdate",
                    delegate(string nm) { return RemoteCmd(nm, "gpupdate.exe /force"); });
            };
            var btnWakeAll = MakeButton("Разбудить всех", CTool, CFg);
            btnWakeAll.Location = new Point(174, 400); btnWakeAll.Size = new Size(150, 36); btnWakeAll.Anchor = AnchorBL;
            btnWakeAll.Click += delegate
            {
                BulkGroupAction(f, group, names, rows, info, "Wake-on-LAN", "bulk-wol",
                    delegate(string nm)
                    {
                        string mac;
                        if (!macs.TryGetValue(nm.ToUpperInvariant(), out mac) || string.IsNullOrEmpty(mac)) return "нет сохранённого MAC (сначала нажмите «Найти»)";
                        return SendMagic(Regex.Replace(mac, "[^0-9A-Fa-f]", ""));
                    });
            };
            var btnRebootAll = MakeButton("Перезагрузить всех...", CBad, Color.White);
            btnRebootAll.Location = new Point(332, 400); btnRebootAll.Size = new Size(194, 36); btnRebootAll.Anchor = AnchorBL;
            btnRebootAll.Click += delegate
            {
                BulkGroupAction(f, group, names, rows, info, "перезагрузка (через 30 с)", "bulk-reboot",
                    delegate(string nm) { return Run("shutdown.exe", "/r /t 30 /m \\\\" + nm + " /c \"Administrator request\"").Trim(); });
            };
            var btnReport = MakeButton("Отчёт (HTML/CSV)...", CAccent, Color.White);
            btnReport.Location = new Point(534, 400); btnReport.Size = new Size(170, 36); btnReport.Anchor = AnchorBL;
            btnReport.Click += delegate
            {
                Dictionary<string, Info> snap;
                lock (infos) snap = new Dictionary<string, Info>(infos);
                if (snap.Count < names.Count) { info.Text = "Подождите: проверка ещё идёт (" + snap.Count + " из " + names.Count + ")"; info.ForeColor = CWarn; return; }
                ExportGroupReport(group, names, snap);
            };
            f.Controls.AddRange(new Control[] { lvCard, btnGp, btnWakeAll, btnRebootAll, btnReport, info });

            lv.BeginUpdate();
            foreach (var nm in names)
            {
                var it = new ListViewItem(nm);
                it.SubItems.Add("..."); it.SubItems.Add(""); it.SubItems.Add(""); it.SubItems.Add("");
                lv.Items.Add(it);
                rows[nm] = it;
            }
            lv.EndUpdate();

            bool closing = false;
            f.FormClosing += delegate { closing = true; };
            int done = 0, ok = 0, warn = 0, bad = 0;
            object sync = new object();

            RunLimited(names, 8, delegate { return closing; }, delegate(string nm)
            {
                var i = Gather(nm, true, false);
                lock (infos) infos[nm] = i;
                string note = "";
                Color c;
                if (!i.Up) { c = CBad; note = "офлайн (" + i.PingInfo + ")"; }
                else if (i.WmiError != null) { c = CWarn; note = "нет доступа по WMI: " + i.WmiError; }
                else
                {
                    bool lowDisk = i.DiskTotalGb > 0 && i.DiskFreeGb / i.DiskTotalGb < 0.10;
                    bool longUp = i.Boot.HasValue && (DateTime.Now - i.Boot.Value).TotalDays > 30;
                    if (lowDisk && longUp) { c = CWarn; note = "мало места на диске, давно не перезагружался"; }
                    else if (lowDisk) { c = CWarn; note = "мало места на диске (< 10%)"; }
                    else if (longUp) { c = CWarn; note = "не перезагружался больше 30 дней"; }
                    else { c = CGood; note = "в норме"; }
                }
                int curD, curOk, curWarn, curBad;
                lock (sync)
                {
                    done++;
                    if (c == CGood) ok++; else if (c == CWarn) warn++; else bad++;
                    curD = done; curOk = ok; curWarn = warn; curBad = bad;
                }
                try
                {
                    if (!closing && f.IsHandleCreated)
                        f.BeginInvoke(new Action(delegate
                        {
                            var it = rows[nm];
                            it.SubItems[1].Text = i.Up ? "онлайн" : "офлайн";
                            it.SubItems[2].Text = i.DiskTotalGb > 0 ? i.DiskFreeGb.ToString("0") + " / " + i.DiskTotalGb.ToString("0") + " ГБ" : "-";
                            it.SubItems[3].Text = i.Boot.HasValue ? Uptime(i.Boot.Value) : "-";
                            it.SubItems[4].Text = note;
                            it.ForeColor = c;
                            it.Tag = c;
                            lv.Invalidate(it.Bounds);
                            online[nm] = i.Up;
                            foreach (TreeNode gn in tree.Nodes)
                                foreach (TreeNode cn in gn.Nodes)
                                {
                                    var pe = cn.Tag as PcEntry;
                                    if (pe != null && string.Equals(pe.Name, nm, StringComparison.OrdinalIgnoreCase)) cn.ForeColor = c;
                                }
                            info.Text = "Проверено " + curD + " из " + names.Count + "   ·   в норме: " + curOk + "   предупреждения: " + curWarn + "   офлайн/ошибки: " + curBad;
                            if (curD >= names.Count)
                            {
                                info.ForeColor = curBad > 0 ? CBad : (curWarn > 0 ? CWarn : CGood);
                                UpdateGroupHeaders();
                                Log("check-group", "-", group + ": ok=" + curOk + " warn=" + curWarn + " bad=" + curBad);
                            }
                            else info.ForeColor = CDim;
                        }));
                }
                catch { }
            }, null);
            f.ShowDialog(this);
        }
    }

    // ---------- инвентаризация группы (через RunLimited — без утечки Semaphore) ----------
    static readonly string[] InvCols = { "ПК", "Статус", "Модель", "Серийный №", "Процессор", "ОЗУ, ГБ", "Диск C:, ГБ", "Свободно, ГБ", "ОС", "Сборка", "ОС установлена", "Последняя загрузка", "IP", "MAC", "Пользователь", "Windows", "Примечание / изменения" };
    static readonly int[] InvWatch = { 2, 3, 4, 5, 6, 8, 9, 15 };
    static readonly int[] InvWidth = { 130, 70, 190, 130, 220, 70, 90, 90, 190, 70, 100, 130, 110, 130, 150, 160, 300 };

    static string InvFile(string group)
    {
        string g = Regex.Replace(group, @"[^\w\-]+", "_");
        return Path.Combine(Path.Combine(Dir, "inventory"), g + ".tsv");
    }

    static string[] InvGather(string pc)
    {
        var c = new string[InvCols.Length];
        for (int i = 0; i < c.Length; i++) c[i] = "";
        c[0] = pc;
        string ip, pinfo;
        if (!PingHost(pc, 1500, out ip, out pinfo)) { c[1] = "офлайн"; return c; }
        c[1] = "онлайн"; c[12] = ip ?? "";
        try
        {
            var sc = Scope(pc, @"root\cimv2");
            WmiEach(sc, "SELECT Manufacturer,Model,TotalPhysicalMemory,UserName FROM Win32_ComputerSystem", delegate(ManagementObject o)
            {
                c[2] = Clean(Convert.ToString(o["Manufacturer"]) + " " + Convert.ToString(o["Model"]));
                double ram = o["TotalPhysicalMemory"] == null ? 0 : Convert.ToDouble(o["TotalPhysicalMemory"]);
                c[5] = ram > 0 ? Math.Round(ram / 1073741824.0).ToString("0") : "";
                c[14] = Clean(Convert.ToString(o["UserName"]));
            });
            try { WmiEach(sc, "SELECT SerialNumber FROM Win32_BIOS", delegate(ManagementObject o) { c[3] = Clean(Convert.ToString(o["SerialNumber"])); }); } catch { }
            try { WmiEach(sc, "SELECT Name FROM Win32_Processor", delegate(ManagementObject o) { c[4] = Regex.Replace(Clean(Convert.ToString(o["Name"])), @"\s+", " "); return false; }); } catch { }
            WmiEach(sc, "SELECT Caption,BuildNumber,InstallDate,LastBootUpTime FROM Win32_OperatingSystem", delegate(ManagementObject o)
            {
                c[8] = Clean(Convert.ToString(o["Caption"]));
                c[9] = Clean(Convert.ToString(o["BuildNumber"]));
                try { c[10] = ManagementDateTimeConverter.ToDateTime(Convert.ToString(o["InstallDate"])).ToString("dd.MM.yyyy"); } catch { }
                try { c[11] = ManagementDateTimeConverter.ToDateTime(Convert.ToString(o["LastBootUpTime"])).ToString("dd.MM.yyyy HH:mm"); } catch { }
            });
            try
            {
                WmiEach(sc, "SELECT Size,FreeSpace FROM Win32_LogicalDisk WHERE DeviceID='C:'", delegate(ManagementObject o)
                {
                    double sz = o["Size"] == null ? 0 : Convert.ToDouble(o["Size"]), fr = o["FreeSpace"] == null ? 0 : Convert.ToDouble(o["FreeSpace"]);
                    c[6] = sz > 0 ? Math.Round(sz / 1073741824.0).ToString("0") : "";
                    c[7] = sz > 0 ? Math.Round(fr / 1073741824.0).ToString("0") : "";
                });
            }
            catch { }
            try
            {
                WmiEach(sc, "SELECT MACAddress,IPAddress FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled=true", delegate(ManagementObject o)
                {
                    c[13] = Clean(Convert.ToString(o["MACAddress"]));
                    var ips = o["IPAddress"] as string[];
                    if (ips != null) foreach (var a in ips) if (a.IndexOf('.') > 0) { c[12] = a; break; }
                    return false;
                });
            }
            catch { }
            try
            {
                int st = -1;
                WmiEach(sc, "SELECT LicenseStatus FROM SoftwareLicensingProduct WHERE PartialProductKey IS NOT NULL AND ApplicationId='55c92734-d682-4d71-983e-d6ec3f16059f'", delegate(ManagementObject o)
                { int s = Convert.ToInt32(o["LicenseStatus"]); if (st != 1) st = s; });
                c[15] = st >= 0 ? LicWord(st) : "";
            }
            catch { }
        }
        catch (Exception ex) { c[1] = "нет WMI"; c[16] = ShortErr(ex); }
        return c;
    }

    void ShowInventory()
    {
        var n = tree.SelectedNode;
        if (n == null || (n.Tag as string) == null) return;
        string group = ((string)n.Tag).Substring(2);
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in pcs) if (p.Group == group && seen.Add(p.Name)) names.Add(p.Name);
        if (names.Count == 0) { SetStatus("В группе «" + group + "» нет ПК", CWarn); return; }

        var prev = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        string prevDate = null;
        try
        {
            string pf = InvFile(group);
            if (File.Exists(pf))
            {
                prevDate = File.GetLastWriteTime(pf).ToString("dd.MM.yyyy HH:mm");
                foreach (var line in File.ReadAllLines(pf, Encoding.UTF8))
                {
                    var cells = line.Split('\t');
                    if (cells.Length == InvCols.Length) prev[cells[0]] = cells;
                }
            }
        }
        catch { }

        var f = MakeDlg("Инвентаризация группы: " + group, 1180, 610, 760, 380);
        var lv = MakeListView();
        var lvCard = WrapList(lv, new Point(16, 16), new Size(1148, 502), AnchorAll);
        for (int i = 0; i < InvCols.Length; i++) lv.Columns.Add(InvCols[i], InvWidth[i]);
        lv.DoubleClick += delegate
        {
            if (lv.SelectedItems.Count == 0) return;
            txtPc.Text = lv.SelectedItems[0].Text;
            f.Close();
            Find();
        };
        var btnCsv = MakeButton("Сохранить в CSV...", CAccent, Color.White);
        btnCsv.Location = new Point(16, 530); btnCsv.Size = new Size(176, 36); btnCsv.Anchor = AnchorBL;
        btnCsv.Click += delegate { SaveLvCsv(lv); };
        var lbl = MakeStatusLabel(new Point(204, 536), 960);
        f.Controls.AddRange(new Control[] { lvCard, btnCsv, lbl });

        var rows = new Dictionary<string, ListViewItem>(StringComparer.OrdinalIgnoreCase);
        lv.BeginUpdate();
        foreach (var nm in names)
        {
            var it = new ListViewItem(nm);
            for (int i = 1; i < InvCols.Length; i++) it.SubItems.Add(i == 1 ? "..." : "");
            lv.Items.Add(it); rows[nm] = it;
        }
        lv.EndUpdate();

        bool closing = false;
        int done = 0, changed = 0, bad = 0;
        var fresh = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        f.FormClosing += delegate { closing = true; };
        lbl.Text = "Опрашиваю 0 из " + names.Count + " ..." + (prevDate != null ? "   Прошлая инвентаризация: " + prevDate : "   Это первая инвентаризация группы"); lbl.ForeColor = CDim;

        RunLimited(names, 8, delegate { return closing; }, delegate(string nm)
        {
            string[] c = InvGather(nm);
            string[] old; bool hadPrev = prev.TryGetValue(nm, out old);
            var diffs = new List<string>();
            bool ok = c[1] == "онлайн";
            if (ok && hadPrev)
                foreach (int ix in InvWatch)
                    if (old[ix].Length > 0 && c[ix].Length > 0 && old[ix] != c[ix]) diffs.Add(InvCols[ix] + ": " + old[ix] + " → " + c[ix]);
            if (diffs.Count > 0) c[16] = string.Join("; ", diffs.ToArray());
            Color? col = null;
            if (!ok) col = CBad;
            else if (diffs.Count > 0) col = CWarn;
            else if (c[15].Length > 0 && c[15] != "активирован") col = CWarn;
            int curD, curBad, curChg;
            lock (fresh)
            {
                fresh[nm] = c;
                done++;
                if (!ok) bad++;
                if (diffs.Count > 0) changed++;
                curD = done; curBad = bad; curChg = changed;
            }
            try
            {
                if (!closing && f.IsHandleCreated)
                    f.BeginInvoke(new Action(delegate
                    {
                        var it = rows[nm];
                        for (int i = 1; i < c.Length; i++) it.SubItems[i].Text = c[i];
                        it.Tag = col;
                        lv.Invalidate(it.Bounds);
                        lbl.Text = "Опрошено " + curD + " из " + names.Count + "   ·   недоступно: " + curBad + "   ·   с изменениями: " + curChg +
                            (prevDate != null ? "   ·   сравнение с " + prevDate : "   ·   первая инвентаризация");
                        lbl.ForeColor = curBad > 0 ? CWarn : CDim;
                        if (curD >= names.Count)
                        {
                            try
                            {
                                var snap = new Dictionary<string, string[]>(prev, StringComparer.OrdinalIgnoreCase);
                                lock (fresh)
                                    foreach (var kv in fresh) if (kv.Value[1] == "онлайн") { var s = (string[])kv.Value.Clone(); s[16] = ""; s[1] = "онлайн"; snap[kv.Key] = s; }
                                Directory.CreateDirectory(Path.GetDirectoryName(InvFile(group)));
                                var sb = new StringBuilder();
                                foreach (var kv in snap) { var cl = new List<string>(); foreach (var x in kv.Value) cl.Add(Clean(x)); sb.AppendLine(string.Join("\t", cl.ToArray())); }
                                File.WriteAllText(InvFile(group), sb.ToString(), Encoding.UTF8);
                                lbl.Text += "   ·   снимок сохранён";
                            }
                            catch (Exception ex) { lbl.Text += "   ·   снимок не сохранён: " + ex.Message; }
                            Log("inventory", "-", group + ": " + names.Count + " ПК, недоступно " + curBad + ", изменений " + curChg);
                        }
                    }));
            }
            catch { }
        }, null);
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- отчёт по группе (CSV / HTML) ----------
    void ExportGroupReport(string group, List<string> names, Dictionary<string, Info> infos)
    {
        string safe = Regex.Replace(group, "[^\\w\\-]+", "_");
        using (var d = new SaveFileDialog { Title = "Отчёт по группе «" + group + "»", Filter = "HTML (*.html)|*.html|CSV (*.csv)|*.csv", FileName = "report-" + safe + "-" + DateTime.Now.ToString("yyyyMMdd") })
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            string[] head = { "ПК", "Статус", "IP", "ОС", "Пользователь", "ОЗУ своб./всего, ГБ", "Диск C: своб./всего, ГБ", "Аптайм, дней", "MAC", "Shadow", "Замечание", "Заметка" };
            var rows = new List<string[]>(); var sev = new List<int>();
            foreach (var nm in names)
            {
                Info i; infos.TryGetValue(nm, out i);
                string note = "", note2; notes.TryGetValue(nm.ToUpperInvariant(), out note2);
                int sv = 0;
                if (i == null) { rows.Add(new string[] { nm, "нет данных", "", "", "", "", "", "", "", "", "", note2 ?? "" }); sev.Add(2); continue; }
                if (!i.Up) { note = "офлайн (" + i.PingInfo + ")"; sv = 2; }
                else if (i.WmiError != null) { note = "нет доступа по WMI: " + i.WmiError; sv = 1; }
                else
                {
                    bool lowDisk = i.DiskTotalGb > 0 && i.DiskFreeGb / i.DiskTotalGb < 0.10;
                    bool longUp = i.Boot.HasValue && (DateTime.Now - i.Boot.Value).TotalDays > 30;
                    if (lowDisk) note = "мало места на диске"; if (longUp) note += (note.Length > 0 ? "; " : "") + "аптайм больше 30 дней";
                    sv = note.Length > 0 ? 1 : 0;
                }
                rows.Add(new string[] { nm, i.Up ? "онлайн" : "офлайн", i.Ip ?? "", i.Os ?? "", i.User ?? "",
                    i.RamTotalMb > 0 ? (i.RamFreeMb / 1024).ToString("0.0") + " / " + (i.RamTotalMb / 1024).ToString("0.0") : "",
                    i.DiskTotalGb > 0 ? i.DiskFreeGb.ToString("0") + " / " + i.DiskTotalGb.ToString("0") : "",
                    i.Boot.HasValue ? ((int)(DateTime.Now - i.Boot.Value).TotalDays).ToString() : "", i.Mac ?? "",
                    i.Shadow.HasValue ? i.Shadow.Value.ToString() : "", note, note2 ?? "" });
                sev.Add(sv);
            }
            try
            {
                var sb = new StringBuilder();
                if (Path.GetExtension(d.FileName).Equals(".csv", StringComparison.OrdinalIgnoreCase))
                {
                    sb.AppendLine(string.Join(";", head));
                    foreach (var r in rows) { var q = new string[r.Length]; for (int k = 0; k < r.Length; k++) q[k] = "\"" + r[k].Replace("\"", "\"\"") + "\""; sb.AppendLine(string.Join(";", q)); }
                }
                else
                {
                    sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Отчёт: " + WebUtility.HtmlEncode(group) + "</title><style>body{font-family:Segoe UI,Arial;margin:24px;color:#1b1f2a;background:#f4f6fa}h2{margin-bottom:4px}p{color:#666;margin-top:0}table{border-collapse:collapse;background:#fff;box-shadow:0 2px 8px rgba(0,0,0,.06);border-radius:8px;overflow:hidden}th,td{border:1px solid #e1e6f0;padding:8px 12px;font-size:13px;text-align:left}th{background:#eef2f9;font-weight:600}tr.w td{background:#fff8e6}tr.b td{background:#fdeaea}</style></head><body>");
                    sb.Append("<h2>Группа «" + WebUtility.HtmlEncode(group) + "»</h2><p>Сформировано " + DateTime.Now.ToString("dd.MM.yyyy HH:mm") + ", ПК: " + rows.Count + "</p><table><tr>");
                    foreach (var h in head) sb.Append("<th>" + WebUtility.HtmlEncode(h) + "</th>");
                    sb.Append("</tr>");
                    for (int k = 0; k < rows.Count; k++)
                    {
                        sb.Append("<tr" + (sev[k] == 2 ? " class=\"b\"" : (sev[k] == 1 ? " class=\"w\"" : "")) + ">");
                        foreach (var c in rows[k]) sb.Append("<td>" + WebUtility.HtmlEncode(c) + "</td>");
                        sb.Append("</tr>");
                    }
                    sb.Append("</table></body></html>");
                }
                File.WriteAllText(d.FileName, sb.ToString(), new UTF8Encoding(true));
                Log("report-group", "-", group + " -> " + Path.GetFileName(d.FileName));
                SetStatus("Отчёт сохранён: " + d.FileName, CGood);
            }
            catch (Exception ex) { SetStatus("Ошибка отчёта: " + ex.Message, CBad); }
        }
    }

    // ---------- поиск установленной программы по всей группе ПК ----------
    void ShowGroupAppSearch()
    {
        var groups = GroupNames();
        if (groups.Count == 0) { SetStatus("Сначала добавьте ПК в группы (или импортируйте из AD)", CWarn); return; }

        var f = MakeDlg("Поиск программы по группе ПК", 860, 560, 680, 420);
        var lApp = new Label { Text = "Название программы (часть имени, например: 1С, КриптоПро, Chrome, 7-Zip)", ForeColor = CDim, AutoSize = true, Location = new Point(16, 12), Font = fSmall };
        var txtApp = MakeSearch(new Point(16, 32), 450);
        txtApp.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        SetPlaceholder(txtApp, "Введите название программы...");

        var lGrp = new Label { Text = "Группа", ForeColor = CDim, AutoSize = true, Location = new Point(478, 12), Font = fSmall, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        var cbGrp = new ComboBox { Location = new Point(478, 32), Size = new Size(220, 28), DropDownStyle = ComboBoxStyle.DropDownList, BackColor = CField, ForeColor = CFg, FlatStyle = FlatStyle.Flat, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        cbGrp.Items.Add("Все ПК");
        foreach (var g in groups) cbGrp.Items.Add(g);
        cbGrp.SelectedIndex = 0;

        var btnGo = MakeButton("Искать", CAccent, Color.White);
        btnGo.Location = new Point(708, 30); btnGo.Size = new Size(136, 32); btnGo.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        var lv = MakeListView();
        var lvCard = WrapList(lv, new Point(16, 74), new Size(828, 396), AnchorAll);
        lv.Columns.Add("ПК", 160);
        lv.Columns.Add("Статус", 130);
        lv.Columns.Add("Найденная программа", 330);
        lv.Columns.Add("Версия", 180);

        var btnCsv = MakeButton("Сохранить в CSV...", CTool, CFg);
        btnCsv.Location = new Point(16, 482); btnCsv.Size = new Size(164, 36); btnCsv.Anchor = AnchorBL;
        btnCsv.Click += delegate { SaveLvCsv(lv); };
        var lbl = MakeStatusLabel(new Point(192, 488), 652);
        lbl.Text = "Выберите группу, введите название программы и нажмите Enter. Двойной клик открывает ПК.";
        f.Controls.AddRange(new Control[] { lApp, txtApp, lGrp, cbGrp, btnGo, lvCard, btnCsv, lbl });
        f.AcceptButton = btnGo;

        bool stop = false;
        f.FormClosing += delegate { stop = true; };
        lv.DoubleClick += delegate
        {
            if (lv.SelectedItems.Count == 0) return;
            txtPc.Text = lv.SelectedItems[0].Text;
            f.Close();
            Find();
        };

        btnGo.Click += delegate
        {
            string q = txtApp.Text.Trim();
            if (q.Length < 2) { lbl.Text = "Введите минимум 2 символа названия программы"; lbl.ForeColor = CWarn; return; }
            string grp = cbGrp.SelectedItem.ToString();
            bool allPcs = grp == "Все ПК";
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in pcs) if ((allPcs || p.Group == grp) && seen.Add(p.Name)) names.Add(p.Name);
            if (names.Count == 0) return;

            stop = false;
            btnGo.Enabled = false;
            var rows = new Dictionary<string, ListViewItem>(StringComparer.OrdinalIgnoreCase);
            lv.BeginUpdate(); lv.Items.Clear();
            foreach (var nm in names)
            {
                var it = new ListViewItem(nm);
                it.SubItems.Add("проверка..."); it.SubItems.Add(""); it.SubItems.Add("");
                lv.Items.Add(it); rows[nm] = it;
            }
            lv.EndUpdate();

            int done = 0, foundCnt = 0, missCnt = 0, errCnt = 0;
            object sync = new object();
            lbl.Text = "Проверяю 0 из " + names.Count + " ..."; lbl.ForeColor = CDim;

            RunLimited(names, 8, delegate { return stop; }, delegate(string nm)
            {
                string st = "", appName = "", ver = "";
                Color col = CDim;
                string ip, pi;
                if (!PingHost(nm, 1000, out ip, out pi))
                {
                    st = "Офлайн"; col = CBad;
                }
                else
                {
                    try
                    {
                        var matches = new List<AppEntry>();
                        foreach (var a in ListApps(nm))
                            if (a.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) matches.Add(a);
                        if (matches.Count > 0)
                        {
                            st = "Установлено";
                            col = CGood;
                            var nms = new List<string>();
                            var vers = new List<string>();
                            foreach (var m in matches)
                            {
                                nms.Add(m.Name);
                                if (!string.IsNullOrEmpty(m.Version)) vers.Add(m.Version);
                            }
                            appName = string.Join("; ", nms.ToArray());
                            ver = string.Join("; ", vers.ToArray());
                        }
                        else { st = "Не найдено"; col = CWarn; }
                    }
                    catch (Exception ex) { st = "Ошибка WMI"; appName = ShortErr(ex); col = CBad; }
                }

                int cD, cF, cM, cE;
                lock (sync)
                {
                    done++;
                    if (col == CGood) foundCnt++;
                    else if (col == CWarn) missCnt++;
                    else errCnt++;
                    cD = done; cF = foundCnt; cM = missCnt; cE = errCnt;
                }
                try
                {
                    if (!stop && !f.IsDisposed && f.IsHandleCreated)
                        f.BeginInvoke(new Action(delegate
                        {
                            var it = rows[nm];
                            it.SubItems[1].Text = st;
                            it.SubItems[2].Text = appName;
                            it.SubItems[3].Text = ver;
                            it.Tag = col;
                            lv.Invalidate(it.Bounds);
                            lbl.Text = "Проверено " + cD + " из " + names.Count + "   ·   установлено: " + cF + "   нет: " + cM + "   офлайн/ошибки: " + cE;
                            lbl.ForeColor = cD >= names.Count ? (cM > 0 ? CWarn : CGood) : CDim;
                            if (cD >= names.Count)
                            {
                                btnGo.Enabled = true;
                                Log("group-app-search", "-", grp + " / " + q + ": found=" + cF + " miss=" + cM + " err=" + cE);
                            }
                        }));
                }
                catch { }
            }, null);
        };

        f.Shown += delegate { txtApp.Focus(); };
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- массовый мониторинг температур ЦП/дисков и SMART ----------
    void ShowGroupTemps(string initialGroup)
    {
        var groups = GroupNames();
        if (pcs.Count == 0) { SetStatus("Сначала добавьте ПК в список (или импортируйте из AD)", CWarn); return; }

        var f = MakeDlg("Мониторинг температур и SMART", 920, 560, 720, 420);
        var lGrp = new Label { Text = "Область проверки", ForeColor = CDim, AutoSize = true, Location = new Point(16, 12), Font = fSmall };
        var cbGrp = new ComboBox { Location = new Point(16, 32), Size = new Size(260, 28), DropDownStyle = ComboBoxStyle.DropDownList, BackColor = CField, ForeColor = CFg, FlatStyle = FlatStyle.Flat };
        cbGrp.Items.Add("Все ПК");
        foreach (var g in groups) cbGrp.Items.Add(g);
        if (!string.IsNullOrEmpty(initialGroup) && cbGrp.Items.Contains(initialGroup)) cbGrp.SelectedItem = initialGroup;
        else cbGrp.SelectedIndex = 0;

        var btnRef = MakeButton("Обновить", CAccent, Color.White);
        btnRef.Location = new Point(286, 30); btnRef.Size = new Size(124, 32);
        var btnLhm = MakeButton("Датчики (LHM)...", CTool, CFg);
        btnLhm.Location = new Point(418, 30); btnLhm.Size = new Size(148, 32);
        var btnCsv = MakeButton("Сохранить в CSV...", CTool, CFg);
        btnCsv.Location = new Point(574, 30); btnCsv.Size = new Size(156, 32);

        var lv = MakeListView();
        var lvCard = WrapList(lv, new Point(16, 74), new Size(888, 434), AnchorAll);
        lv.Columns.Add("ПК", 155);
        lv.Columns.Add("Статус", 90);
        lv.Columns.Add("ЦП, °C", 85);
        lv.Columns.Add("Источник ЦП", 155);
        lv.Columns.Add("Диск, °C", 85);
        lv.Columns.Add("SMART", 175);
        lv.Columns.Add("Нагрузка ЦП", 115);

        var lbl = MakeStatusLabel(new Point(16, 520), 888);
        f.Controls.AddRange(new Control[] { lGrp, cbGrp, btnRef, btnLhm, btnCsv, lvCard, lbl });

        btnCsv.Click += delegate { SaveLvCsv(lv); };
        btnLhm.Click += delegate { ShowDeploySensors(); };
        lv.DoubleClick += delegate
        {
            if (lv.SelectedItems.Count == 0) return;
            txtPc.Text = lv.SelectedItems[0].Text;
            f.Close();
            Find();
        };

        bool stop = false;
        f.FormClosing += delegate { stop = true; };

        Action run = delegate
        {
            string grp = cbGrp.SelectedItem != null ? cbGrp.SelectedItem.ToString() : "Все ПК";
            bool allPcs = grp == "Все ПК";
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in pcs) if ((allPcs || p.Group == grp) && seen.Add(p.Name)) names.Add(p.Name);
            if (names.Count == 0) return;

            stop = false;
            btnRef.Enabled = false;
            var rows = new Dictionary<string, ListViewItem>(StringComparer.OrdinalIgnoreCase);
            lv.BeginUpdate(); lv.Items.Clear();
            foreach (var nm in names)
            {
                var it = new ListViewItem(nm);
                it.SubItems.Add("..."); it.SubItems.Add(""); it.SubItems.Add(""); it.SubItems.Add(""); it.SubItems.Add(""); it.SubItems.Add("");
                lv.Items.Add(it); rows[nm] = it;
            }
            lv.EndUpdate();

            int done = 0, hotCnt = 0, warnCnt = 0, noSens = 0, offCnt = 0;
            object sync = new object();
            lbl.Text = "Опрашиваю 0 из " + names.Count + " ..."; lbl.ForeColor = CDim;

            RunLimited(names, 10, delegate { return stop; }, delegate(string nm)
            {
                string st = "Офлайн", cpuT = "", cpuSrc = "", dskT = "", smart = "", cpuLoad = "";
                Color col = CDim;
                string ip, pi;
                if (PingHost(nm, 1000, out ip, out pi))
                {
                    st = "Онлайн";
                    try
                    {
                        var sc = Scope(nm, @"root\cimv2");
                        sc.Connect();

                        string src;
                        double? ct = ReadCpuTemp(nm, sc, out src);
                        if (ct.HasValue) { cpuT = ct.Value.ToString("0.0"); cpuSrc = src ?? ""; }
                        else { cpuT = "—"; cpuSrc = string.IsNullOrEmpty(src) ? "нет датчика" : src; }

                        int sev; int? maxDT;
                        string dh = ReadDiskHealthSummary(nm, sc, out sev, out maxDT);
                        dskT = maxDT.HasValue ? maxDT.Value.ToString() : "—";
                        smart = dh ?? "—";

                        try
                        {
                            int sum = 0, cnt = 0;
                            WmiEach(sc, "SELECT LoadPercentage FROM Win32_Processor", delegate(ManagementObject o)
                            {
                                if (o["LoadPercentage"] != null) { sum += Convert.ToInt32(o["LoadPercentage"]); cnt++; }
                            });
                            if (cnt > 0) cpuLoad = (sum / cnt) + "%";
                        }
                        catch { }

                        bool isHot = (ct.HasValue && ct.Value >= 85) || (maxDT.HasValue && maxDT.Value >= 55) || sev == 2;
                        bool isWarn = (ct.HasValue && ct.Value >= 70) || (maxDT.HasValue && maxDT.Value >= 48) || sev == 1;
                        if (isHot) col = CBad;
                        else if (isWarn) col = CWarn;
                        else if (ct.HasValue || maxDT.HasValue) col = CGood;
                        else col = CDim;
                    }
                    catch (Exception ex) { st = "Нет WMI"; smart = ShortErr(ex); col = CBad; }
                }

                int cD, cHot, cWarn, cNo, cOff;
                lock (sync)
                {
                    done++;
                    if (st == "Офлайн" || st == "Нет WMI") offCnt++;
                    else if (col == CBad) hotCnt++;
                    else if (col == CWarn) warnCnt++;
                    else if (cpuT == "—") noSens++;
                    cD = done; cHot = hotCnt; cWarn = warnCnt; cNo = noSens; cOff = offCnt;
                }
                try
                {
                    if (!stop && !f.IsDisposed && f.IsHandleCreated)
                        f.BeginInvoke(new Action(delegate
                        {
                            var it = rows[nm];
                            it.SubItems[1].Text = st;
                            it.SubItems[2].Text = cpuT;
                            it.SubItems[3].Text = cpuSrc;
                            it.SubItems[4].Text = dskT;
                            it.SubItems[5].Text = smart;
                            it.SubItems[6].Text = cpuLoad;
                            it.Tag = col;
                            lv.Invalidate(it.Bounds);
                            lbl.Text = "Проверено " + cD + " из " + names.Count +
                                "   ·   перегрев/ошибки: " + cHot +
                                "   ·   повышенная: " + cWarn +
                                "   ·   без датчика: " + cNo +
                                "   ·   офлайн: " + cOff;
                            lbl.ForeColor = cHot > 0 ? CBad : (cWarn > 0 ? CWarn : (cD >= names.Count ? CGood : CDim));
                            if (cD >= names.Count)
                            {
                                btnRef.Enabled = true;
                                Log("group-temps", "-", grp + ": hot=" + cHot + " warn=" + cWarn + " noSens=" + cNo + " off=" + cOff);
                            }
                        }));
                }
                catch { }
            }, null);
        };

        btnRef.Click += delegate { run(); };
        cbGrp.SelectedIndexChanged += delegate { if (btnRef.Enabled) run(); };
        f.Shown += delegate { run(); };
        f.ShowDialog(this);
        f.Dispose();
    }
}
