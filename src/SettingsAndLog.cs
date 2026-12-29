using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;

partial class MainForm
{
    // ---------- файлы и настройки ----------
    static readonly string Dir = Environment.GetEnvironmentVariable("SHADOWRDP_DATA") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ShadowRDP");
    static string HistoryFile { get { return Path.Combine(Dir, "history.txt"); } }
    static string PcsFile { get { return Path.Combine(Dir, "pcs.txt"); } }
    static string MacsFile { get { return Path.Combine(Dir, "macs.txt"); } }
    static string LogFile { get { return Path.Combine(Dir, "log.txt"); } }
    static string NotesFile { get { return Path.Combine(Dir, "notes.txt"); } }
    static string SettingsFile { get { return Path.Combine(Dir, "settings.ini"); } }
    static string ErrFile { get { return Path.Combine(Dir, "errors.txt"); } }

    const long MaxLogBytes = 5L * 1024 * 1024; // ротация логов при превышении 5 МБ

    static readonly object settingsLock = new object();
    static readonly object logLock = new object();
    static readonly Dictionary<string, string> Settings = new Dictionary<string, string>();

    public static string GetSetting(string key)
    {
        lock (settingsLock)
        {
            string v;
            return Settings.TryGetValue(key, out v) ? v : null;
        }
    }

    public static void SetSetting(string key, string val)
    {
        lock (settingsLock)
        {
            if (val == null) Settings.Remove(key);
            else Settings[key] = val;
        }
    }

    public static void LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsFile)) return;
            var lines = File.ReadAllLines(SettingsFile, Encoding.UTF8);
            lock (settingsLock)
            {
                foreach (var l in lines)
                {
                    int i = l.IndexOf('=');
                    if (i > 0) Settings[l.Substring(0, i)] = l.Substring(i + 1);
                }
            }
        }
        catch { }
    }

    static void WriteAllLinesAtomic(string path, string[] lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string tmp = path + ".tmp";
        File.WriteAllLines(tmp, lines, Encoding.UTF8);
        File.Copy(tmp, path, true);
        try { File.Delete(tmp); } catch { }
    }

    static void SaveSettings()
    {
        try
        {
            string[] arr;
            lock (settingsLock)
            {
                var lines = new List<string>(Settings.Count);
                foreach (var kv in Settings) lines.Add(kv.Key + "=" + kv.Value);
                arr = lines.ToArray();
            }
            WriteAllLinesAtomic(SettingsFile, arr);
        }
        catch { }
    }

    static void RotateIfLarge(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            if (fi.Exists && fi.Length > MaxLogBytes)
            {
                string prev = path + ".prev";
                if (File.Exists(prev)) File.Delete(prev);
                File.Move(path, prev);
            }
        }
        catch { }
    }

    static void Log(string action, string pc, string details)
    {
        try
        {
            lock (logLock)
            {
                Directory.CreateDirectory(Dir);
                RotateIfLarge(LogFile);
                string reason = ReasonField;
                File.AppendAllText(LogFile,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " | " + Environment.UserDomainName + "\\" + Environment.UserName +
                    " | " + action + " | " + pc + " | " + details +
                    (reason.Length > 0 ? " | причина: " + reason : "") + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch { }
    }

    static void LogError(string where, Exception ex)
    {
        try
        {
            lock (logLock)
            {
                Directory.CreateDirectory(Dir);
                RotateIfLarge(ErrFile);
                File.AppendAllText(ErrFile,
                    "=== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " | " + where + " | " + Environment.OSVersion.VersionString +
                    " | " + Environment.UserDomainName + "\\" + Environment.UserName + Environment.NewLine +
                    (ex == null ? "(нет данных)" : ex.ToString()) + Environment.NewLine + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch { }
    }

    // Чтение последних N строк без загрузки всего файла в память
    static string ReadTailLines(string path, int maxLines)
    {
        if (!File.Exists(path)) return "";
        const int maxBytes = 512 * 1024; // достаточно для ~3000-5000 строк
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            bool truncated = fs.Length > maxBytes;
            if (truncated) fs.Seek(-maxBytes, SeekOrigin.End);
            using (var sr = new StreamReader(fs, Encoding.UTF8))
            {
                if (truncated) sr.ReadLine(); // пропускаем обрезанную первую строку
                var q = new Queue<string>(maxLines + 1);
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    q.Enqueue(line);
                    if (q.Count > maxLines) q.Dequeue();
                }
                var sb = new StringBuilder();
                foreach (var l in q) sb.AppendLine(l);
                return sb.ToString();
            }
        }
    }

    // ---------- история / список ПК / MAC / заметки ----------
    void LoadHistory()
    {
        try
        {
            if (File.Exists(HistoryFile))
                foreach (var l in File.ReadAllLines(HistoryFile, Encoding.UTF8))
                    if (l.Trim().Length > 0) history.Add(l.Trim());
        }
        catch { }
        RefreshAuto();
    }

    void RefreshAuto()
    {
        var src = new AutoCompleteStringCollection();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var all = new List<string>();
        foreach (var h in history) if (seen.Add(h)) all.Add(h);
        foreach (var p in pcs) if (seen.Add(p.Name)) all.Add(p.Name);
        src.AddRange(all.ToArray());
        txtPc.AutoCompleteCustomSource = src;
    }

    void RememberPc(string pc)
    {
        history.RemoveAll(delegate(string x) { return string.Equals(x, pc, StringComparison.OrdinalIgnoreCase); });
        history.Insert(0, pc);
        if (history.Count > 30) history.RemoveRange(30, history.Count - 30);
        try { WriteAllLinesAtomic(HistoryFile, history.ToArray()); } catch { }
        RefreshAuto();
    }

    void LoadPcs()
    {
        try
        {
            if (File.Exists(PcsFile))
                foreach (var l in File.ReadAllLines(PcsFile, Encoding.UTF8))
                {
                    var p = l.Split('|');
                    if (p.Length == 2 && p[1].Trim().Length > 0) pcs.Add(new PcEntry { Group = p[0].Trim(), Name = p[1].Trim() });
                }
        }
        catch { }
        BuildTree();
    }

    void SavePcs()
    {
        try
        {
            var lines = new List<string>(pcs.Count);
            foreach (var p in pcs) lines.Add(p.Group + "|" + p.Name);
            WriteAllLinesAtomic(PcsFile, lines.ToArray());
        }
        catch { }
    }

    void LoadNotes()
    {
        try
        {
            if (File.Exists(NotesFile))
                foreach (var l in File.ReadAllLines(NotesFile, Encoding.UTF8))
                {
                    int i = l.IndexOf('|');
                    if (i > 0) notes[l.Substring(0, i)] = l.Substring(i + 1);
                }
        }
        catch { }
    }

    void SaveNotes()
    {
        try
        {
            var lines = new List<string>(notes.Count);
            foreach (var kv in notes) if (kv.Value.Length > 0) lines.Add(kv.Key + "|" + kv.Value);
            WriteAllLinesAtomic(NotesFile, lines.ToArray());
        }
        catch { }
    }

    void EditNote()
    {
        var n = tree.SelectedNode;
        var pe = n != null ? n.Tag as PcEntry : null;
        if (pe == null) return;
        string key = pe.Name.ToUpperInvariant(), cur;
        notes.TryGetValue(key, out cur);
        string v = Prompt("Заметка", "Заметка про " + pe.Name + " (пусто - удалить):", null, cur ?? "", "Сохранить");
        if (v == null) return;
        v = v.Replace("\r", " ").Replace("\n", " ").Trim();
        if (v.Length == 0) notes.Remove(key); else notes[key] = v;
        SaveNotes();
        BuildTree();
        SetStatus(v.Length == 0 ? "Заметка удалена" : "Заметка сохранена: " + pe.Name, CGood);
    }

    void LoadMacs()
    {
        try
        {
            if (File.Exists(MacsFile))
                foreach (var l in File.ReadAllLines(MacsFile, Encoding.UTF8))
                {
                    var p = l.Split('|');
                    if (p.Length == 2) macs[p[0]] = p[1];
                }
        }
        catch { }
    }

    void SaveMacs()
    {
        try
        {
            var lines = new List<string>(macs.Count);
            foreach (var kv in macs) lines.Add(kv.Key + "|" + kv.Value);
            WriteAllLinesAtomic(MacsFile, lines.ToArray());
        }
        catch { }
    }

    List<string> GroupNames()
    {
        var groups = new List<string>();
        foreach (var p in pcs) if (!groups.Contains(p.Group)) groups.Add(p.Group);
        return groups;
    }

    void AddCurrent()
    {
        string pc = GetPc();
        if (pc == null) return;
        foreach (var p in pcs)
            if (string.Equals(p.Name, pc, StringComparison.OrdinalIgnoreCase)) { SetStatus(pc + " уже в списке", CWarn); return; }
        var groups = GroupNames();
        if (groups.Count == 0) groups.Add("Избранное");
        string g = Prompt("Добавить в список", "Группа для " + pc + " (выберите или введите новую):", groups.ToArray(), groups[0], "Добавить");
        if (string.IsNullOrWhiteSpace(g)) return;
        g = g.Replace("|", " ").Trim();
        if (g.Length == 0) return;
        pcs.Add(new PcEntry { Group = g, Name = pc });
        SavePcs();
        BuildTree();
        RefreshOnline();
        SetStatus(pc + " добавлен в группу «" + g + "»", CGood);
    }

    void MovePcToGroup()
    {
        var n = tree.SelectedNode;
        var pe = n != null ? n.Tag as PcEntry : null;
        if (pe == null) return;
        var groups = GroupNames();
        string g = Prompt("Перенести в группу", "Новая группа для " + pe.Name + ":", groups.ToArray(), pe.Group, "Перенести");
        if (string.IsNullOrWhiteSpace(g)) return;
        g = g.Replace("|", " ").Trim();
        if (g.Length == 0 || g == pe.Group) return;
        pe.Group = g;
        SavePcs();
        BuildTree();
        SetStatus(pe.Name + " перенесён в группу «" + g + "»", CGood);
    }

    void RenameGroup()
    {
        var n = tree.SelectedNode;
        string tag = n != null ? n.Tag as string : null;
        if (tag == null || !tag.StartsWith("g:")) return;
        string oldG = tag.Substring(2);
        string newG = Prompt("Переименовать группу", "Новое название для группы «" + oldG + "»:", null, oldG, "Сохранить");
        if (string.IsNullOrWhiteSpace(newG)) return;
        newG = newG.Replace("|", " ").Trim();
        if (newG.Length == 0 || newG == oldG) return;
        foreach (var p in pcs) if (p.Group == oldG) p.Group = newG;
        SavePcs();
        BuildTree();
        SetStatus("Группа переименована: «" + oldG + "» → «" + newG + "»", CGood);
    }

    void DeleteNode()
    {
        var n = tree.SelectedNode;
        if (n == null) return;
        var pe = n.Tag as PcEntry;
        if (pe != null)
        {
            pcs.Remove(pe);
        }
        else
        {
            string g = ((string)n.Tag).Substring(2);
            int cnt = 0;
            foreach (var p in pcs) if (p.Group == g) cnt++;
            if (MessageBox.Show(this, "Удалить группу «" + g + "» и все ПК в ней (" + cnt + ")?", "Подтверждение",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            pcs.RemoveAll(delegate(PcEntry p) { return p.Group == g; });
        }
        SavePcs();
        BuildTree();
    }
}
