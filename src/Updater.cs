using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

partial class MainForm
{
    static string AppVersionText
    {
        get { var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version; return v.Major + "." + v.Minor + "." + v.Build; }
    }

    const string DefaultRepo = "kgrishaev/ShadowRDP";
    static string UpdateRepo
    {
        get
        {
            string r = GetSetting("updateRepo");
            return r != null ? r : DefaultRepo;
        }
    }

    UpdInfo pendingUpdate;

    static string NormRepo(string s)
    {
        s = (s ?? "").Trim();
        var m = Regex.Match(s, @"github\.com/([\w.\-]+)/([\w.\-]+?)(?:\.git)?(?:[/?#].*)?$", RegexOptions.IgnoreCase);
        if (m.Success) return m.Groups[1].Value + "/" + m.Groups[2].Value;
        return Regex.IsMatch(s, @"^[\w.\-]+/[\w.\-]+$") ? s : null;
    }

    static HttpWebRequest GhRequest(string url)
    {
        try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288; }
        catch { try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; } catch { } }
        var rq = (HttpWebRequest)WebRequest.Create(url);
        rq.UserAgent = "ShadowRDP-updater/" + AppVersionText;
        rq.Timeout = 20000; rq.ReadWriteTimeout = 60000;
        rq.Accept = "application/vnd.github+json";
        if (rq.Proxy != null) rq.Proxy.Credentials = CredentialCache.DefaultCredentials;
        return rq;
    }

    static string HttpGetString(string url)
    {
        using (var rs = GhRequest(url).GetResponse())
        using (var sr = new StreamReader(rs.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
    }

    // Парсинг ответа GitHub API через JavaScriptSerializer (без хрупких regex и с декодированием \uXXXX)
    static UpdInfo QueryLatest(string repo, out string err)
    {
        err = null;
        try
        {
            string json = HttpGetString("https://api.github.com/repos/" + repo + "/releases/latest");
            var ser = new JavaScriptSerializer();
            var root = ser.DeserializeObject(json) as Dictionary<string, object>;
            if (root == null) { err = "некорректный ответ GitHub API"; return null; }

            object tagObj;
            string tag = (root.TryGetValue("tag_name", out tagObj) ? Convert.ToString(tagObj) : "") ?? "";
            if (tag.Length == 0) { err = "в ответе GitHub нет tag_name"; return null; }

            var mv = Regex.Match(tag, @"(\d+)\.(\d+)(?:\.(\d+))?");
            if (!mv.Success) { err = "тег «" + tag + "» не похож на версию (нужен вид v1.2.3)"; return null; }

            var u = new UpdInfo
            {
                Tag = tag,
                Ver = new Version(int.Parse(mv.Groups[1].Value), int.Parse(mv.Groups[2].Value), mv.Groups[3].Success ? int.Parse(mv.Groups[3].Value) : 0)
            };

            object bodyObj;
            if (root.TryGetValue("body", out bodyObj) && bodyObj != null) u.Notes = Convert.ToString(bodyObj);

            string prefix = "https://github.com/" + repo + "/releases/download/";
            object assetsObj;
            var assets = root.TryGetValue("assets", out assetsObj) ? assetsObj as IEnumerable : null;
            if (assets != null)
            {
                foreach (var aObj in assets)
                {
                    var a = aObj as Dictionary<string, object>;
                    if (a == null) continue;
                    object urlObj, nameObj;
                    string url = a.TryGetValue("browser_download_url", out urlObj) ? Convert.ToString(urlObj) : "";
                    string name = a.TryGetValue("name", out nameObj) ? Convert.ToString(nameObj) : "";
                    if (!url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Equals("ShadowRDP.exe", StringComparison.OrdinalIgnoreCase)) u.ExeUrl = url;
                    else if (name.Equals("ShadowRDP.exe.sha256", StringComparison.OrdinalIgnoreCase)) u.ShaUrl = url;
                }
            }

            if (u.ExeUrl == null) { err = "в релизе " + u.Tag + " нет файла ShadowRDP.exe"; return null; }
            return u;
        }
        catch (WebException ex)
        {
            var hr = ex.Response as HttpWebResponse;
            err = hr != null && hr.StatusCode == HttpStatusCode.NotFound ? "репозиторий или релиз не найден (проверьте имя и что есть опубликованный релиз)" : ex.Message;
            return null;
        }
        catch (Exception ex) { err = ex.Message; return null; }
    }

    static string ApplyUpdate(UpdInfo u)
    {
        string dir = Path.Combine(Path.GetTempPath(), "ShadowRDP_update_" + Guid.NewGuid().ToString("N").Substring(0, 8));
        try
        {
            Directory.CreateDirectory(dir);
            string tmp = Path.Combine(dir, "ShadowRDP.exe");
            using (var rs = GhRequest(u.ExeUrl).GetResponse())
            using (var src = rs.GetResponseStream())
            using (var dst = File.Create(tmp)) { var buf = new byte[81920]; int n; while ((n = src.Read(buf, 0, buf.Length)) > 0) dst.Write(buf, 0, n); }
            var fi = new FileInfo(tmp);
            if (fi.Length < 100000) return "скачанный файл слишком мал (" + fi.Length + " байт)";
            using (var fs = File.OpenRead(tmp)) if (fs.ReadByte() != 'M' || fs.ReadByte() != 'Z') return "скачанный файл не является программой Windows";
            if (u.ShaUrl != null)
            {
                var mh = Regex.Match(HttpGetString(u.ShaUrl), "[0-9a-fA-F]{64}");
                if (!mh.Success) return "файл контрольной суммы в релизе нечитаем";
                string got;
                using (var sha = System.Security.Cryptography.SHA256.Create())
                using (var fs = File.OpenRead(tmp)) got = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
                if (!got.Equals(mh.Value, StringComparison.OrdinalIgnoreCase)) return "контрольная сумма SHA-256 не совпала, обновление отменено";
            }
            string exe = Application.ExecutablePath, old = exe + ".old";
            try
            {
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);
                File.Copy(tmp, exe);
            }
            catch (Exception ex)
            {
                try { if (!File.Exists(exe) && File.Exists(old)) File.Move(old, exe); } catch { }
                return "не удалось заменить файл программы (" + ex.Message + "). Если она установлена в защищённую папку, обновите вручную.";
            }
            Log("update", "-", AppVersionText + " -> " + u.Ver.Major + "." + u.Ver.Minor + "." + u.Ver.Build + (u.ShaUrl != null ? " (SHA-256 проверена)" : " (без проверки хэша)"));
            return null;
        }
        catch (Exception ex) { return ex.Message; }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    static bool IsNewer(UpdInfo u)
    {
        var cur = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        return u.Ver > new Version(cur.Major, cur.Minor, Math.Max(0, cur.Build));
    }

    void SetUpdateRepo()
    {
        string r = Prompt("Репозиторий обновлений", "GitHub: владелец/репозиторий (пусто — отключить проверки)", null, UpdateRepo, "Сохранить");
        if (r == null) return;
        r = r.Trim();
        if (r.Length == 0) { SetSetting("updateRepo", ""); SaveSettings(); SetStatus("Обновления отключены", CDim); return; }
        string n = NormRepo(r);
        if (n == null) { MessageBox.Show(this, "Не похоже на репозиторий GitHub. Пример: kgrishaev/ShadowRDP", "Shadow RDP", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        SetSetting("updateRepo", n); SaveSettings();
        SetStatus("Репозиторий обновлений: " + n, CGood);
    }

    void CheckUpdates(bool manual)
    {
        string repo = UpdateRepo;
        if (repo.Length == 0)
        {
            if (!manual) return;
            SetUpdateRepo(); repo = UpdateRepo;
            if (repo.Length == 0) return;
        }
        if (manual) { SetStatus("Проверяю обновления ...", CDim); Cursor = Cursors.WaitCursor; }
        new Thread(delegate()
        {
            string err;
            var u = QueryLatest(repo, out err);
            SetSetting("lastUpdateCheck", DateTime.Now.ToString("o"));
            SaveSettings();
            try
            {
                BeginInvoke(new Action(delegate
                {
                    Cursor = Cursors.Default;
                    if (u == null) { if (manual) { SetStatus("Обновления: " + err, CBad); MessageBox.Show(this, "Не удалось проверить обновления:\n" + err, "Shadow RDP", MessageBoxButtons.OK, MessageBoxIcon.Warning); } return; }
                    if (!IsNewer(u))
                    {
                        pendingUpdate = null;
                        if (manual) { SetStatus("Установлена последняя версия " + AppVersionText, CGood); MessageBox.Show(this, "У вас последняя версия: " + AppVersionText, "Shadow RDP", MessageBoxButtons.OK, MessageBoxIcon.Information); }
                        return;
                    }
                    pendingUpdate = u;
                    if (miUpdate != null) miUpdate.Text = "Обновление: доступна " + u.Tag + " — установить...";
                    if (!manual)
                    {
                        SetStatus("Доступна новая версия " + u.Tag + ": Действия → Приложение → Обновление", CWarn);
                        try { if (ni != null) ni.ShowBalloonTip(6000, "Shadow RDP", "Доступна новая версия " + u.Tag + ".", ToolTipIcon.Info); } catch { }
                        return;
                    }
                    OfferUpdate(u);
                }));
            }
            catch { }
        }) { IsBackground = true }.Start();
    }

    void OfferUpdate(UpdInfo u)
    {
        string notes = (u.Notes ?? "").Trim(); if (notes.Length > 700) notes = notes.Substring(0, 700) + " ...";
        string msg = "Доступна версия " + u.Tag + " (у вас " + AppVersionText + ").\n\n" + (notes.Length > 0 ? notes + "\n\n" : "") +
            (u.ShaUrl != null ? "Контрольная сумма SHA-256 будет проверена.\n" : "В релизе нет файла контрольной суммы (ShadowRDP.exe.sha256): подлинность файла проверить нельзя.\n") +
            "Источник: github.com/" + UpdateRepo + "\n\nСкачать и установить сейчас? Программа перезапустится.";
        if (MessageBox.Show(this, msg, "Обновление Shadow RDP", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        SetStatus("Скачиваю " + u.Tag + " ...", CDim);
        Cursor = Cursors.WaitCursor;
        new Thread(delegate()
        {
            string res = ApplyUpdate(u);
            try
            {
                BeginInvoke(new Action(delegate
                {
                    Cursor = Cursors.Default;
                    if (res == null)
                    {
                        RestartSelf();
                        Close();
                        return;
                    }
                    SetStatus("Обновление не выполнено: " + res, CBad);
                    MessageBox.Show(this, "Обновление не выполнено:\n" + res, "Shadow RDP", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }));
            }
            catch { }
        }) { IsBackground = true }.Start();
    }

    static string ShortcutPath(bool desktop)
    {
        return Path.Combine(Environment.GetFolderPath(desktop ? Environment.SpecialFolder.DesktopDirectory : Environment.SpecialFolder.Programs), "Shadow RDP.lnk");
    }

    // Безопасное удаление: удаляем только файлы ShadowRDP, а папку — только если она пуста (без rmdir /s /q)
    static void Uninstall()
    {
        const string key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ShadowRDP";
        string exe = Application.ExecutablePath, dir = Path.GetDirectoryName(exe);
        string loc = null;
        using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key)) if (k != null) loc = k.GetValue("InstallLocation") as string;
        if (loc == null || !string.Equals(LongPath(loc).TrimEnd('\\'), LongPath(dir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        { MessageBox.Show("Эта копия программы не устанавливалась установщиком, удалять нечего. Просто удалите файл.", "Shadow RDP", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        if (MessageBox.Show("Удалить Shadow RDP с этого компьютера?", "Удаление Shadow RDP", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        bool wipe = MessageBox.Show("Удалить также список ПК, заметки и журнал?\n\n" + Dir, "Удаление Shadow RDP", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

        int me = Process.GetCurrentProcess().Id;
        string myPath = LongPath(exe);
        foreach (var p in Process.GetProcessesByName("ShadowRDP"))
        {
            using (p)
            {
                if (p.Id == me) continue;
                try
                {
                    string pPath = LongPath(p.MainModule.FileName);
                    if (!string.Equals(pPath, myPath, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!p.CloseMainWindow() || !p.WaitForExit(2000)) p.Kill();
                }
                catch { }
            }
        }
        try { File.Delete(ShortcutPath(false)); } catch { }
        try { File.Delete(ShortcutPath(true)); } catch { }
        try { using (var r = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)) if (r != null) r.DeleteValue("ShadowRDP", false); } catch { }
        try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, false); } catch { }
        if (wipe) try { Directory.Delete(Dir, true); } catch { }
        MessageBox.Show("Shadow RDP удалён.", "Shadow RDP", MessageBoxButtons.OK, MessageBoxIcon.Information);
        try
        {
            if (!Regex.IsMatch(exe, "[&|<>^%\"]") && !Regex.IsMatch(dir, "[&|<>^%\"]"))
            {
                string exeQ = "\"" + exe + "\"";
                string oldQ = "\"" + exe + ".old\"";
                string dirQ = "\"" + dir + "\"";
                var psi = new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 4 >nul & del /f /q " + exeQ + " " + oldQ + " 2>nul & rmdir " + dirQ + " 2>nul")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    WorkingDirectory = Path.GetTempPath()
                };
                Process.Start(psi);
            }
        }
        catch { }
    }
}
