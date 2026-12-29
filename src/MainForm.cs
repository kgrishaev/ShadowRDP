using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

partial class MainForm : Form
{
    // ---------- контролы ----------
    TextBox txtPc, txtTreeFilter, txtReason;
    Button btnMode, btnFind, btnConnect, btnC, btnMgmt, btnRdp, btnMsg, btnLogoff, btnMore, btnAdd, btnDel, btnFiles, btnView, btnCopyInfo;
    Label lblCredBadge, lblPcsCount, lblTreeEmpty, status, statusHint;
    int modeIdx;
    static string ReasonField = "";
    ListView list;
    TreeView tree;
    TableLayoutPanel tools;
    CheckBox chkControl, chkNoConsent;
    RichTextBox rtb;
    NotifyIcon ni;
    ToolTip tip;
    System.Windows.Forms.Timer onlineTimer;
    System.Windows.Forms.Timer watchTimer;
    bool balloonShown, detWin7;
    int findGen;
    int onlineBusy;

    List<string> history = new List<string>();
    List<PcEntry> pcs = new List<PcEntry>();
    Dictionary<string, string> macs = new Dictionary<string, string>();
    Dictionary<string, string> notes = new Dictionary<string, string>();
    Dictionary<string, bool> online = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
    HashSet<string> watchOnline = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    static Mutex appMutex;
    static readonly string[] ModeNames = { "Авто", "Shadow", "Win7" };

    void SetMode(int m) { modeIdx = m; btnMode.Text = ModeNames[m] + "  ▾"; }

    bool Win7
    {
        get
        {
            int m = modeIdx;
            if (m == 1) return false;
            if (m == 2) return true;
            return detWin7;
        }
    }

    public MainForm()
    {
        EnsureFonts();
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "Shadow RDP";
        ClientSize = new Size(960, 710);
        MinimumSize = new Size(880, 660);
        BackColor = CBg;
        ForeColor = CFg;
        Font = new Font("Segoe UI", 9.8f);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        tip = new ToolTip { InitialDelay = 400, ReshowDelay = 200 };

        // --- шапка ---
        var header = new Panel
        {
            Location = new Point(0, 0),
            Size = new Size(960, 68),
            BackColor = CPanel,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        header.Paint += delegate(object s, PaintEventArgs e)
        {
            using (var pen = new Pen(CBorder, 1f))
                e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
        };

        var title = new Label
        {
            Text = "Shadow RDP",
            Font = new Font("Segoe UI Semibold", 16f),
            ForeColor = CFg,
            AutoSize = true,
            Location = new Point(18, 10)
        };
        var lblVer = new Label
        {
            Text = "v" + AppVersionText,
            Font = fHead,
            ForeColor = CAccent,
            BackColor = CField,
            AutoSize = true,
            Padding = new Padding(6, 2, 6, 2),
            Location = new Point(156, 17)
        };
        var sub = new Label
        {
            Text = "Удалённое управление, диагностика и помощь пользователям",
            ForeColor = CDim,
            AutoSize = true,
            Location = new Point(20, 41),
            Font = fSmall
        };

        lblCredBadge = new Label
        {
            Text = "",
            Font = fHead,
            ForeColor = CWarn,
            BackColor = CField,
            AutoSize = false,
            Size = new Size(220, 26),
            TextAlign = ContentAlignment.MiddleCenter,
            Location = new Point(580, 21),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Visible = false,
            Cursor = Cursors.Hand
        };
        lblCredBadge.Click += delegate { AskCred(); };
        tip.SetToolTip(lblCredBadge, "Активна другая учётная запись. Нажмите, чтобы изменить.");

        btnMore = MakeButton("Действия  ▾", CTool, CFg);
        btnMore.Location = new Point(812, 16);
        btnMore.Size = new Size(130, 36);
        btnMore.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnMore.Click += delegate { moreMenu.Show(btnMore, new Point(0, btnMore.Height + 2)); };
        BuildMoreMenu();

        header.Controls.AddRange(new Control[] { title, lblVer, sub, lblCredBadge, btnMore });

        // --- левая колонка: карточка «Мои ПК» ---
        var sideCard = new CardPanel
        {
            Location = new Point(16, 82),
            Size = new Size(242, 578),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left
        };

        var lblPcs = new Label
        {
            Text = "МОИ ПК",
            ForeColor = CDim,
            AutoSize = true,
            Location = new Point(12, 11),
            Font = fHead,
            BackColor = CPanel
        };
        lblPcsCount = new Label
        {
            Text = "0",
            ForeColor = CDim,
            AutoSize = false,
            Size = new Size(80, 18),
            Location = new Point(150, 11),
            Font = fSmall,
            TextAlign = ContentAlignment.MiddleRight,
            BackColor = CPanel
        };

        txtTreeFilter = new TextBox
        {
            Location = new Point(12, 34),
            Size = new Size(218, 25),
            BackColor = CField,
            ForeColor = CFg,
            BorderStyle = BorderStyle.FixedSingle,
            Font = fSmall
        };
        SetPlaceholder(txtTreeFilter, "Фильтр по списку ПК...");
        txtTreeFilter.TextChanged += delegate { BuildTree(); };

        tree = new TreeView
        {
            Location = new Point(8, 66),
            Size = new Size(226, 462),
            BackColor = CPanel,
            ForeColor = CFg,
            BorderStyle = BorderStyle.None,
            ShowLines = false,
            ShowRootLines = false,
            HideSelection = false,
            FullRowSelect = true,
            ShowNodeToolTips = true,
            ItemHeight = 26,
            Font = new Font("Segoe UI", 9.6f),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };
        EnableTreeDoubleBuffer(tree);
        tree.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete && tree.SelectedNode != null) { DeleteNode(); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter && tree.SelectedNode != null && tree.SelectedNode.Tag is PcEntry) { Find(); e.Handled = true; }
        };
        lblTreeEmpty = new Label
        {
            Text = "Список ПК пуст.\n\nНажмите «+ Добавить»\nили Действия → Импорт",
            ForeColor = CDim,
            BackColor = CPanel,
            Font = fSmall,
            AutoSize = false,
            Size = new Size(210, 90),
            Location = new Point(16, 150),
            TextAlign = ContentAlignment.MiddleCenter,
            Visible = false
        };
        tree.AfterSelect += delegate(object s, TreeViewEventArgs e)
        {
            var pe = e.Node != null ? e.Node.Tag as PcEntry : null;
            if (pe != null) txtPc.Text = pe.Name;
            UpdateButtons();
        };
        tree.NodeMouseDoubleClick += delegate(object s, TreeNodeMouseClickEventArgs e)
        {
            var pe = e.Node.Tag as PcEntry;
            if (pe != null) { txtPc.Text = pe.Name; Find(); }
        };
        tree.NodeMouseClick += delegate(object s, TreeNodeMouseClickEventArgs e) { tree.SelectedNode = e.Node; };

        var tm = MakeMenu();
        var miFind = tm.Items.Add("Найти сессии", null, delegate { Find(); });
        var miPing = tm.Items.Add("Живой пинг...", null, delegate { ShowLivePing(); });
        var miWake = tm.Items.Add("Разбудить (Wake-on-LAN)", null, delegate { var p = GetPc(); if (p != null) Wake(p); });
        var miNote = tm.Items.Add("Заметка...", null, delegate { EditNote(); });
        var miMove = tm.Items.Add("Перенести в группу...", null, delegate { MovePcToGroup(); });
        var miWatch = tm.Items.Add("Сообщить, когда появится в сети", null, delegate { WatchPc(); });
        var miSep1 = new ToolStripSeparator(); tm.Items.Add(miSep1);
        var miCheckGroup = tm.Items.Add("Проверить группу", null, delegate { CheckGroup(); });
        var miInv = tm.Items.Add("Инвентаризация группы...", null, delegate { ShowInventory(); });
        var miRenGroup = tm.Items.Add("Переименовать группу...", null, delegate { RenameGroup(); });
        var miSep2 = new ToolStripSeparator(); tm.Items.Add(miSep2);
        var miDel = tm.Items.Add("Удалить", null, delegate { DeleteNode(); });
        tm.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e)
        {
            var n = tree.SelectedNode;
            if (n == null) { e.Cancel = true; return; }
            bool isPc = n.Tag as PcEntry != null;
            bool isGroup = !isPc && (n.Tag as string) != null;
            miFind.Visible = isPc;
            miPing.Visible = isPc;
            miWake.Visible = isPc;
            miNote.Visible = isPc;
            miMove.Visible = isPc;
            miWatch.Visible = isPc;
            if (isPc)
            {
                string pcNm = ((PcEntry)n.Tag).Name;
                bool watching;
                lock (watchOnline) watching = watchOnline.Contains(pcNm);
                miWatch.Text = watching ? "✓ Не следить за появлением в сети" : "Сообщить, когда появится в сети";
            }
            miSep1.Visible = isPc;
            miCheckGroup.Visible = isGroup;
            miInv.Visible = isGroup;
            miRenGroup.Visible = isGroup;
            miSep2.Visible = true;
            miDel.Visible = true;
        };
        tree.ContextMenuStrip = tm;

        btnAdd = MakeButton("+ Добавить", CTool, CFg);
        btnAdd.Location = new Point(10, 536);
        btnAdd.Size = new Size(110, 32);
        btnAdd.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        btnAdd.Click += delegate { AddCurrent(); };
        tip.SetToolTip(btnAdd, "Добавить текущий компьютер в список «Мои ПК»");

        btnDel = MakeButton("Удалить", CTool, CFg);
        btnDel.Location = new Point(126, 536);
        btnDel.Size = new Size(106, 32);
        btnDel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        btnDel.Click += delegate { DeleteNode(); };
        tip.SetToolTip(btnDel, "Удалить выбранный ПК или группу (Delete)");

        sideCard.Controls.AddRange(new Control[] { lblPcs, lblPcsCount, txtTreeFilter, tree, lblTreeEmpty, btnAdd, btnDel });
        lblTreeEmpty.BringToFront();

        // --- правая часть ---
        var lbl = new Label { Text = "КОМПЬЮТЕР", ForeColor = CDim, AutoSize = true, Location = new Point(274, 82), Font = fHead };
        var lblMode = new Label { Text = "РЕЖИМ", ForeColor = CDim, AutoSize = true, Location = new Point(698, 82), Font = fHead, Anchor = AnchorStyles.Top | AnchorStyles.Right };

        txtPc = new TextBox
        {
            Location = new Point(274, 102),
            Size = new Size(416, 30),
            BackColor = CField,
            ForeColor = CFg,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Segoe UI", 11.5f),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            AutoCompleteMode = AutoCompleteMode.SuggestAppend,
            AutoCompleteSource = AutoCompleteSource.CustomSource
        };
        SetPlaceholder(txtPc, "Имя ПК или IP-адрес (Enter — найти)...");
        txtPc.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; if (Win7) Connect(); else Find(); }
        };
        txtPc.TextChanged += delegate { detWin7 = false; UpdateButtons(); };

        btnMode = MakeButton("Авто  ▾", CTool, CFg);
        btnMode.Location = new Point(698, 101);
        btnMode.Size = new Size(146, 32);
        btnMode.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        var modeMenu = MakeMenu();
        modeMenu.Items.Add("Авто (определить ОС)", null, delegate { SetMode(0); ApplyMode(true); });
        modeMenu.Items.Add("Shadow (Win 8.1+)", null, delegate { SetMode(1); ApplyMode(true); });
        modeMenu.Items.Add("Win7 (помощник)", null, delegate { SetMode(2); ApplyMode(true); });
        btnMode.Click += delegate { modeMenu.Show(btnMode, new Point(0, btnMode.Height + 2)); };

        btnFind = MakeButton("Найти", CAccent, Color.White);
        btnFind.Location = new Point(852, 101);
        btnFind.Size = new Size(92, 32);
        btnFind.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnFind.Click += delegate { Find(); };
        tip.SetToolTip(btnFind, "Проверить состояние ПК и найти сессии пользователей (Enter / F5)");
        tip.SetToolTip(btnMode, "Режим подключения: Авто (Shadow/Win7), Shadow или Удалённый помощник");

        // карточка информации о ПК
        var infoCard = new CardPanel
        {
            Location = new Point(274, 144),
            Size = new Size(670, 126),
            Padding = new Padding(12, 10, 12, 10),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        rtb = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            BackColor = CPanel,
            ForeColor = CFg,
            Font = new Font("Segoe UI", 9.5f),
            ScrollBars = RichTextBoxScrollBars.Vertical,
            TabStop = false,
            Cursor = Cursors.Default
        };
        btnCopyInfo = MakeButton("Копировать", CTool, CFg);
        btnCopyInfo.Font = fSmall;
        btnCopyInfo.Size = new Size(102, 24);
        btnCopyInfo.Location = new Point(558, 8);
        btnCopyInfo.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btnCopyInfo.Visible = false;
        btnCopyInfo.Click += delegate { CopyPcSummary(); };
        tip.SetToolTip(btnCopyInfo, "Скопировать сводку по ПК в буфер обмена (для тикета HelpDesk)");
        infoCard.Controls.Add(btnCopyInfo);
        infoCard.Controls.Add(rtb);
        btnCopyInfo.BringToFront();
        AddSeg("Введите имя компьютера и нажмите Enter — здесь появится сводка по системе, ресурсам и политике Shadow.", CDim);

        // карточка сессий
        var listCard = new CardPanel
        {
            Location = new Point(274, 280),
            Size = new Size(670, 212),
            Padding = new Padding(2),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };
        list = MakeListView();
        list.Dock = DockStyle.Fill;
        list.SelectedIndexChanged += delegate { UpdateButtons(); };
        list.DoubleClick += delegate { Connect(); };
        list.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) Connect(); };
        list.SizeChanged += delegate { FitColumns(); };
        list.Columns.Add("ID", 60);
        list.Columns.Add("Пользователь", 200);
        list.Columns.Add("Состояние", 105);
        list.Columns.Add("Простой", 95);
        list.Columns.Add("Сессия", 120);
        listCard.Controls.Add(list);

        var cm = MakeMenu();
        cm.Items.Add("Подключиться", null, delegate { Connect(); });
        cm.Items.Add("Только просмотр экрана", null, delegate { Screenshot(); });
        cm.Items.Add(new ToolStripSeparator());
        cm.Items.Add("Отправить сообщение...", null, delegate { SendMsg(); });
        cm.Items.Add("Завершить сессию...", null, delegate { Logoff(); });
        cm.Items.Add("Копировать ID", null, delegate { if (list.SelectedItems.Count > 0) Clipboard.SetText(list.SelectedItems[0].Text); });
        cm.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e) { if (list.SelectedItems.Count == 0 || Win7) e.Cancel = true; };
        list.ContextMenuStrip = cm;

        // панель быстрых инструментов
        btnC = MakeTool("Диск C$", delegate { OpenC(); });
        tip.SetToolTip(btnC, "Открыть административную шару \\\\ПК\\C$ в Проводнике");
        btnMgmt = MakeTool("Управление", delegate { OpenMgmt(); });
        tip.SetToolTip(btnMgmt, "Открыть оснастку «Управление компьютером» (compmgmt.msc)");
        btnRdp = MakeTool("RDP", delegate { OpenRdp(); });
        tip.SetToolTip(btnRdp, "Открыть обычный полноэкранный RDP");
        var filesMenu = MakeMenu();
        filesMenu.Items.Add("Отправить файлы на ПК...", null, delegate { SendFiles(); });
        filesMenu.Items.Add("Забрать файлы с ПК...", null, delegate { FetchFiles(); });
        btnFiles = MakeTool("Файлы  ▾", delegate { filesMenu.Show(btnFiles, new Point(0, btnFiles.Height + 2)); });
        tip.SetToolTip(btnFiles, "Отправить или забрать файлы по сети");
        btnView = MakeTool("Просмотр", delegate { Screenshot(); });
        tip.SetToolTip(btnView, "Открыть Shadow RDP в режиме «только просмотр» (без управления)");
        btnMsg = MakeTool("Сообщение", delegate { SendMsg(); });
        tip.SetToolTip(btnMsg, "Отправить всплывающее сообщение выбранному пользователю");
        btnLogoff = MakeTool("Завершить", delegate { Logoff(); });
        tip.SetToolTip(btnLogoff, "Принудительно завершить выбранную сессию пользователя");

        tools = new TableLayoutPanel
        {
            Location = new Point(274, 502),
            Size = new Size(670, 34),
            ColumnCount = 7,
            RowCount = 1,
            BackColor = CBg,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };
        tools.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        var tb = new Button[] { btnC, btnMgmt, btnRdp, btnFiles, btnView, btnMsg, btnLogoff };
        for (int i = 0; i < tb.Length; i++)
        {
            if (i == tb.Length - 1) tb[i].Margin = new Padding(0);
            tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 7f));
            tools.Controls.Add(tb[i], i, 0);
        }

        // нижняя карточка подключения
        var connCard = new CardPanel
        {
            Location = new Point(274, 546),
            Size = new Size(670, 114),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };

        chkControl = MakeCheck("Управление (иначе только просмотр)", true);
        chkControl.Location = new Point(14, 12);
        chkControl.BackColor = CPanel;
        chkNoConsent = MakeCheck("Без запроса согласия у пользователя", true);
        chkNoConsent.Location = new Point(14, 36);
        chkNoConsent.BackColor = CPanel;

        txtReason = new TextBox
        {
            Location = new Point(14, 70),
            Size = new Size(432, 27),
            BackColor = CField,
            ForeColor = CFg,
            BorderStyle = BorderStyle.FixedSingle,
            Font = fSmall,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };
        SetPlaceholder(txtReason, "Причина подключения (необязательно, попадёт в журнал)...");
        txtReason.TextChanged += delegate { ReasonField = txtReason.Text.Trim(); };

        btnConnect = MakeButton("Подключиться", CGoodBtn, Color.White);
        btnConnect.Size = new Size(196, 44);
        btnConnect.Location = new Point(460, 56);
        btnConnect.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        btnConnect.Font = new Font("Segoe UI Semibold", 10.5f);
        btnConnect.Click += delegate { Connect(); };

        connCard.Controls.AddRange(new Control[] { chkControl, chkNoConsent, txtReason, btnConnect });

        // нижняя статусная полоса
        var footer = new Panel
        {
            Location = new Point(0, 676),
            Size = new Size(960, 34),
            BackColor = CPanel,
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };
        footer.Paint += delegate(object s, PaintEventArgs e)
        {
            using (var pen = new Pen(CBorder, 1f))
                e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
        };
        status = new Label
        {
            Text = "Готово",
            ForeColor = CDim,
            AutoSize = false,
            Size = new Size(680, 24),
            Location = new Point(16, 5),
            Font = fSmall,
            TextAlign = ContentAlignment.MiddleLeft,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        statusHint = new Label
        {
            Text = "F5 — обновить  ·  Ctrl+Alt+S — трей",
            ForeColor = CDim,
            AutoSize = false,
            Size = new Size(244, 24),
            Location = new Point(700, 5),
            Font = fSmall,
            TextAlign = ContentAlignment.MiddleRight,
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        footer.Controls.AddRange(new Control[] { status, statusHint });

        Controls.AddRange(new Control[] { header, sideCard, lbl, lblMode, txtPc, btnMode, btnFind, infoCard, listCard, tools, connCard, footer });
        ResumeLayout(false);
        PerformLayout();
        lblVer.Location = new Point(title.Right + 10, title.Top + 7);
        FitColumns();

        KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.F5) { Find(); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.F) { txtTreeFilter.Focus(); txtTreeFilter.SelectAll(); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.L) { txtPc.Focus(); txtPc.SelectAll(); e.Handled = true; }
        };

        // трей
        var trayMenu = MakeMenu();
        trayMenu.Items.Add("Открыть", null, delegate { ShowMain(); });
        trayMenu.Items.Add("Выход", null, delegate { Close(); });
        ni = new NotifyIcon { Icon = Icon, Text = "Shadow RDP (Ctrl+Alt+S)", Visible = true, ContextMenuStrip = trayMenu };
        ni.DoubleClick += delegate { ShowMain(); };
        Resize += delegate
        {
            if (WindowState == FormWindowState.Minimized)
            {
                Hide();
                if (!balloonShown) { balloonShown = true; ni.ShowBalloonTip(2000, "Shadow RDP", "Свёрнуто в трей. Ctrl+Alt+S - открыть.", ToolTipIcon.Info); }
            }
        };

        LoadHistory();
        LoadPcs();
        LoadMacs();
        LoadNotes();
        BuildTree();
        RestoreWindow();
        ApplyMode(false);
        UpdateButtons();

        onlineTimer = new System.Windows.Forms.Timer { Interval = 30000 };
        onlineTimer.Tick += delegate { RefreshOnline(); };
        onlineTimer.Start();
        Shown += delegate { txtPc.Focus(); RefreshOnline(); };
        FormClosing += delegate(object s, FormClosingEventArgs e)
        {
            if (onlineTimer != null) { onlineTimer.Stop(); onlineTimer.Dispose(); onlineTimer = null; }
            if (watchTimer != null) { watchTimer.Stop(); watchTimer.Dispose(); watchTimer = null; }
            SetSetting("theme", Dark ? "dark" : "light");
            SetSetting("mode", modeIdx.ToString());
            Rectangle b = WindowState == FormWindowState.Normal ? Bounds : base.RestoreBounds;
            SetSetting("bounds", b.X + "," + b.Y + "," + b.Width + "," + b.Height);
            SaveSettings();
            ClearCred();
            if (ni != null) { ni.Visible = false; ni.Dispose(); ni = null; }
            if (tip != null) { tip.Dispose(); tip = null; }
        };
    }

    // ---------- окно, трей, хоткей ----------
    void RestoreWindow()
    {
        string v = GetSetting("mode");
        if (v != null) { int m; if (int.TryParse(v, out m) && m >= 0 && m < 3) SetMode(m); }
        v = GetSetting("bounds");
        if (v == null) return;
        var p = v.Split(',');
        int x, y, w, h;
        if (p.Length != 4 || !int.TryParse(p[0], out x) || !int.TryParse(p[1], out y) || !int.TryParse(p[2], out w) || !int.TryParse(p[3], out h)) return;
        var r = new Rectangle(x, y, Math.Max(w, MinimumSize.Width), Math.Max(h, MinimumSize.Height));
        foreach (var sc in Screen.AllScreens)
            if (sc.WorkingArea.IntersectsWith(r))
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = r;
                return;
            }
    }

    public void ShowMain()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        txtPc.Focus();
        txtPc.SelectAll();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RegisterHotKey(Handle, 1, 0x0003, 0x53); // Ctrl+Alt+S
        try { int v = Dark ? 1 : 0; DwmSetWindowAttribute(Handle, 20, ref v, 4); } catch { }
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        UnregisterHotKey(Handle, 1);
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312 && m.WParam.ToInt32() == 1) ShowMain();
        else if (m.Msg == (int)WM_SHOWME) ShowMain();
        base.WndProc(ref m);
    }

    void SetStatus(string text, Color c) { status.Text = text; status.ForeColor = c; }
    void AddSeg(string text, Color c) { rtb.SelectionStart = rtb.TextLength; rtb.SelectionLength = 0; rtb.SelectionColor = c; rtb.AppendText(text); }
    void Nl() { rtb.AppendText("\n"); }
    void KV(string k, string v) { AddSeg(k + ": ", CDim); AddSeg(v + "     ", CFg); }

    void UpdateButtons()
    {
        bool hasPc = txtPc.Text.Trim().Length > 0;
        bool sel = list.SelectedItems.Count > 0;
        bool w = Win7;
        btnConnect.Enabled = w ? hasPc : sel;
        btnC.Enabled = hasPc;
        btnMgmt.Enabled = hasPc;
        btnRdp.Enabled = hasPc;
        btnMsg.Enabled = !w && sel;
        btnLogoff.Enabled = !w && sel;
        btnFiles.Enabled = hasPc;
        btnView.Enabled = !w && sel;
        btnAdd.Enabled = hasPc;
        btnDel.Enabled = tree.SelectedNode != null;
    }

    void ApplyMode(bool message)
    {
        bool w = Win7;
        list.Items.Clear();
        list.Enabled = !w;
        chkControl.Enabled = !w;
        chkNoConsent.Enabled = !w;
        btnConnect.Text = w ? "Предложить помощь" : "Подключиться";
        UpdateButtons();
        if (message)
        {
            if (w) SetStatus("Режим Win7: удалённый помощник. Пользователь должен подтвердить подключение", CDim);
            else SetStatus("Режим Shadow (Win 8.1 и новее)", CDim);
        }
    }

    // ---------- сгруппированное меню «Действия» ----------
    ContextMenuStrip moreMenu;
    ToolStripMenuItem miUpdate, miCred, miCredReset;

    void BuildMoreMenu()
    {
        moreMenu = MakeMenu();
        moreMenu.Items.Add("Обновить информацию", null, delegate { Find(); });
        moreMenu.Items.Add("Скопировать сводку ПК", null, delegate { CopyPcSummary(); });
        moreMenu.Items.Add("Найти пользователя по сети...", null, delegate { FindUser(); });
        moreMenu.Items.Add(new ToolStripSeparator());

        var mDiag = MakeSubMenu("Диагностика и система");
        mDiag.DropDownItems.Add("Ресурсы и состояние (ЦП, память, диски)...", null, delegate { ShowHardware(); });
        mDiag.DropDownItems.Add("Безопасность (BitLocker, Defender, USB)...", null, delegate { ShowSecurity(); });
        mDiag.DropDownItems.Add("Сбои, BSOD и Minidump...", null, delegate { ShowBsod(); });
        mDiag.DropDownItems.Add("Живой пинг с графиком...", null, delegate { ShowLivePing(); });
        mDiag.DropDownItems.Add(new ToolStripSeparator());
        mDiag.DropDownItems.Add("Процессы...", null, delegate { Procs(); });
        mDiag.DropDownItems.Add("Службы...", null, delegate { ShowServices(); });
        mDiag.DropDownItems.Add("Программы (поиск / удаление)...", null, delegate { Apps(); });
        mDiag.DropDownItems.Add("Автозагрузка...", null, delegate { ShowAutostart(); });
        mDiag.DropDownItems.Add("Запланированные задачи...", null, delegate { ShowTasks(); });
        mDiag.DropDownItems.Add(new ToolStripSeparator());
        mDiag.DropDownItems.Add("Сеть (адаптеры, соединения)...", null, delegate { ShowNetwork(); });
        mDiag.DropDownItems.Add("Принтеры и очередь печати...", null, delegate { ShowPrinters(); });
        mDiag.DropDownItems.Add("Общие папки и открытые файлы...", null, delegate { ShowShares(); });
        mDiag.DropDownItems.Add(new ToolStripSeparator());
        mDiag.DropDownItems.Add("Ошибки из журнала событий...", null, delegate { ShowEvents(); });
        mDiag.DropDownItems.Add("Обновления Windows...", null, delegate { ShowUpdates(); });
        mDiag.DropDownItems.Add("Лицензии и активация Windows/Office...", null, delegate { ShowLicenses(); });
        mDiag.DropDownItems.Add("Сравнить с другим ПК...", null, delegate { ShowCompare(); });
        moreMenu.Items.Add(mDiag);

        var mUsers = MakeSubMenu("Пользователи и сеансы");
        mUsers.DropDownItems.Add("Карточка пользователя AD...", null, delegate { ShowAdUser(); });
        mUsers.DropDownItems.Add(new ToolStripSeparator());
        mUsers.DropDownItems.Add("Сеансы пользователей...", null, delegate { ShowSessions(); });
        mUsers.DropDownItems.Add("RDP-входы на ПК...", null, delegate { ShowRdpLogins(); });
        mUsers.DropDownItems.Add("Последние входы пользователей...", null, delegate { ShowLastLogons(); });
        mUsers.DropDownItems.Add("Локальные администраторы...", null, delegate { ShowAdmins(); });
        mUsers.DropDownItems.Add(new ToolStripSeparator());
        mUsers.DropDownItems.Add("Просмотр экрана пользователя (без управления)", null, delegate { Screenshot(); });
        moreMenu.Items.Add(mUsers);

        var mMaint = MakeSubMenu("Питание и обслуживание");
        mMaint.DropDownItems.Add("Перезагрузить ПК...", null, delegate { PowerAction(true); });
        mMaint.DropDownItems.Add("Выключить ПК...", null, delegate { PowerAction(false); });
        mMaint.DropDownItems.Add("Перезагрузка / выключение по таймеру...", null, delegate { ShowPowerTimer(); });
        mMaint.DropDownItems.Add("Отменить перезагрузку / выключение", null, delegate { CancelPower(); });
        mMaint.DropDownItems.Add(new ToolStripSeparator());
        mMaint.DropDownItems.Add("Разбудить (Wake-on-LAN)", null, delegate { var p = GetPc(); if (p != null) Wake(p); });
        mMaint.DropDownItems.Add("Сообщить, когда ПК появится в сети", null, delegate { WatchPc(); });
        mMaint.DropDownItems.Add(new ToolStripSeparator());
        mMaint.DropDownItems.Add("Обновить политики (gpupdate)", null, delegate { GpUpdate(); });
        mMaint.DropDownItems.Add("Удалённая установка ПО (.msi / .exe)...", null, delegate { ShowRemoteInstall(); });
        mMaint.DropDownItems.Add("Быстрые скрипты / команды...", null, delegate { ShowScripts(); });
        mMaint.DropDownItems.Add("Редактор hosts...", null, delegate { ShowHosts(); });
        mMaint.DropDownItems.Add("Очистка Temp / кэша...", null, delegate { ShowTempClean(); });
        mMaint.DropDownItems.Add("Включить Shadow на ПК...", null, delegate { EnableShadow(); });
        moreMenu.Items.Add(mMaint);

        var mFiles = MakeSubMenu("Файлы и списки ПК");
        mFiles.DropDownItems.Add("Отправить файлы на ПК...", null, delegate { SendFiles(); });
        mFiles.DropDownItems.Add("Забрать файлы с ПК...", null, delegate { FetchFiles(); });
        mFiles.DropDownItems.Add(new ToolStripSeparator());
        mFiles.DropDownItems.Add("Импорт ПК из Active Directory...", null, delegate { ImportAd(); });
        mFiles.DropDownItems.Add("Импорт списка из CSV / текста...", null, delegate { ImportCsv(); });
        mFiles.DropDownItems.Add("Экспорт списка в CSV...", null, delegate { ExportCsv(); });
        moreMenu.Items.Add(mFiles);

        moreMenu.Items.Add(new ToolStripSeparator());

        miCred = (ToolStripMenuItem)moreMenu.Items.Add("Подключаться как другой пользователь...", null, delegate { AskCred(); });
        miCredReset = (ToolStripMenuItem)moreMenu.Items.Add("Сбросить учётные данные", null, delegate { ResetCred(); });
        miCredReset.Enabled = false;

        moreMenu.Items.Add(new ToolStripSeparator());

        var mApp = MakeSubMenu("Приложение и журналы");
        mApp.DropDownItems.Add("Журнал действий...", null, delegate { ShowLog(); });
        mApp.DropDownItems.Add("Журнал ошибок приложения", null, delegate
        {
            try { if (!File.Exists(ErrFile)) { Directory.CreateDirectory(Dir); File.WriteAllText(ErrFile, "Ошибок не зафиксировано." + Environment.NewLine, Encoding.UTF8); } Process.Start("notepad.exe", "\"" + ErrFile + "\""); }
            catch (Exception ex) { SetStatus("Не открыть: " + ex.Message, CBad); }
        });
        mApp.DropDownItems.Add(new ToolStripSeparator());
        miUpdate = (ToolStripMenuItem)mApp.DropDownItems.Add("Проверить обновления (v" + AppVersionText + ")...", null, delegate { if (pendingUpdate != null && IsNewer(pendingUpdate)) OfferUpdate(pendingUpdate); else CheckUpdates(true); });
        mApp.DropDownItems.Add("Репозиторий обновлений GitHub...", null, delegate { SetUpdateRepo(); });
        mApp.DropDownItems.Add(new ToolStripSeparator());
        mApp.DropDownItems.Add("Тема: " + (Dark ? "переключить на светлую" : "переключить на тёмную"), null, delegate { ToggleTheme(); });
        moreMenu.Items.Add(mApp);

        moreMenu.Items.Add(new ToolStripSeparator());
        moreMenu.Items.Add("Выход", null, delegate { Close(); });
    }

    void RestartSelf()
    {
        if (ni != null) { ni.Visible = false; }
        int pid = Process.GetCurrentProcess().Id;
        try { if (appMutex != null) { appMutex.ReleaseMutex(); appMutex.Close(); appMutex = null; } } catch { }
        try { Process.Start(Application.ExecutablePath, "--restart --wait-pid " + pid); } catch { }
    }

    void ToggleTheme()
    {
        bool nextDark = !Dark;
        SetSetting("theme", nextDark ? "dark" : "light");
        SetSetting("mode", modeIdx.ToString());
        var b = WindowState == FormWindowState.Normal ? Bounds : base.RestoreBounds;
        SetSetting("bounds", b.X + "," + b.Y + "," + b.Width + "," + b.Height);
        SaveSettings();
        Dark = nextDark; // FormClosing сохранит уже обновлённое значение
        RestartSelf();
        Close();
    }

    // ---------- дерево ПК с фильтром и счётчиком онлайн ----------
    void BuildTree()
    {
        string keep = tree.SelectedNode != null && tree.SelectedNode.Tag as PcEntry != null ? ((PcEntry)tree.SelectedNode.Tag).Name : null;
        string q = txtTreeFilter != null ? txtTreeFilter.Text.Trim() : "";
        tree.BeginUpdate();
        tree.Nodes.Clear();
        var groups = GroupNames();
        int totalShown = 0;
        foreach (var g in groups)
        {
            var matched = new List<PcEntry>();
            int upCnt = 0, grpTotal = 0;
            foreach (var p in pcs)
            {
                if (p.Group != g) continue;
                grpTotal++;
                bool up;
                bool isUp = online.TryGetValue(p.Name, out up) && up;
                if (isUp) upCnt++;
                if (q.Length > 0)
                {
                    string nt; notes.TryGetValue(p.Name.ToUpperInvariant(), out nt);
                    if (p.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                        g.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                        (nt == null || nt.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0))
                        continue;
                }
                matched.Add(p);
            }
            if (matched.Count == 0) continue;
            var gn = new TreeNode(g + " (" + upCnt + "/" + grpTotal + ")") { Tag = "g:" + g, NodeFont = fTreeGroup, ForeColor = CDim };
            foreach (var p in matched)
            {
                var n = new TreeNode("● " + p.Name) { Tag = p };
                string nt;
                if (notes.TryGetValue(p.Name.ToUpperInvariant(), out nt) && nt.Length > 0) n.ToolTipText = nt;
                bool up;
                n.ForeColor = online.TryGetValue(p.Name, out up) && up ? CGood : CDim;
                gn.Nodes.Add(n);
                totalShown++;
                if (keep != null && string.Equals(keep, p.Name, StringComparison.OrdinalIgnoreCase)) tree.SelectedNode = n;
            }
            tree.Nodes.Add(gn);
        }
        tree.ExpandAll();
        tree.EndUpdate();
        if (lblTreeEmpty != null) lblTreeEmpty.Visible = pcs.Count == 0;
        if (lblPcsCount != null) lblPcsCount.Text = q.Length > 0 ? totalShown + "/" + pcs.Count : pcs.Count.ToString();
        RefreshAuto();
        UpdateButtons();
    }

    void UpdateGroupHeaders()
    {
        foreach (TreeNode gn in tree.Nodes)
        {
            string tag = gn.Tag as string;
            if (tag == null || !tag.StartsWith("g:")) continue;
            string g = tag.Substring(2);
            int upCnt = 0, grpTotal = 0;
            foreach (var p in pcs)
            {
                if (p.Group != g) continue;
                grpTotal++;
                bool up;
                if (online.TryGetValue(p.Name, out up) && up) upCnt++;
            }
            gn.Text = g + " (" + upCnt + "/" + grpTotal + ")";
        }
    }

    // ---------- онлайн-статус (ограниченный параллелизм, без наложения тиков) ----------
    void RefreshOnline()
    {
        if (!Visible || pcs.Count == 0) return;
        if (Interlocked.CompareExchange(ref onlineBusy, 1, 0) != 0) return;
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in pcs) if (seen.Add(p.Name)) names.Add(p.Name);

        RunLimited(names, 16, delegate { return IsDisposed; }, delegate(string nm)
        {
            string ip, info;
            bool up = PingHost(nm, 1000, out ip, out info);
            try
            {
                if (!IsDisposed && IsHandleCreated)
                    BeginInvoke(new Action(delegate
                    {
                        online[nm] = up;
                        foreach (TreeNode g in tree.Nodes)
                            foreach (TreeNode n in g.Nodes)
                            {
                                var pe = n.Tag as PcEntry;
                                if (pe != null && string.Equals(pe.Name, nm, StringComparison.OrdinalIgnoreCase))
                                    n.ForeColor = up ? CGood : CDim;
                            }
                    }));
            }
            catch { }
        }, delegate
        {
            Interlocked.Exchange(ref onlineBusy, 0);
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(UpdateGroupHeaders)); } catch { }
        });
    }

    // ---------- выбор ПК, карточка, поиск сессий ----------
    string GetPc()
    {
        string pc = txtPc.Text.Trim();
        if (pc.Length == 0) { SetStatus("Введите имя компьютера", CBad); return null; }
        if (!IsValidHost(pc)) { SetStatus("Недопустимые символы в имени компьютера", CBad); return null; }
        return pc;
    }

    string SelectedId() { return list.SelectedItems.Count > 0 ? list.SelectedItems[0].Text : null; }

    void ShowInfo(Info i, string pc, bool w7, int mode)
    {
        lastInfoPc = pc;
        lastInfo = i;
        if (btnCopyInfo != null) btnCopyInfo.Visible = true;
        rtb.Clear();
        if (i.Up) { AddSeg("● " + pc + " онлайн", CGood); AddSeg("    " + i.Ip + "  ·  " + i.PingInfo, CDim); }
        else AddSeg("✗ нет ответа на ping (" + i.PingInfo + ")", CBad);
        Nl();
        if (i.Os != null)
        {
            KV("ОС", i.Os + " (" + i.Build + ")");
            if (!string.IsNullOrEmpty(i.User)) KV("Пользователь", i.User);
            if (i.Boot.HasValue) KV("Аптайм", Uptime(i.Boot.Value));
            Nl();
            if (i.Cpu >= 0)
            {
                AddSeg("CPU: ", CDim);
                AddSeg(i.Cpu + "%", i.Cpu >= 90 ? CBad : (i.Cpu >= 75 ? CWarn : CFg));
                if (i.CpuTemp.HasValue) AddSeg(" (" + i.CpuTemp.Value.ToString("0") + " °C)", TempColor(i.CpuTemp.Value));
                AddSeg("     ", CFg);
            }
            else if (i.CpuTemp.HasValue)
            {
                AddSeg("ЦП: ", CDim);
                AddSeg(i.CpuTemp.Value.ToString("0") + " °C     ", TempColor(i.CpuTemp.Value));
            }
            if (i.RamTotalMb > 0) KV("RAM", ((i.RamTotalMb - i.RamFreeMb) / 1024.0).ToString("0.0") + " / " + (i.RamTotalMb / 1024.0).ToString("0.0") + " ГБ");
            if (i.DiskTotalGb > 0) KV("Диск C:", "свободно " + i.DiskFreeGb.ToString("0") + " из " + i.DiskTotalGb.ToString("0") + " ГБ");
            if (i.Mac != null) KV("MAC", i.Mac);
            Nl();
        }
        AddSeg(i.Port ? "✓ RDP 3389 доступен" : "✗ порт 3389 закрыт", i.Port ? CGood : CBad);
        AddSeg("     ", CFg);
        if (i.WmiError == null) AddSeg("✓ WMI (админ)", CGood);
        else AddSeg("✗ WMI: " + i.WmiError, CBad);
        if (!string.IsNullOrEmpty(i.DiskHealth))
        {
            AddSeg("     ", CFg);
            Color dc = i.DiskHealthSev == 2 ? CBad : (i.DiskHealthSev == 1 ? CWarn : CGood);
            string dp = i.DiskHealthSev == 2 ? "✗ Диски: " : (i.DiskHealthSev == 1 ? "⚠ Диски: " : "✓ Диски: ");
            AddSeg(dp + i.DiskHealth, dc);
        }
        Nl();
        if (w7)
        {
            if (mode == 0 && i.Build > 0) AddSeg("• Сборка " + i.Build + " (ниже 8.1): shadow недоступен, используется удалённый помощник", CWarn);
            else AddSeg("• Режим: удалённый помощник (msra). Нужно согласие пользователя", CWarn);
        }
        else if (i.Shadow.HasValue)
        {
            int v = i.Shadow.Value;
            bool needConsent = (v == 1 || v == 3);
            string t;
            Color c = CGood;
            switch (v)
            {
                case 0: t = "✗ Shadow запрещён политикой (0). Действия → Питание и обслуживание → Включить Shadow"; c = CBad; break;
                case 1: t = "• Shadow: управление с согласием пользователя"; c = CWarn; break;
                case 2: t = "✓ Shadow: управление без согласия"; break;
                case 3: t = "• Shadow: только просмотр, с согласием"; c = CWarn; break;
                case 4: t = "✓ Shadow: только просмотр без согласия"; break;
                default: t = "Shadow: значение политики " + v; c = CDim; break;
            }
            AddSeg(t, c);
            if (needConsent && chkNoConsent.Checked) AddSeg("  (согласие всё равно запросят)", CWarn);
        }
        else if (i.WmiError == null)
            AddSeg("• Политика Shadow не задана (по умолчанию: управление с согласием)", CDim);
        string note;
        if (notes.TryGetValue(pc.ToUpperInvariant(), out note) && note.Length > 0)
        {
            Nl();
            AddSeg("✎ " + note, CWarn);
        }
    }

    void Find()
    {
        string pc = GetPc();
        if (pc == null) return;
        int mode = modeIdx;
        int gen = Interlocked.Increment(ref findGen);
        btnFind.Enabled = false;
        btnFind.Text = "Поиск...";
        list.Items.Clear();
        detWin7 = false;
        UpdateButtons();
        rtb.Clear();
        AddSeg("Проверяю " + pc + " ...", CDim);
        SetStatus("Проверяю " + pc + " ...", CDim);
        new Thread(delegate()
        {
            Info inf = Gather(pc, false);
            bool w7 = mode == 2 || (mode == 0 && inf.Build > 0 && inf.Build < 9600);
            string output = null;
            int qCode = 0;
            List<Sess> found = new List<Sess>();
            Dictionary<string, string> idle = new Dictionary<string, string>();
            if (!w7)
            {
                qCode = RunEx("query.exe", "session /server:" + pc, out output, 25000);
                if (qCode >= 0)
                {
                    found = Parse(output);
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
                }
            }
            try
            {
                BeginInvoke(new Action(delegate
                {
                    if (gen != findGen) return; // устаревший результат — игнорируем
                    btnFind.Enabled = true;
                    btnFind.Text = "Найти";
                    detWin7 = mode == 0 && w7;
                    ApplyMode(false);
                    ShowInfo(inf, pc, w7, mode);
                    if (inf.Mac != null) { macs[pc.ToUpperInvariant()] = inf.Mac; SaveMacs(); }
                    if (inf.Up || inf.Os != null || found.Count > 0) RememberPc(pc);
                    list.BeginUpdate();
                    foreach (var x in found)
                    {
                        string iv;
                        idle.TryGetValue(x.Id, out iv);
                        var it = new ListViewItem(x.Id);
                        it.SubItems.Add(x.User);
                        it.SubItems.Add(x.State);
                        it.SubItems.Add(iv ?? "");
                        it.SubItems.Add(x.Name);
                        string st = x.State.ToLowerInvariant();
                        it.Tag = st.StartsWith("act") || st.StartsWith("акт");
                        list.Items.Add(it);
                    }
                    list.EndUpdate();
                    if (w7)
                        SetStatus("Win7: нажмите «Предложить помощь» (удалённый помощник)", CWarn);
                    else if (found.Count == 0)
                    {
                        SetStatus(FormatQueryError(output, qCode), CBad);
                    }
                    else
                    {
                        int pick = 0;
                        for (int i = 0; i < list.Items.Count; i++)
                            if ((bool)list.Items[i].Tag) { pick = i; break; }
                        list.Items[pick].Selected = true;
                        list.Focus();
                        SetStatus("Найдено сессий: " + found.Count + ". Двойной клик или Enter — подключиться", CGood);
                    }
                    UpdateButtons();
                }));
            }
            catch { }
        }) { IsBackground = true }.Start();
    }

    void LaunchWithConn(string pc, string exe, string args, string busyText, string okText, string logKind, string logDetails, bool maximize)
    {
        SetStatus(busyText, CDim);
        new Thread(delegate()
        {
            string err = "";
            try
            {
                EnsureConn(pc);
                var proc = Process.Start(exe, args);
                if (proc != null)
                {
                    if (maximize) MaximizeWhenReady(proc);
                    else proc.Dispose();
                }
            }
            catch (Exception ex) { err = ex.Message; }
            try
            {
                BeginInvoke(new Action(delegate
                {
                    if (err.Length > 0) SetStatus("Ошибка: " + err, CBad);
                    else { Log(logKind, pc, logDetails); SetStatus(okText, CGood); }
                }));
            }
            catch { }
        }) { IsBackground = true }.Start();
    }

    void Connect()
    {
        string pc = GetPc();
        if (pc == null) return;
        if (Win7)
        {
            RememberPc(pc);
            LaunchWithConn(pc, "msra.exe", "/offerra " + pc,
                "Запускаю удалённый помощник для " + pc + " ...",
                "Запрос отправлен: msra /offerra " + pc,
                "msra", "offerra", false);
            return;
        }
        string id = SelectedId();
        if (id == null) return;
        string args = "/shadow:" + id + " /v:" + pc;
        if (chkNoConsent.Checked) args += " /noConsentPrompt";
        if (chkControl.Checked) args += " /control";
        string user = list.SelectedItems[0].SubItems[1].Text;
        LaunchWithConn(pc, "mstsc.exe", args,
            "Подключаюсь к " + pc + " ...",
            "Запущено: mstsc " + args,
            "shadow", "session " + id + " (" + user + ")" + (chkControl.Checked ? " control" : " view"), true);
    }

    void Screenshot()
    {
        string pc = GetPc(); if (pc == null) return;
        if (Win7) { SetStatus("В режиме Win7 используйте «Предложить помощь»", CWarn); return; }
        string id = SelectedId();
        if (id == null) { SetStatus("Сначала найдите и выберите сессию", CWarn); return; }
        string args = "/shadow:" + id + " /v:" + pc;
        if (chkNoConsent.Checked) args += " /noConsentPrompt";
        string user = list.SelectedItems[0].SubItems[1].Text;
        LaunchWithConn(pc, "mstsc.exe", args,
            "Открываю просмотр экрана " + pc + " ...",
            "Открыт просмотр экрана: " + pc + " (" + user + ")",
            "shadow-view", "session " + id + " (" + user + ") view-only", true);
    }

    void OpenC()
    {
        string pc = GetPc(); if (pc == null) return;
        LaunchWithConn(pc, "explorer.exe", "\\\\" + pc + "\\c$",
            "Подключаюсь к \\\\" + pc + "\\c$ ...",
            "Открываю \\\\" + pc + "\\c$",
            "c$", "", false);
    }

    void OpenMgmt()
    {
        string pc = GetPc(); if (pc == null) return;
        LaunchWithConn(pc, "mmc.exe", "compmgmt.msc /computer=" + pc,
            "Открываю управление " + pc + " ...",
            "Управление компьютером: " + pc,
            "compmgmt", "", false);
    }

    void OpenRdp()
    {
        string pc = GetPc(); if (pc == null) return;
        LaunchWithConn(pc, "mstsc.exe", "/v:" + pc + " /f",
            "Открываю RDP к " + pc + " ...",
            "Обычный RDP: " + pc,
            "rdp", "", false);
    }

    void SendMsg()
    {
        string pc = GetPc(); string id = SelectedId();
        if (pc == null || id == null) return;
        string text = Prompt("Сообщение пользователю", "Текст сообщения для сессии " + id + " на " + pc + ":", null, "", "Отправить");
        if (string.IsNullOrWhiteSpace(text)) return;
        text = SafeQuoteArg(text);
        if (text.Length == 0) return;
        SetStatus("Отправляю сообщение ...", CDim);
        new Thread(delegate()
        {
            string o = Run("msg.exe", id + " /server:" + pc + " /time:0 \"" + text + "\"").Trim();
            try
            {
                BeginInvoke(new Action(delegate
                {
                    Log("msg", pc, "session " + id + ": " + text);
                    if (o.Length == 0) SetStatus("Сообщение отправлено", CGood);
                    else SetStatus(o.Replace("\r", " ").Replace("\n", " "), CBad);
                }));
            }
            catch { }
        }) { IsBackground = true }.Start();
    }

    void Logoff()
    {
        string pc = GetPc(); string id = SelectedId();
        if (pc == null || id == null) return;
        string user = list.SelectedItems[0].SubItems[1].Text;
        var r = MessageBox.Show(this,
            "Завершить сессию " + id + " (" + user + ") на " + pc + "?\nНесохранённые данные пользователя будут потеряны.",
            "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (r != DialogResult.Yes) return;
        SetStatus("Завершаю сессию ...", CDim);
        new Thread(delegate()
        {
            string o = Run("logoff.exe", id + " /server:" + pc).Trim();
            try
            {
                BeginInvoke(new Action(delegate
                {
                    Log("logoff", pc, "session " + id + " (" + user + ")" + (o.Length > 0 ? " ERR " + o : ""));
                    if (o.Length == 0) { SetStatus("Сессия " + id + " завершена", CGood); Find(); }
                    else SetStatus(o.Replace("\r", " ").Replace("\n", " "), CBad);
                }));
            }
            catch { }
        }) { IsBackground = true }.Start();
    }

    // ---------- передача файлов ----------
    void SendFiles()
    {
        string pc = GetPc(); if (pc == null) return;
        string[] files;
        using (var d = new OpenFileDialog { Multiselect = true, Title = "Файлы для отправки на " + pc })
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            files = d.FileNames;
        }
        string dest = Prompt("Отправить на " + pc, "Папка на ПК (локальный путь, например C:\\Temp):", null, @"C:\Temp", "Отправить");
        if (string.IsNullOrWhiteSpace(dest)) return;
        dest = dest.Trim().TrimEnd('\\');
        string unc = Unc(pc, dest);
        if (unc == null) { SetStatus("Укажите путь вида C:\\Папка", CBad); return; }
        SetStatus("Отправляю файлы на " + pc + " ...", CDim);
        new Thread(delegate()
        {
            string err = "";
            int sent = 0;
            try
            {
                EnsureConn(pc);
                Directory.CreateDirectory(unc);
                var exist = new List<string>();
                foreach (var f in files) if (File.Exists(Path.Combine(unc, Path.GetFileName(f)))) exist.Add(Path.GetFileName(f));
                bool go = true;
                if (exist.Count > 0)
                    Invoke(new Action(delegate
                    {
                        go = MessageBox.Show(this, "На " + pc + " уже есть: " + string.Join(", ", exist.ToArray()) + "\nПерезаписать?",
                            "Файлы существуют", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                    }));
                if (!go) { BeginInvoke(new Action(delegate { SetStatus("Отправка отменена", CWarn); })); return; }
                foreach (var f in files)
                {
                    CopyWithProgress(f, Path.Combine(unc, Path.GetFileName(f)),
                        delegate(string t) { try { BeginInvoke(new Action(delegate { SetStatus("→ " + pc + "  " + t, CDim); })); } catch { } });
                    sent++;
                }
            }
            catch (Exception ex) { err = ShortErr(ex); }
            try
            {
                BeginInvoke(new Action(delegate
                {
                    Log("send-file", pc, sent + " файл(ов) -> " + dest + (err.Length > 0 ? " ERR " + err : ""));
                    if (err.Length > 0) { SetStatus("Ошибка отправки: " + err, CBad); return; }
                    SetStatus("Отправлено файлов: " + sent + " → " + pc + ":" + dest, CGood);
                }));
            }
            catch { }
        }) { IsBackground = true }.Start();
    }

    void FetchFiles()
    {
        string pc = GetPc(); if (pc == null) return;
        EnsureConn(pc);
        string[] files;
        using (var d = new OpenFileDialog
        {
            Multiselect = true,
            Title = "Выберите файлы на " + pc,
            InitialDirectory = "\\\\" + pc + "\\C$\\Users",
            CheckFileExists = true,
            DereferenceLinks = false
        })
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            files = d.FileNames;
        }
        string folder;
        using (var fb = new FolderBrowserDialog { Description = "Куда сохранить файлы с " + pc })
        {
            if (fb.ShowDialog(this) != DialogResult.OK) return;
            folder = fb.SelectedPath;
        }
        SetStatus("Забираю файлы с " + pc + " ...", CDim);
        new Thread(delegate()
        {
            string err = "";
            int got = 0;
            try
            {
                foreach (var f in files)
                {
                    string name = Path.GetFileName(f);
                    string target = Path.Combine(folder, name);
                    int k = 1;
                    while (File.Exists(target))
                        target = Path.Combine(folder, Path.GetFileNameWithoutExtension(name) + " (" + (k++) + ")" + Path.GetExtension(name));
                    CopyWithProgress(f, target,
                        delegate(string t) { try { BeginInvoke(new Action(delegate { SetStatus("← " + pc + "  " + t, CDim); })); } catch { } });
                    got++;
                }
            }
            catch (Exception ex) { err = ShortErr(ex); }
            try
            {
                BeginInvoke(new Action(delegate
                {
                    Log("fetch-file", pc, got + " файл(ов) <- " + (files.Length > 0 ? files[0] : "") + (err.Length > 0 ? " ERR " + err : ""));
                    if (err.Length > 0) SetStatus("Ошибка: " + err, CBad);
                    else SetStatus("Получено файлов: " + got + " → " + folder, CGood);
                }));
            }
            catch { }
        }) { IsBackground = true }.Start();
    }

    // ---------- удалённые действия ----------
    void Bg(string busy, string ok, string action, string pc, Func<string> work, Action after)
    {
        SetStatus(busy, CDim);
        new Thread(delegate()
        {
            string err = "";
            try { err = work() ?? ""; } catch (Exception ex) { err = ShortErr(ex); }
            try
            {
                BeginInvoke(new Action(delegate
                {
                    Log(action, pc, err.Length == 0 ? "ok" : "ERR " + err);
                    if (err.Length == 0) { SetStatus(ok, CGood); if (after != null) after(); }
                    else SetStatus(err.Replace("\r", " ").Replace("\n", " "), CBad);
                }));
            }
            catch { }
        }) { IsBackground = true }.Start();
    }

    void PowerAction(bool reboot)
    {
        string pc = GetPc(); if (pc == null) return;
        string what = reboot ? "перезагрузить" : "выключить";
        if (MessageBox.Show(this, "Вы уверены, что хотите " + what + " " + pc + "?\nПользователь получит предупреждение за 30 секунд.",
            "Подтверждение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        string args = (reboot ? "/r" : "/s") + " /t 30 /m \\\\" + pc + " /c \"Administrator request\"";
        Bg((reboot ? "Перезагружаю " : "Выключаю ") + pc + " ...", reboot ? "Перезагрузка через 30 секунд" : "Выключение через 30 секунд",
            reboot ? "reboot" : "shutdown", pc, delegate { return Run("shutdown.exe", args).Trim(); }, null);
    }

    void CancelPower()
    {
        string pc = GetPc(); if (pc == null) return;
        Bg("Отменяю ...", "Перезагрузка/выключение отменены", "cancel-power", pc, delegate { return Run("shutdown.exe", "/a /m \\\\" + pc).Trim(); }, null);
    }

    void GpUpdate()
    {
        string pc = GetPc(); if (pc == null) return;
        Bg("Запускаю gpupdate на " + pc + " ...", "gpupdate /force запущен на " + pc, "gpupdate", pc,
            delegate { return RemoteCmd(pc, "gpupdate.exe /force"); }, null);
    }

    void EnableShadow()
    {
        string pc = GetPc(); if (pc == null) return;
        uint val = chkControl.Checked ? (chkNoConsent.Checked ? 2u : 1u) : (chkNoConsent.Checked ? 4u : 3u);
        if (MessageBox.Show(this,
            "На " + pc + " будет записано:\n• Shadow=" + val + " в политику Terminal Services\n• AllowRemoteRPC=1 (для удалённого запроса сеансов)\n• правило брандмауэра для RdpSa.exe\n\n" +
            "Если параметр Shadow задаётся доменной политикой, она может его перезаписать.\nПродолжить?",
            "Включить shadow", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Bg("Настраиваю " + pc + " ...", "Shadow и AllowRemoteRPC включены на " + pc + " (Shadow=" + val + "). Нажмите «Найти» для проверки", "enable-shadow", pc,
            delegate
            {
                uint rv = RegWrite(pc, PolKey, "Shadow", val);
                if (rv != 0) return "Не удалось записать реестр, код " + rv;
                try { RegWrite(pc, @"SYSTEM\CurrentControlSet\Control\Terminal Server", "AllowRemoteRPC", 1u); } catch { }
                string fw = RemoteCmd(pc, "netsh.exe advfirewall firewall add rule name=\"Remote Desktop Shadow (ShadowRDP)\" dir=in action=allow " +
                    "program=\"%SystemRoot%\\system32\\RdpSa.exe\" enable=yes profile=any protocol=TCP");
                return fw.Length > 0 ? "Реестр записан, но брандмауэр: " + fw : "";
            }, null);
    }

    void Wake(string pc)
    {
        string mac;
        macs.TryGetValue(pc.ToUpperInvariant(), out mac);
        if (string.IsNullOrEmpty(mac))
        {
            mac = Prompt("Wake-on-LAN", "MAC-адрес ПК " + pc + " (AA:BB:CC:DD:EE:FF):", null, "", "Разбудить");
            if (string.IsNullOrWhiteSpace(mac)) return;
        }
        string hex = Regex.Replace(mac, "[^0-9A-Fa-f]", "");
        if (hex.Length != 12) { SetStatus("Неверный MAC-адрес", CBad); return; }
        string err = SendMagic(hex);
        if (err.Length > 0) { SetStatus("WoL: " + err, CBad); return; }
        string nice = hex.ToUpperInvariant();
        macs[pc.ToUpperInvariant()] = Regex.Replace(nice, "(.{2})(?!$)", "$1:");
        SaveMacs();
        Log("wol", pc, nice);
        SetStatus("Magic packet отправлен для " + pc + ". ПК включится через 10-60 секунд", CGood);
    }

    // ---------- смена учётной записи (проверка подключения в фоне) ----------
    void AskCred()
    {
        using (var f = MakeDlg("Подключаться как...", 450, 260, 450, 260))
        {
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MaximizeBox = false; f.MinimizeBox = false;
            var l1 = new Label { Text = "Пользователь (ДОМЕН\\имя или ПК\\имя)", AutoSize = false, Size = new Size(410, 22), Location = new Point(20, 14), ForeColor = CDim, Font = fSmall };
            var tu = new TextBox { Location = new Point(20, 40), Size = new Size(410, 28), BackColor = CField, ForeColor = CFg, BorderStyle = BorderStyle.FixedSingle, Text = credUser ?? "" };
            var l2 = new Label { Text = "Пароль", AutoSize = false, Size = new Size(410, 22), Location = new Point(20, 80), ForeColor = CDim, Font = fSmall };
            var tp = new TextBox { Location = new Point(20, 106), Size = new Size(410, 28), BackColor = CField, ForeColor = CFg, BorderStyle = BorderStyle.FixedSingle, UseSystemPasswordChar = true };
            var note = new Label { Text = "Пароль хранится только в памяти до закрытия программы или сброса. Действует для WMI, файлов, query/schtasks/shutdown и mstsc.", AutoSize = false, Size = new Size(410, 48), Location = new Point(20, 144), ForeColor = CDim, Font = fSmall };
            var ok = MakeButton("Применить", CAccent, Color.White);
            ok.Location = new Point(300, 206); ok.Size = new Size(130, 36); ok.DialogResult = DialogResult.OK;
            var cancel = MakeButton("Отмена", CTool, CFg);
            cancel.Location = new Point(200, 206); cancel.Size = new Size(92, 36); cancel.DialogResult = DialogResult.Cancel;
            f.Controls.AddRange(new Control[] { l1, tu, l2, tp, note, ok, cancel });
            f.AcceptButton = ok; f.CancelButton = cancel;
            if (f.ShowDialog(this) != DialogResult.OK) return;
            string u = tu.Text.Trim();
            if (u.Length == 0) { SetStatus("Имя пользователя не задано", CWarn); return; }
            if (credUser != null) ClearCred();
            SetCred(u, tp.Text);
            Log("cred-set", "-", "учётная запись: " + u);
            UpdateCredUi();
            string pc = txtPc.Text.Trim();
            if (IsValidHost(pc) && !IsLocalPc(pc))
            {
                SetStatus("Проверяю учётные данные на " + pc + " ...", CDim);
                new Thread(delegate()
                {
                    string err = EnsureConn(pc);
                    try
                    {
                        BeginInvoke(new Action(delegate
                        {
                            if (err.Length > 0) SetStatus("Учётные данные заданы, но вход на " + pc + " не удался: " + err, CBad);
                            else SetStatus("Подключение к ПК теперь под " + u, CGood);
                        }));
                    }
                    catch { }
                }) { IsBackground = true }.Start();
            }
            else SetStatus("Подключение к ПК теперь под " + u, CGood);
        }
    }

    void ResetCred()
    {
        ClearCred();
        Log("cred-clear", "-", "");
        UpdateCredUi();
        SetStatus("Снова работаю под текущим пользователем", CGood);
    }

    void UpdateCredUi()
    {
        if (miCredReset != null) miCredReset.Enabled = credUser != null;
        if (miCred != null) miCred.Text = credUser == null ? "Подключаться как другой пользователь..." : "Подключаться как: " + credUser + " (изменить...)";
        if (lblCredBadge != null)
        {
            lblCredBadge.Visible = credUser != null;
            lblCredBadge.Text = credUser != null ? "👤 " + credUser : "";
        }
        Text = credUser == null ? "Shadow RDP" : "Shadow RDP — как " + credUser;
    }

    // ---------- уведомление, когда ПК появится в сети ----------
    void WatchTick()
    {
        string[] names;
        lock (watchOnline)
        {
            if (watchOnline.Count == 0)
            {
                if (watchTimer != null) watchTimer.Stop();
                return;
            }
            names = new string[watchOnline.Count];
            watchOnline.CopyTo(names);
        }
        RunLimited(names, 8, delegate { return IsDisposed; }, delegate(string nm)
        {
            string ip, info;
            if (!PingHost(nm, 1500, out ip, out info)) return;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    bool was, empty;
                    lock (watchOnline) { was = watchOnline.Remove(nm); empty = watchOnline.Count == 0; }
                    if (!was) return;
                    if (empty && watchTimer != null) watchTimer.Stop();
                    if (ni != null) ni.ShowBalloonTip(8000, "ПК в сети", nm + " теперь доступен (" + ip + ")", ToolTipIcon.Info);
                    SetStatus(nm + " появился в сети", CGood);
                    Log("watch-online", nm, "online " + ip);
                }));
            }
            catch { }
        }, null);
    }

    void WatchPc()
    {
        string pc = GetPc(); if (pc == null) return;
        bool nowOff, empty;
        lock (watchOnline)
        {
            nowOff = watchOnline.Remove(pc);
            if (!nowOff) watchOnline.Add(pc);
            empty = watchOnline.Count == 0;
        }
        if (nowOff)
        {
            if (empty && watchTimer != null) watchTimer.Stop();
            SetStatus("Слежение за " + pc + " отключено", CDim);
            return;
        }
        if (watchTimer == null)
        {
            watchTimer = new System.Windows.Forms.Timer { Interval = 15000 };
            watchTimer.Tick += delegate { WatchTick(); };
        }
        if (!watchTimer.Enabled) watchTimer.Start();
        SetStatus("Слежу за " + pc + ": уведомлю из трея, когда появится в сети (проверка каждые 15 с)", CGood);
        Log("watch-start", pc, "");
        WatchTick();
    }

    // ---------- точка входа ----------
    [STAThread]
    static void Main(string[] argv)
    {
        var args = new List<string>(argv);
        if (args.Contains("--uninstall")) { Application.EnableVisualStyles(); Uninstall(); return; }

        // Корректное ожидание завершения старого процесса при перезапуске / обновлении
        int wpIdx = args.IndexOf("--wait-pid");
        if (wpIdx >= 0 && wpIdx + 1 < args.Count)
        {
            int oldPid;
            if (int.TryParse(args[wpIdx + 1], out oldPid))
            {
                try { using (var op = Process.GetProcessById(oldPid)) op.WaitForExit(6000); } catch { }
            }
            args.RemoveAt(wpIdx + 1);
            args.RemoveAt(wpIdx);
        }
        if (args.Remove("--restart")) Thread.Sleep(300);
        try { File.Delete(Application.ExecutablePath + ".old"); } catch { }

        bool created;
        appMutex = new Mutex(true, "ShadowRDP_SingleInstance_8f3a", out created);
        if (!created)
        {
            PostMessage((IntPtr)0xFFFF, WM_SHOWME, IntPtr.Zero, IntPtr.Zero);
            return;
        }

        LoadSettings();
        SetTheme(GetSetting("theme") != "light");

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
        {
            LogError("UI-поток", e.Exception);
            MessageBox.Show("Произошла ошибка, программа продолжит работу.\n\n" + e.Exception.Message + "\n\nПодробности записаны в\n" + ErrFile,
                "Shadow RDP", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        };
        AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
        {
            LogError("фоновый поток" + (e.IsTerminating ? " (аварийное завершение)" : ""), e.ExceptionObject as Exception);
        };

#if DEBUG
        if (args.Remove("--credtest"))
        {
            string host = args.Count > 0 ? args[0] : "";
            SetCred("nouser_test", "wrong");
            string r = EnsureConn(host);
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "srdp_credtest.txt"), "host=" + host + "\r\nresult=" + (r.Length == 0 ? "OK" : r) + "\r\n");
            return;
        }
#endif

        var f = new MainForm();
        if (args.Remove("--tray")) f.Shown += delegate { f.BeginInvoke(new Action(f.Hide)); };
        f.Shown += delegate
        {
            string last = GetSetting("lastUpdateCheck");
            DateTime dt;
            if (UpdateRepo.Length > 0 && !(last != null && DateTime.TryParse(last, null, System.Globalization.DateTimeStyles.RoundtripKind, out dt) && (DateTime.Now - dt).TotalHours < 20))
            {
                var t = new System.Windows.Forms.Timer { Interval = 8000 };
                t.Tick += delegate { t.Stop(); t.Dispose(); if (!f.IsDisposed) f.CheckUpdates(false); };
                t.Start();
            }
        };
        if (args.Remove("--checkupdate")) f.Shown += delegate { f.BeginInvoke(new Action(delegate { f.CheckUpdates(true); })); };
#if DEBUG
        if (args.Remove("--crash")) f.Shown += delegate { f.BeginInvoke(new Action(delegate { throw new InvalidOperationException("тестовое исключение"); })); };
#endif
        if (args.Remove("--finduser")) f.Shown += delegate { f.BeginInvoke(new Action(f.FindUser)); };
        if (args.Remove("--checkgroup")) f.Shown += delegate { if (f.tree.Nodes.Count > 0) f.tree.SelectedNode = f.tree.Nodes[0]; f.BeginInvoke(new Action(f.CheckGroup)); };
        if (args.Remove("--importad")) f.Shown += delegate { f.BeginInvoke(new Action(f.ImportAd)); };
        if (args.Remove("--hw")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowHardware)); };
        if (args.Remove("--net")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowNetwork)); };
        if (args.Remove("--printers")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowPrinters)); };
        if (args.Remove("--sessions")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowSessions)); };
        if (args.Remove("--admins")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowAdmins)); };
        if (args.Remove("--updates")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowUpdates)); };
        if (args.Remove("--shares")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowShares)); };
        if (args.Remove("--tasks")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowTasks)); };
        if (args.Remove("--rdplog")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowRdpLogins)); };
        if (args.Remove("--powertimer")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowPowerTimer)); };
        if (args.Remove("--compare")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.TestOther = "127.0.0.1"; f.BeginInvoke(new Action(f.ShowCompare)); };
        if (args.Remove("--lic")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowLicenses)); };
        if (args.Remove("--inv")) f.Shown += delegate { if (f.tree.Nodes.Count > 0) f.tree.SelectedNode = f.tree.Nodes[0]; f.BeginInvoke(new Action(f.ShowInventory)); };
        if (args.Remove("--procs")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.Procs)); };
        if (args.Remove("--services")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowServices)); };
        if (args.Remove("--autostart")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowAutostart)); };
        if (args.Remove("--events")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowEvents)); };
        if (args.Remove("--logons")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowLastLogons)); };
        if (args.Remove("--temp")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowTempClean)); };
        if (args.Remove("--aduser")) f.Shown += delegate { f.BeginInvoke(new Action(f.ShowAdUser)); };
        if (args.Remove("--hosts")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowHosts)); };
        if (args.Remove("--scripts")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowScripts)); };
        if (args.Remove("--install")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowRemoteInstall)); };
        if (args.Remove("--bsod")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowBsod)); };
        if (args.Remove("--ping")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowLivePing)); };
        if (args.Remove("--sec")) f.Shown += delegate { f.txtPc.Text = "localhost"; f.BeginInvoke(new Action(f.ShowSecurity)); };
        bool shot = args.Remove("--shot");
        if (args.Count > 0) f.Shown += delegate { f.txtPc.Text = args[0]; f.Find(); };
        if (shot) f.Shown += delegate { f.BeginInvoke(new Action(f.Screenshot)); };
        Application.Run(f);
        GC.KeepAlive(appMutex);
    }
}
