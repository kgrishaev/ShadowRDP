using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.Drawing;
using System.IO;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

class ScriptEntry
{
    public string Name, Command;
}

partial class MainForm
{
    static string ScriptsFile { get { return Path.Combine(Dir, "scripts.txt"); } }

    // ---------- 1. Копирование сводки ПК для тикетов HelpDesk ----------
    string lastInfoPc;
    Info lastInfo;

    string FormatPcSummary(string pc, Info i)
    {
        var sb = new StringBuilder();
        sb.AppendLine("ПК: " + pc + (i.Up ? " (онлайн, " + (i.Ip ?? "-") + ", " + i.PingInfo + ")" : " (офлайн: " + i.PingInfo + ")"));
        if (!string.IsNullOrEmpty(i.Os)) sb.AppendLine("ОС: " + i.Os + (i.Build > 0 ? " (сборка " + i.Build + ")" : ""));
        if (!string.IsNullOrEmpty(i.User)) sb.AppendLine("Пользователь: " + i.User);
        if (i.Boot.HasValue) sb.AppendLine("Аптайм: " + Uptime(i.Boot.Value) + " (с " + i.Boot.Value.ToString("dd.MM.yyyy HH:mm") + ")");
        if (i.Cpu >= 0 || i.CpuTemp.HasValue)
            sb.AppendLine("CPU: " + (i.Cpu >= 0 ? i.Cpu + "%" : "-") + (i.CpuTemp.HasValue ? " (" + i.CpuTemp.Value.ToString("0") + " °C)" : ""));
        if (i.RamTotalMb > 0) sb.AppendLine("RAM: занято " + ((i.RamTotalMb - i.RamFreeMb) / 1024.0).ToString("0.0") + " / " + (i.RamTotalMb / 1024.0).ToString("0.0") + " ГБ");
        if (i.DiskTotalGb > 0) sb.AppendLine("Диск C:: свободно " + i.DiskFreeGb.ToString("0") + " из " + i.DiskTotalGb.ToString("0") + " ГБ");
        if (!string.IsNullOrEmpty(i.DiskHealth)) sb.AppendLine("Состояние дисков: " + i.DiskHealth);
        if (!string.IsNullOrEmpty(i.Mac)) sb.AppendLine("MAC: " + i.Mac);
        sb.AppendLine("RDP 3389: " + (i.Port ? "доступен" : "закрыт") + " | WMI: " + (i.WmiError == null ? "OK" : i.WmiError));
        if (i.Shadow.HasValue) sb.AppendLine("Политика Shadow: " + i.Shadow.Value);
        string note;
        if (notes.TryGetValue(pc.ToUpperInvariant(), out note) && note.Length > 0) sb.AppendLine("Заметка: " + note);
        return sb.ToString().TrimEnd();
    }

    void CopyPcSummary()
    {
        if (lastInfo == null || string.IsNullOrEmpty(lastInfoPc))
        {
            SetStatus("Сначала нажмите «Найти», чтобы собрать информацию о ПК", CWarn);
            return;
        }
        try
        {
            Clipboard.SetText(FormatPcSummary(lastInfoPc, lastInfo));
            SetStatus("Сводка по " + lastInfoPc + " скопирована в буфер обмена", CGood);
            if (btnCopyInfo != null)
            {
                btnCopyInfo.Text = "✓ Скопировано";
                var t = new System.Windows.Forms.Timer { Interval = 1600 };
                t.Tick += delegate { t.Stop(); t.Dispose(); if (!IsDisposed && btnCopyInfo != null) btnCopyInfo.Text = "Копировать"; };
                t.Start();
            }
        }
        catch (Exception ex) { SetStatus("Не удалось скопировать: " + ex.Message, CBad); }
    }

    // ---------- 2. Карточка пользователя Active Directory ----------
    static string EscapeLdap(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Replace("\\", "\\5c").Replace("*", "\\2a").Replace("(", "\\28").Replace(")", "\\29").Replace("\0", "\\00");
    }

    static long ReadAdLargeInt(SearchResult r, string prop)
    {
        if (!r.Properties.Contains(prop) || r.Properties[prop].Count == 0) return 0;
        try { return Convert.ToInt64(r.Properties[prop][0]); } catch { return 0; }
    }

    static string ReadAdStr(SearchResult r, string prop)
    {
        if (!r.Properties.Contains(prop) || r.Properties[prop].Count == 0) return "";
        return Convert.ToString(r.Properties[prop][0]) ?? "";
    }

    static string CnOf(string dn)
    {
        var m = Regex.Match(dn ?? "", @"^CN=([^,]+)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Replace("\\,", ",") : dn;
    }

    string GuessCurrentUser()
    {
        if (list != null && list.SelectedItems.Count > 0)
        {
            string u = list.SelectedItems[0].SubItems[1].Text.Trim();
            if (u.Length > 0) return u;
        }
        if (lastInfo != null && !string.IsNullOrEmpty(lastInfo.User))
        {
            string u = lastInfo.User.Trim();
            int bs = u.LastIndexOf('\\');
            return bs >= 0 ? u.Substring(bs + 1) : u;
        }
        return "";
    }

    void ShowAdUser()
    {
        var f = MakeDlg("Карточка пользователя Active Directory", 760, 600, 620, 460);
        var lblS = new Label { Text = "Логин (sAMAccountName), UPN или часть ФИО", ForeColor = CDim, AutoSize = true, Location = new Point(16, 12), Font = fSmall };
        var txt = MakeSearch(new Point(16, 32), 606);
        SetPlaceholder(txt, "Например: ivanov или Иванов");
        txt.Text = GuessCurrentUser();
        var btnFindAd = MakeButton("Найти", CAccent, Color.White);
        btnFindAd.Location = new Point(630, 30); btnFindAd.Size = new Size(114, 32); btnFindAd.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        var lv = MakeListView(false);
        var lvCard = WrapList(lv, new Point(16, 72), new Size(728, 424), AnchorAll);
        lv.Columns.Add("Поле", 210); lv.Columns.Add("Значение", 500);

        var btnUnlock = MakeButton("Разблокировать", CGoodBtn, Color.White);
        btnUnlock.Location = new Point(16, 508); btnUnlock.Size = new Size(164, 36); btnUnlock.Anchor = AnchorBL;
        btnUnlock.Enabled = false;
        var btnMustChg = MakeButton("Смена пароля при входе", CTool, CFg);
        btnMustChg.Location = new Point(188, 508); btnMustChg.Size = new Size(196, 36); btnMustChg.Anchor = AnchorBL;
        btnMustChg.Enabled = false;
        var btnCopy = MakeButton("Копировать карточку", CTool, CFg);
        btnCopy.Location = new Point(392, 508); btnCopy.Size = new Size(176, 36); btnCopy.Anchor = AnchorBL;
        btnCopy.Enabled = false;
        var lbl = MakeStatusLabel(new Point(16, 558), 728);
        lbl.Text = "Введите логин или ФИО и нажмите Enter";
        f.Controls.AddRange(new Control[] { lblS, txt, btnFindAd, lvCard, btnUnlock, btnMustChg, btnCopy, lbl });
        f.AcceptButton = btnFindAd;

        string currentDn = null;
        string currentSam = null;
        string currentSummary = "";

        Action load = delegate
        {
            string q = txt.Text.Trim();
            if (q.Length == 0) { lbl.Text = "Введите логин или часть ФИО"; lbl.ForeColor = CWarn; return; }
            int bs = q.LastIndexOf('\\');
            if (bs >= 0) q = q.Substring(bs + 1);
            btnFindAd.Enabled = false; btnUnlock.Enabled = false; btnMustChg.Enabled = false; btnCopy.Enabled = false;
            lbl.Text = "Ищу в Active Directory ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                var rows = new List<object[]>(); // { field, val, Color? }
                string err = null, dn = null, sam = null;
                bool isLocked = false;
                var summary = new StringBuilder();
                try
                {
                    string rootPath;
                    using (var rootDse = CreateDirectoryEntry("LDAP://RootDSE"))
                        rootPath = "LDAP://" + Convert.ToString(rootDse.Properties["defaultNamingContext"][0]);
                    string esc = EscapeLdap(q);
                    using (var root = CreateDirectoryEntry(rootPath))
                    using (var ds = new DirectorySearcher(root))
                    {
                        ds.Filter = "(&(objectCategory=person)(objectClass=user)(|(sAMAccountName=" + esc + ")(userPrincipalName=" + esc + ")(displayName=*" + esc + "*)))";
                        ds.PropertiesToLoad.AddRange(new string[] {
                            "distinguishedName", "sAMAccountName", "displayName", "userPrincipalName",
                            "mail", "telephoneNumber", "department", "title", "company",
                            "userAccountControl", "lockoutTime", "pwdLastSet", "lastLogonTimestamp", "memberOf"
                        });
                        SearchResult sr = null;
                        using (var all = ds.FindAll())
                        {
                            // Предпочитаем точное совпадение по sAMAccountName
                            foreach (SearchResult item in all)
                            {
                                if (sr == null) sr = item;
                                if (string.Equals(ReadAdStr(item, "sAMAccountName"), q, StringComparison.OrdinalIgnoreCase)) { sr = item; break; }
                            }
                        }
                        if (sr == null) { err = "Пользователь «" + q + "» не найден в Active Directory"; }
                        else
                        {
                            dn = ReadAdStr(sr, "distinguishedName");
                            sam = ReadAdStr(sr, "sAMAccountName");
                            string disp = ReadAdStr(sr, "displayName");
                            string upn = ReadAdStr(sr, "userPrincipalName");
                            string mail = ReadAdStr(sr, "mail");
                            string phone = ReadAdStr(sr, "telephoneNumber");
                            string dept = ReadAdStr(sr, "department");
                            string title = ReadAdStr(sr, "title");
                            int uac = sr.Properties.Contains("userAccountControl") && sr.Properties["userAccountControl"].Count > 0
                                ? Convert.ToInt32(sr.Properties["userAccountControl"][0]) : 0;
                            bool disabled = (uac & 2) != 0;
                            bool pwdNeverExp = (uac & 0x10000) != 0;
                            long lockTime = ReadAdLargeInt(sr, "lockoutTime");
                            isLocked = lockTime > 0;
                            long pwdLast = ReadAdLargeInt(sr, "pwdLastSet");
                            long lastLogon = ReadAdLargeInt(sr, "lastLogonTimestamp");

                            Action<string, string, Color?> add = delegate(string k, string v, Color? col)
                            {
                                rows.Add(new object[] { k, v, col });
                                if (v.Length > 0 && k != "УЧЁТНАЯ ЗАПИСЬ" && k != "ГРУППЫ AD") summary.AppendLine(k + ": " + v);
                            };

                            add("УЧЁТНАЯ ЗАПИСЬ", "", CAccent);
                            add("ФИО", disp.Length > 0 ? disp : sam, null);
                            add("Логин", sam + (upn.Length > 0 ? "  (" + upn + ")" : ""), null);
                            add("Состояние", disabled ? "ОТКЛЮЧЕНА" : (isLocked ? "ЗАБЛОКИРОВАНА (с " + DateTime.FromFileTime(lockTime).ToString("dd.MM.yyyy HH:mm") + ")" : "Активна"),
                                disabled || isLocked ? (Color?)CBad : CGood);
                            if (dept.Length > 0) add("Отдел", dept, null);
                            if (title.Length > 0) add("Должность", title, null);
                            if (mail.Length > 0) add("Email", mail, null);
                            if (phone.Length > 0) add("Телефон", phone, null);

                            string pwdTxt;
                            Color? pwdCol = null;
                            if (pwdLast == 0) { pwdTxt = "Требуется смена при следующем входе"; pwdCol = CWarn; }
                            else
                            {
                                DateTime pDt = DateTime.FromFileTime(pwdLast);
                                int days = (int)(DateTime.Now - pDt).TotalDays;
                                pwdTxt = pDt.ToString("dd.MM.yyyy HH:mm") + " (" + days + " дн назад)" + (pwdNeverExp ? " · бессрочный" : "");
                            }
                            add("Пароль изменён", pwdTxt, pwdCol);

                            if (lastLogon > 0)
                            {
                                DateTime lDt = DateTime.FromFileTime(lastLogon);
                                add("Последний вход (AD)", lDt.ToString("dd.MM.yyyy HH:mm") + " (" + Ago(lDt) + ")", null);
                            }
                            add("OU / путь", OuOf(dn), CDim);

                            var groups = new List<string>();
                            if (sr.Properties.Contains("memberOf"))
                                foreach (object g in sr.Properties["memberOf"]) groups.Add(CnOf(Convert.ToString(g)));
                            groups.Sort(StringComparer.OrdinalIgnoreCase);
                            add("ГРУППЫ AD (" + groups.Count + ")", "", CAccent);
                            if (groups.Count == 0) add("Группы", "только основная группа (Domain Users)", CDim);
                            else foreach (var g in groups) add("Группа", g, null);
                        }
                    }
                }
                catch (Exception ex)
                {
                    err = ex.Message.Trim().Replace("\r", " ").Replace("\n", " ");
                    if (ex is System.Runtime.InteropServices.COMException)
                        err = "Active Directory недоступна (ПК не в домене или нет связи с контроллером): " + err;
                }
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        btnFindAd.Enabled = true;
                        currentDn = dn;
                        currentSam = sam;
                        currentSummary = summary.ToString().TrimEnd();
                        lv.BeginUpdate();
                        lv.Items.Clear();
                        foreach (var r in rows)
                        {
                            var it = new ListViewItem((string)r[0]);
                            it.SubItems.Add((string)r[1]);
                            if (r[2] != null) it.Tag = (Color)r[2];
                            lv.Items.Add(it);
                        }
                        lv.EndUpdate();
                        if (err != null) { lbl.Text = err; lbl.ForeColor = CBad; }
                        else
                        {
                            lbl.Text = "Найден пользователь: " + sam + (isLocked ? " — учётная запись заблокирована!" : "");
                            lbl.ForeColor = isLocked ? CWarn : CGood;
                            btnUnlock.Enabled = true;
                            btnMustChg.Enabled = true;
                            btnCopy.Enabled = true;
                        }
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };

        Action<string, string, Action<DirectoryEntry>> modifyAd = delegate(string logKind, string okMsg, Action<DirectoryEntry> fn)
        {
            if (string.IsNullOrEmpty(currentDn)) return;
            string dnCopy = currentDn, samCopy = currentSam;
            btnUnlock.Enabled = false; btnMustChg.Enabled = false; lbl.Text = "Применяю в AD ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                string err = "";
                try
                {
                    using (var de = CreateDirectoryEntry("LDAP://" + dnCopy))
                    {
                        fn(de);
                        de.CommitChanges();
                    }
                }
                catch (Exception ex) { err = ShortErr(ex); }
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        Log(logKind, "-", samCopy + (err.Length > 0 ? " ERR " + err : " ok"));
                        if (err.Length > 0)
                        {
                            lbl.Text = "Ошибка AD: " + err; lbl.ForeColor = CBad;
                            btnUnlock.Enabled = true; btnMustChg.Enabled = true;
                        }
                        else
                        {
                            lbl.Text = okMsg; lbl.ForeColor = CGood;
                            load();
                        }
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };

        btnFindAd.Click += delegate { load(); };
        btnUnlock.Click += delegate
        {
            if (string.IsNullOrEmpty(currentSam)) return;
            if (MessageBox.Show(f, "Разблокировать учётную запись «" + currentSam + "» в Active Directory?", "Подтверждение",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            modifyAd("ad-unlock", "Учётная запись " + currentSam + " разблокирована", delegate(DirectoryEntry de) { de.Properties["lockoutTime"].Value = 0; });
        };
        btnMustChg.Click += delegate
        {
            if (string.IsNullOrEmpty(currentSam)) return;
            if (MessageBox.Show(f, "Потребовать от пользователя «" + currentSam + "» смену пароля при следующем входе?", "Подтверждение",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            modifyAd("ad-pwd-must-change", "Установлена обязательная смена пароля для " + currentSam, delegate(DirectoryEntry de) { de.Properties["pwdLastSet"].Value = 0; });
        };
        btnCopy.Click += delegate
        {
            if (currentSummary.Length == 0) return;
            try { Clipboard.SetText(currentSummary); lbl.Text = "Карточка скопирована в буфер обмена"; lbl.ForeColor = CGood; } catch { }
        };
        f.Shown += delegate { txt.Focus(); if (txt.Text.Trim().Length > 0) load(); };
        f.ShowDialog(this);
        f.Dispose();
    }

    // ---------- 3. Редактор файла hosts на удалённом ПК ----------
    void ShowHosts()
    {
        string pc = GetPc(); if (pc == null) return;
        string uncHosts = Unc(pc, @"C:\Windows\System32\drivers\etc\hosts");
        string uncBak = uncHosts + ".bak";

        var f = MakeDlg("Редактор hosts: " + pc, 780, 560, 600, 400);
        var info = new Label { Text = "Файл: " + uncHosts + "   (перед сохранением создаётся резервная копия hosts.bak)", ForeColor = CDim, Font = fSmall, AutoSize = false, Size = new Size(748, 22), Location = new Point(16, 12), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
        var card = new CardPanel { Location = new Point(16, 40), Size = new Size(748, 424), Padding = new Padding(8), Anchor = AnchorAll };
        var box = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            AcceptsReturn = true,
            AcceptsTab = true,
            BorderStyle = BorderStyle.None,
            BackColor = CPanel,
            ForeColor = CFg,
            Font = fMono
        };
        card.Controls.Add(box);

        var btnSave = MakeButton("Сохранить", CGoodBtn, Color.White);
        btnSave.Location = new Point(16, 476); btnSave.Size = new Size(136, 36); btnSave.Anchor = AnchorBL;
        var btnReload = MakeButton("Перечитать", CTool, CFg);
        btnReload.Location = new Point(160, 476); btnReload.Size = new Size(124, 36); btnReload.Anchor = AnchorBL;
        var btnRestore = MakeButton("Восстановить из .bak", CTool, CFg);
        btnRestore.Location = new Point(292, 476); btnRestore.Size = new Size(176, 36); btnRestore.Anchor = AnchorBL;
        btnRestore.Enabled = false;
        var lbl = MakeStatusLabel(new Point(16, 524), 748);
        var btns = new Button[] { btnSave, btnReload, btnRestore };
        f.Controls.AddRange(new Control[] { info, card, btnSave, btnReload, btnRestore, lbl });

        Action load = delegate
        {
            foreach (var b in btns) b.Enabled = false;
            lbl.Text = "Читаю hosts с " + pc + " ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                string content = null, err = null;
                bool hasBak = false;
                try
                {
                    EnsureConn(pc);
                    byte[] bytes = File.ReadAllBytes(uncHosts);
                    try { content = new UTF8Encoding(false, true).GetString(bytes); }
                    catch { content = Encoding.GetEncoding(1251).GetString(bytes); }
                    hasBak = File.Exists(uncBak);
                }
                catch (Exception ex) { err = ShortErr(ex); }
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        if (err != null) { lbl.Text = "Ошибка чтения: " + err; lbl.ForeColor = CBad; btnReload.Enabled = true; }
                        else
                        {
                            box.Text = content.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
                            box.SelectionStart = box.TextLength;
                            lbl.Text = "Загружено (" + box.Lines.Length + " строк)" + (hasBak ? "   ·   есть резервная копия hosts.bak" : "");
                            lbl.ForeColor = CDim;
                            btnSave.Enabled = true; btnReload.Enabled = true; btnRestore.Enabled = hasBak;
                        }
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };

        btnReload.Click += delegate { load(); };
        btnSave.Click += delegate
        {
            if (MessageBox.Show(f, "Сохранить изменения в файле hosts на " + pc + "?", "Подтверждение",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string text = box.Text;
            foreach (var b in btns) b.Enabled = false;
            lbl.Text = "Сохраняю ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                string err = "";
                try
                {
                    EnsureConn(pc);
                    if (File.Exists(uncHosts))
                    {
                        var attrs = File.GetAttributes(uncHosts);
                        if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(uncHosts, attrs & ~FileAttributes.ReadOnly);
                        File.Copy(uncHosts, uncBak, true);
                    }
                    File.WriteAllText(uncHosts, text, new UTF8Encoding(false));
                }
                catch (Exception ex) { err = ShortErr(ex); }
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        Log("hosts-save", pc, err.Length > 0 ? "ERR " + err : "ok");
                        if (err.Length > 0) { lbl.Text = "Ошибка сохранения: " + err; lbl.ForeColor = CBad; }
                        else { lbl.Text = "Сохранено (бэкап: hosts.bak)"; lbl.ForeColor = CGood; }
                        btnSave.Enabled = true; btnReload.Enabled = true; btnRestore.Enabled = true;
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };
        btnRestore.Click += delegate
        {
            if (MessageBox.Show(f, "Восстановить файл hosts на " + pc + " из резервной копии hosts.bak?", "Подтверждение",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            foreach (var b in btns) b.Enabled = false;
            lbl.Text = "Восстанавливаю из hosts.bak ..."; lbl.ForeColor = CDim;
            new Thread(delegate()
            {
                string err = "";
                try
                {
                    EnsureConn(pc);
                    if (File.Exists(uncHosts))
                    {
                        var attrs = File.GetAttributes(uncHosts);
                        if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(uncHosts, attrs & ~FileAttributes.ReadOnly);
                    }
                    File.Copy(uncBak, uncHosts, true);
                }
                catch (Exception ex) { err = ShortErr(ex); }
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        Log("hosts-restore", pc, err.Length > 0 ? "ERR " + err : "ok");
                        if (err.Length > 0) { lbl.Text = "Ошибка восстановления: " + err; lbl.ForeColor = CBad; foreach (var b in btns) b.Enabled = true; }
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

    // ---------- 4. Библиотека быстрых скриптов / команд ----------
    static List<ScriptEntry> LoadScripts()
    {
        var list = new List<ScriptEntry>();
        try
        {
            if (File.Exists(ScriptsFile))
            {
                foreach (var l in File.ReadAllLines(ScriptsFile, Encoding.UTF8))
                {
                    int i = l.IndexOf('|');
                    if (i > 0) list.Add(new ScriptEntry { Name = l.Substring(0, i).Trim(), Command = l.Substring(i + 1).Trim() });
                }
            }
        }
        catch { }
        if (list.Count == 0)
        {
            list.Add(new ScriptEntry { Name = "Сбросить кэш DNS", Command = "ipconfig /flushdns" });
            list.Add(new ScriptEntry { Name = "Обновить групповые политики (gpupdate)", Command = "gpupdate /force" });
            list.Add(new ScriptEntry { Name = "Синхронизировать время (w32tm)", Command = "w32tm /resync /force" });
            list.Add(new ScriptEntry { Name = "Перезапустить Проводник (Explorer)", Command = "taskkill /f /im explorer.exe & start explorer.exe" });
            list.Add(new ScriptEntry { Name = "Перезапустить службу печати и очистить спулер", Command = "net stop spooler & del /q /f %SystemRoot%\\System32\\spool\\PRINTERS\\*.* & net start spooler" });
            list.Add(new ScriptEntry { Name = "Статус Windows Defender (кратко)", Command = "powershell -NoProfile -Command \"Get-MpComputerStatus | Select AntivirusEnabled,RealTimeProtectionEnabled,AntivirusSignatureLastUpdated | Format-List\"" });
            list.Add(new ScriptEntry { Name = "Статус BitLocker на дисках", Command = "manage-bde -status" });
            list.Add(new ScriptEntry { Name = "Проверка системных файлов (sfc /verifyonly)", Command = "sfc /verifyonly" });
            SaveScripts(list);
        }
        return list;
    }

    static void SaveScripts(List<ScriptEntry> list)
    {
        try
        {
            var lines = new List<string>(list.Count);
            foreach (var s in list) lines.Add(s.Name.Replace("|", " ") + "|" + s.Command.Replace("\r", " ").Replace("\n", " "));
            WriteAllLinesAtomic(ScriptsFile, lines.ToArray());
        }
        catch { }
    }

    // Запуск команды на удалённом ПК через временный .cmd-файл (безопасно для скобок, кавычек и пайплайнов)
    static string RemoteCmdWithOutput(string pc, string cmd, int waitMs, out string output)
    {
        output = "";
        string id = "srdp_" + Guid.NewGuid().ToString("N").Substring(0, 10);
        string localCmd = @"C:\Windows\Temp\" + id + ".cmd";
        string localOut = @"C:\Windows\Temp\" + id + ".txt";
        string uncCmd = Unc(pc, localCmd);
        string uncOut = Unc(pc, localOut);
        bool finished = false;
        try
        {
            string cerr = EnsureConn(pc);
            if (cerr.Length > 0) return cerr;
            var oem = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            File.WriteAllText(uncCmd, "@echo off\r\n" + cmd + "\r\n", oem);
            uint pid = 0;
            var sc = Scope(pc, @"root\cimv2");
            sc.Connect();
            using (var mc = new ManagementClass(sc, new ManagementPath("Win32_Process"), null))
            using (var p = mc.GetMethodParameters("Create"))
            {
                p["CommandLine"] = "cmd.exe /c \"\"" + localCmd + "\" > \"" + localOut + "\" 2>&1\"";
                using (var r = mc.InvokeMethod("Create", p, null))
                {
                    uint rv = Convert.ToUInt32(r["ReturnValue"]);
                    if (rv != 0) return "Win32_Process.Create вернул код " + rv;
                    pid = Convert.ToUInt32(r["ProcessId"] ?? 0);
                }
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (pid != 0 && sw.ElapsedMilliseconds < waitMs)
            {
                bool alive = false;
                WmiEach(sc, "SELECT ProcessId FROM Win32_Process WHERE ProcessId=" + pid, delegate(ManagementObject o) { alive = true; return false; });
                if (!alive) { finished = true; break; }
                Thread.Sleep(500);
            }
            if (pid == 0) finished = true;
            if (File.Exists(uncOut))
            {
                byte[] bytes = File.ReadAllBytes(uncOut);
                output = oem.GetString(bytes).Trim();
            }
            if (!finished && sw.ElapsedMilliseconds >= waitMs)
            {
                return "команда запущена и всё ещё выполняется (превышено ожидание " + (waitMs / 1000) + " с)";
            }
            return "";
        }
        catch (Exception ex) { return ShortErr(ex); }
        finally
        {
            if (finished)
            {
                try { if (File.Exists(uncOut)) File.Delete(uncOut); } catch { }
                try { if (File.Exists(uncCmd)) File.Delete(uncCmd); } catch { }
            }
        }
    }

    void ShowScripts()
    {
        var scripts = LoadScripts();
        string curPc = txtPc.Text.Trim();
        var f = MakeDlg("Быстрые скрипты и команды", 920, 620, 720, 460);

        var lblL = new Label { Text = "Сохранённые команды (двойной клик — редактировать)", ForeColor = CDim, AutoSize = true, Location = new Point(16, 12), Font = fSmall };
        var lv = MakeListView();
        var lvCard = WrapList(lv, new Point(16, 32), new Size(888, 250), AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right);
        lv.Columns.Add("Название", 290); lv.Columns.Add("Команда (cmd.exe /c ...)", 580);

        var btnAddS = MakeButton("+ Добавить", CTool, CFg);
        btnAddS.Location = new Point(16, 292); btnAddS.Size = new Size(116, 34);
        var btnEditS = MakeButton("Изменить", CTool, CFg);
        btnEditS.Location = new Point(140, 292); btnEditS.Size = new Size(106, 34);
        var btnDelS = MakeButton("Удалить", CTool, CFg);
        btnDelS.Location = new Point(254, 292); btnDelS.Size = new Size(96, 34);

        var chkCapture = MakeCheck("Показать вывод команды (до 30 с)", true);
        chkCapture.Location = new Point(370, 299);

        var btnRunPc = MakeButton("Выполнить на " + (curPc.Length > 0 ? curPc : "ПК"), CGoodBtn, Color.White);
        btnRunPc.Location = new Point(664, 292); btnRunPc.Size = new Size(240, 34); btnRunPc.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        var lblGrp = new Label { Text = "Или массово на группе:", ForeColor = CDim, AutoSize = true, Location = new Point(16, 340), Font = fSmall };
        var cbGrp = new ComboBox { Location = new Point(176, 336), Size = new Size(210, 26), DropDownStyle = ComboBoxStyle.DropDownList, BackColor = CField, ForeColor = CFg, FlatStyle = FlatStyle.Flat };
        foreach (var g in GroupNames()) cbGrp.Items.Add(g);
        if (cbGrp.Items.Count > 0) cbGrp.SelectedIndex = 0;
        var btnRunGrp = MakeButton("Запустить на всей группе...", CAccent, Color.White);
        btnRunGrp.Location = new Point(396, 334); btnRunGrp.Size = new Size(214, 32);
        btnRunGrp.Enabled = cbGrp.Items.Count > 0;

        var lblOut = new Label { Text = "Вывод / результат выполнения", ForeColor = CDim, AutoSize = true, Location = new Point(16, 376), Font = fSmall };
        var outCard = new CardPanel { Location = new Point(16, 396), Size = new Size(888, 174), Padding = new Padding(8), Anchor = AnchorAll };
        var boxOut = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            BorderStyle = BorderStyle.None,
            BackColor = CPanel,
            ForeColor = CFg,
            Font = fMono
        };
        outCard.Controls.Add(boxOut);
        var lbl = MakeStatusLabel(new Point(16, 582), 888);
        f.Controls.AddRange(new Control[] { lblL, lvCard, btnAddS, btnEditS, btnDelS, chkCapture, btnRunPc, lblGrp, cbGrp, btnRunGrp, lblOut, outCard, lbl });

        Action render = delegate
        {
            lv.BeginUpdate();
            lv.Items.Clear();
            foreach (var s in scripts)
            {
                var it = new ListViewItem(s.Name);
                it.SubItems.Add(s.Command);
                it.Tag = s;
                lv.Items.Add(it);
            }
            lv.EndUpdate();
        };
        render();

        Func<string, string, string[]> editPrompt = delegate(string initName, string initCmd)
        {
            using (var df = MakeDlg(initName.Length == 0 ? "Новая команда" : "Редактировать команду", 560, 224, 560, 224))
            {
                df.FormBorderStyle = FormBorderStyle.FixedDialog; df.MaximizeBox = false; df.MinimizeBox = false;
                var l1 = new Label { Text = "Название", ForeColor = CDim, AutoSize = true, Location = new Point(20, 14), Font = fSmall };
                var t1 = new TextBox { Location = new Point(20, 34), Size = new Size(520, 28), BackColor = CField, ForeColor = CFg, BorderStyle = BorderStyle.FixedSingle, Text = initName };
                var l2 = new Label { Text = "Команда (выполняется через cmd.exe /c на удалённом ПК)", ForeColor = CDim, AutoSize = true, Location = new Point(20, 74), Font = fSmall };
                var t2 = new TextBox { Location = new Point(20, 94), Size = new Size(520, 28), BackColor = CField, ForeColor = CFg, BorderStyle = BorderStyle.FixedSingle, Font = fMono, Text = initCmd };
                var ok = MakeButton("Сохранить", CAccent, Color.White);
                ok.Location = new Point(410, 166); ok.Size = new Size(130, 36); ok.DialogResult = DialogResult.OK;
                var cancel = MakeButton("Отмена", CTool, CFg);
                cancel.Location = new Point(310, 166); cancel.Size = new Size(92, 36); cancel.DialogResult = DialogResult.Cancel;
                df.Controls.AddRange(new Control[] { l1, t1, l2, t2, ok, cancel });
                df.AcceptButton = ok; df.CancelButton = cancel;
                if (df.ShowDialog(f) != DialogResult.OK) return null;
                string n = t1.Text.Trim(), c = t2.Text.Trim();
                if (n.Length == 0 || c.Length == 0) return null;
                return new string[] { n, c };
            }
        };

        btnAddS.Click += delegate
        {
            var r = editPrompt("", "");
            if (r == null) return;
            scripts.Add(new ScriptEntry { Name = r[0], Command = r[1] });
            SaveScripts(scripts); render();
        };
        Action editSel = delegate
        {
            if (lv.SelectedItems.Count == 0) return;
            var s = (ScriptEntry)lv.SelectedItems[0].Tag;
            var r = editPrompt(s.Name, s.Command);
            if (r == null) return;
            s.Name = r[0]; s.Command = r[1];
            SaveScripts(scripts); render();
        };
        btnEditS.Click += delegate { editSel(); };
        lv.DoubleClick += delegate { editSel(); };
        btnDelS.Click += delegate
        {
            if (lv.SelectedItems.Count == 0) return;
            var s = (ScriptEntry)lv.SelectedItems[0].Tag;
            if (MessageBox.Show(f, "Удалить команду «" + s.Name + "»?", "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            scripts.Remove(s); SaveScripts(scripts); render();
        };

        btnRunPc.Click += delegate
        {
            string pc = GetPc(); if (pc == null) { lbl.Text = "Введите имя ПК в главном окне"; lbl.ForeColor = CWarn; return; }
            if (lv.SelectedItems.Count == 0) { lbl.Text = "Выберите команду из списка"; lbl.ForeColor = CWarn; return; }
            var s = (ScriptEntry)lv.SelectedItems[0].Tag;
            if (MessageBox.Show(f, "Выполнить «" + s.Name + "» на " + pc + "?\n\n" + s.Command, "Подтверждение",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            bool capture = chkCapture.Checked;
            btnRunPc.Enabled = false; btnRunGrp.Enabled = false;
            lbl.Text = "Выполняю на " + pc + " ..."; lbl.ForeColor = CDim;
            boxOut.Text = "Выполнение: " + s.Command + Environment.NewLine + "...";
            new Thread(delegate()
            {
                string err, outp = "";
                if (capture) err = RemoteCmdWithOutput(pc, s.Command, 30000, out outp);
                else err = RemoteCmd(pc, "cmd.exe /c " + s.Command);
                try
                {
                    f.BeginInvoke(new Action(delegate
                    {
                        Log("script", pc, s.Name + (err.Length > 0 ? " ERR " + err : " ok"));
                        btnRunPc.Enabled = true; btnRunGrp.Enabled = cbGrp.Items.Count > 0;
                        if (err.Length > 0)
                        {
                            lbl.Text = err; lbl.ForeColor = CBad;
                            boxOut.Text = (outp.Length > 0 ? outp + Environment.NewLine + Environment.NewLine : "") + "Ошибка: " + err;
                        }
                        else
                        {
                            lbl.Text = "Выполнено на " + pc + ": " + s.Name; lbl.ForeColor = CGood;
                            boxOut.Text = capture ? (outp.Length > 0 ? outp : "(команда завершилась без вывода)") : "Команда запущена на " + pc + " (без ожидания вывода).";
                        }
                    }));
                }
                catch { }
            }) { IsBackground = true }.Start();
        };

        btnRunGrp.Click += delegate
        {
            if (cbGrp.SelectedItem == null || lv.SelectedItems.Count == 0) { lbl.Text = "Выберите команду и группу"; lbl.ForeColor = CWarn; return; }
            string group = cbGrp.SelectedItem.ToString();
            var s = (ScriptEntry)lv.SelectedItems[0].Tag;
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in pcs) if (p.Group == group && seen.Add(p.Name)) names.Add(p.Name);
            if (names.Count == 0) return;
            if (MessageBox.Show(f, "Выполнить «" + s.Name + "» на ВСЕХ ПК группы «" + group + "» (" + names.Count + " шт.)?\n\n" + s.Command,
                "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            btnRunPc.Enabled = false; btnRunGrp.Enabled = false;
            boxOut.Text = "";
            lbl.Text = "Запуск на группе «" + group + "»: 0 из " + names.Count + " ..."; lbl.ForeColor = CDim;
            int done = 0, okCnt = 0, errCnt = 0;
            object sync = new object();
            RunLimited(names, 8, delegate { return f.IsDisposed; }, delegate(string nm)
            {
                string err = RemoteCmd(nm, "cmd.exe /c " + s.Command);
                int cD, cOk, cErr;
                lock (sync) { done++; if (err.Length == 0) okCnt++; else errCnt++; cD = done; cOk = okCnt; cErr = errCnt; }
                try
                {
                    if (!f.IsDisposed && f.IsHandleCreated)
                        f.BeginInvoke(new Action(delegate
                        {
                            boxOut.AppendText(nm + " — " + (err.Length == 0 ? "OK" : "ОШИБКА: " + err) + Environment.NewLine);
                            lbl.Text = "Группа «" + group + "»: " + cD + " из " + names.Count + "   ·   успешно: " + cOk + "   ошибок: " + cErr;
                            lbl.ForeColor = cErr > 0 ? CWarn : CGood;
                            if (cD >= names.Count)
                            {
                                btnRunPc.Enabled = true; btnRunGrp.Enabled = true;
                                Log("script-group", "-", group + " / " + s.Name + ": ok=" + cOk + " err=" + cErr);
                            }
                        }));
                }
                catch { }
            }, null);
        };

        f.ShowDialog(this);
        f.Dispose();
    }
}
