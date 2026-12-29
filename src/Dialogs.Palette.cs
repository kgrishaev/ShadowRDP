using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

class PaletteItem
{
    public string Category;
    public string Title;
    public string Keywords;
    public Action Run;
}

partial class MainForm
{
    List<PaletteItem> BuildPaletteItems()
    {
        var items = new List<PaletteItem>();
        Action<string, string, string, Action> add = delegate(string cat, string title, string kw, Action fn)
        {
            items.Add(new PaletteItem { Category = cat, Title = title, Keywords = kw, Run = fn });
        };

        // Быстрые действия по текущему ПК
        add("Подключение", "Найти сессии и обновить телеметрию (F5)", "find refresh обновить сессии", delegate { Find(); });
        add("Подключение", "Подключиться к выбранной сессии (Enter)", "connect shadow rdp", delegate { Connect(); });
        add("Подключение", "Только просмотр экрана (без управления)", "view screenshot просмотр", delegate { Screenshot(); });
        add("Подключение", "Обычный полноэкранный RDP", "mstsc rdp", delegate { OpenRdp(); });
        add("Подключение", "Открыть диск C$ в Проводнике", "c$ share explorer проводник", delegate { OpenC(); });
        add("Подключение", "Управление компьютером (compmgmt.msc)", "mgmt mmc управление", delegate { OpenMgmt(); });
        add("Подключение", "Скопировать сводку ПК для тикета", "copy summary сводка буфер", delegate { CopyPcSummary(); });

        // Диагностика
        add("Диагностика", "Ресурсы и состояние (CPU, RAM, диски, SMART)", "hardware hw temp cpu ram smart", delegate { ShowHardware(); });
        add("Диагностика", "Мониторинг температур и SMART (все ПК / группа)", "temps temperature smart перегрев температуры все пк", delegate { ShowGroupTemps(null); });
        add("Диагностика", "Анализ места на диске C: (крупные папки)", "disk space место папки размер", delegate { ShowDiskSpace(); });
        add("Диагностика", "Проверка связи с удалённого ПК (Ping / TCP порт)", "net test port ping 1c tcp связь", delegate { ShowRemoteNetTest(); });
        add("Диагностика", "Живой пинг с графиком", "ping graph пинг график", delegate { ShowLivePing(); });
        add("Диагностика", "Безопасность (BitLocker, Defender, Брандмауэр, USB)", "security bitlocker defender av usb", delegate { ShowSecurity(); });
        add("Диагностика", "Сбои, BSOD и Minidump", "bsod dump crash синий экран", delegate { ShowBsod(); });
        add("Диагностика", "Процессы (Диспетчер задач)", "procs processes taskmgr процессы", delegate { Procs(); });
        add("Диагностика", "Службы Windows", "services службы", delegate { ShowServices(); });
        add("Диагностика", "Установленные программы (поиск / удаление)", "apps software uninstall программы", delegate { Apps(); });
        add("Диагностика", "Автозагрузка", "autostart startup run автозагрузка", delegate { ShowAutostart(); });
        add("Диагностика", "Запланированные задачи", "tasks schtasks задачи", delegate { ShowTasks(); });
        add("Диагностика", "Сеть (адаптеры, TCP-соединения, DNS/DHCP)", "network tcp dns dhcp сеть", delegate { ShowNetwork(); });
        add("Диагностика", "Принтеры и очередь печати", "printers spooler принтеры печать", delegate { ShowPrinters(); });
        add("Диагностика", "Общие папки и открытые файлы", "shares openfiles шары файлы", delegate { ShowShares(); });
        add("Диагностика", "Ошибки из журнала событий", "events eventlog журнал событий", delegate { ShowEvents(); });
        add("Диагностика", "Обновления Windows (KB)", "updates kb hotfix обновления", delegate { ShowUpdates(); });
        add("Диагностика", "Лицензии и активация Windows / Office", "licenses kms oem лицензии активация", delegate { ShowLicenses(); });
        add("Диагностика", "Сравнить с другим ПК", "compare diff сравнить", delegate { ShowCompare(); });

        // Пользователи и AD
        add("Пользователи", "Карточка пользователя Active Directory", "ad user unlock password ад пользователь", delegate { ShowAdUser(); });
        add("Пользователи", "Найти пользователя по сети", "finduser поиск пользователя", delegate { FindUser(); });
        add("Пользователи", "Диспетчер сеансов", "sessions logoff disconnect сеансы", delegate { ShowSessions(); });
        add("Пользователи", "История RDP-входов на ПК", "rdp logins входы", delegate { ShowRdpLogins(); });
        add("Пользователи", "Последние входы пользователей", "last logons профили", delegate { ShowLastLogons(); });
        add("Пользователи", "Локальные администраторы", "admins localgroup администраторы", delegate { ShowAdmins(); });

        // Обслуживание и групповые операции
        add("Обслуживание", "Удалённая установка ПО (.msi / .exe)", "install msi exe установка", delegate { ShowRemoteInstall(); });
        add("Обслуживание", "Датчики температуры (установка LibreHardwareMonitor)", "lhm temp sensors hwinfo температура датчики", delegate { ShowDeploySensors(); });
        add("Обслуживание", "Поиск программы по группе ПК", "group app audit версия по группе", delegate { ShowGroupAppSearch(); });
        add("Обслуживание", "Быстрые скрипты и команды", "scripts cmd powershell скрипты", delegate { ShowScripts(); });
        add("Обслуживание", "Редактор файла hosts", "hosts dns", delegate { ShowHosts(); });
        add("Обслуживание", "Очистка Temp и кэша браузеров", "temp clean cache очистка", delegate { ShowTempClean(); });
        add("Обслуживание", "Обновить политики (gpupdate /force)", "gpupdate policy политики", delegate { GpUpdate(); });
        add("Обслуживание", "Включить Shadow на ПК", "enable shadow политика", delegate { EnableShadow(); });
        add("Обслуживание", "Отправить файлы на ПК", "send files отправить", delegate { SendFiles(); });
        add("Обслуживание", "Забрать файлы с ПК", "fetch files забрать", delegate { FetchFiles(); });
        add("Обслуживание", "Перезагрузить ПК", "reboot restart перезагрузка", delegate { PowerAction(true); });
        add("Обслуживание", "Выключить ПК", "shutdown выключение", delegate { PowerAction(false); });
        add("Обслуживание", "Питание по таймеру", "timer shutdown reboot таймер", delegate { ShowPowerTimer(); });
        add("Обслуживание", "Разбудить (Wake-on-LAN)", "wol wake разбудить", delegate { var p = GetPc(); if (p != null) Wake(p); });
        add("Обслуживание", "Следить за появлением ПК в сети", "watch online следить", delegate { WatchPc(); });

        // Приложение
        add("Приложение", "Импорт ПК из Active Directory", "import ad импорт", delegate { ImportAd(); });
        add("Приложение", "Импорт списка ПК из CSV / текста", "import csv", delegate { ImportCsv(); });
        add("Приложение", "Экспорт списка ПК в CSV", "export csv", delegate { ExportCsv(); });
        add("Приложение", "Подключаться как другой пользователь...", "cred runas учётная запись", delegate { AskCred(); });
        add("Приложение", "Журнал действий", "log журнал", delegate { ShowLog(); });
        add("Приложение", "Переключить тему (тёмная / светлая)", "theme dark light тема", delegate { ToggleTheme(); });
        add("Приложение", "Проверить обновления", "update обновление", delegate { CheckUpdates(true); });

        // Все сохранённые ПК
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in pcs)
        {
            if (!seen.Add(p.Name)) continue;
            string pcName = p.Name;
            string grp = p.Group;
            string nt; notes.TryGetValue(pcName.ToUpperInvariant(), out nt);
            add("ПК · " + grp, pcName + (string.IsNullOrEmpty(nt) ? "" : "  —  " + nt),
                pcName + " " + grp + " " + (nt ?? ""),
                delegate { txtPc.Text = pcName; Find(); });
        }

        return items;
    }

    void ShowCommandPalette()
    {
        var all = BuildPaletteItems();
        using (var f = MakeDlg("Командная палитра (Ctrl+K)", 620, 440, 520, 340))
        {
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MaximizeBox = false;
            f.MinimizeBox = false;

            var txt = new TextBox { Font = new Font("Segoe UI", 11f) };
            SetPlaceholder(txt, "Введите команду, инструмент или имя ПК...");
            var frame = new InputFrame(txt, true)
            {
                Location = new Point(14, 14),
                Size = new Size(592, 36),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            var lv = MakeListView(false);
            var lvCard = WrapList(lv, new Point(14, 58), new Size(592, 344), AnchorAll);
            lv.HeaderStyle = ColumnHeaderStyle.None;
            lv.Columns.Add("Команда", 420);
            lv.Columns.Add("Раздел", 160);

            var hint = new Label
            {
                Text = "↑↓ — выбор   ·   Enter — выполнить   ·   Esc — закрыть",
                ForeColor = CMuted,
                Font = fSmall,
                AutoSize = false,
                Size = new Size(592, 22),
                Location = new Point(14, 410),
                TextAlign = ContentAlignment.MiddleLeft
            };
            f.Controls.AddRange(new Control[] { frame, lvCard, hint });

            Action render = delegate
            {
                string q = txt.Text.Trim();
                string[] toks = q.Length > 0 ? q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries) : new string[0];
                lv.BeginUpdate();
                lv.Items.Clear();
                foreach (var it in all)
                {
                    if (toks.Length > 0)
                    {
                        string hay = it.Title + " " + it.Category + " " + it.Keywords;
                        bool ok = true;
                        foreach (var tk in toks)
                            if (hay.IndexOf(tk, StringComparison.OrdinalIgnoreCase) < 0) { ok = false; break; }
                        if (!ok) continue;
                    }
                    var lvi = new ListViewItem(it.Title);
                    lvi.SubItems.Add(it.Category);
                    lvi.Tag = it;
                    lv.Items.Add(lvi);
                    if (lv.Items.Count >= 40) break;
                }
                if (lv.Items.Count > 0) lv.Items[0].Selected = true;
                lv.EndUpdate();
                FitLast(lv);
            };

            Action execSelected = delegate
            {
                if (lv.SelectedItems.Count == 0) return;
                var pi = lv.SelectedItems[0].Tag as PaletteItem;
                f.DialogResult = DialogResult.OK;
                f.Close();
                if (pi != null && pi.Run != null)
                    BeginInvoke(new Action(pi.Run));
            };

            txt.TextChanged += delegate { render(); };
            txt.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Down && lv.Items.Count > 0)
                {
                    int idx = lv.SelectedItems.Count > 0 ? lv.SelectedItems[0].Index : -1;
                    int next = Math.Min(lv.Items.Count - 1, idx + 1);
                    lv.Items[next].Selected = true;
                    lv.EnsureVisible(next);
                    e.Handled = true;
                }
                else if (e.KeyCode == Keys.Up && lv.Items.Count > 0)
                {
                    int idx = lv.SelectedItems.Count > 0 ? lv.SelectedItems[0].Index : 1;
                    int prev = Math.Max(0, idx - 1);
                    lv.Items[prev].Selected = true;
                    lv.EnsureVisible(prev);
                    e.Handled = true;
                }
                else if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    execSelected();
                }
            };
            lv.DoubleClick += delegate { execSelected(); };
            lv.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.Handled = true; execSelected(); }
            };

            f.Shown += delegate { render(); txt.Focus(); };
            f.ShowDialog(this);
        }
    }
}
