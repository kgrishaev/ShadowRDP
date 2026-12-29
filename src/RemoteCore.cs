using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// Переиспользуемая обёртка над WMI StdRegProv — одно подключение вместо сотен.
class StdRegHelper : IDisposable
{
    const uint HKLM = 0x80000002u;
    ManagementClass mc;

    public StdRegHelper(string pc)
    {
        var sc = MainForm.Scope(pc, @"root\default");
        sc.Connect();
        mc = new ManagementClass(sc, new ManagementPath("StdRegProv"), null);
    }

    public int? GetDword(string sub, string name)
    {
        using (var p = mc.GetMethodParameters("GetDWORDValue"))
        {
            p["hDefKey"] = HKLM; p["sSubKeyName"] = sub; p["sValueName"] = name;
            using (var r = mc.InvokeMethod("GetDWORDValue", p, null))
            {
                if (Convert.ToUInt32(r["ReturnValue"]) != 0) return null;
                return unchecked((int)Convert.ToUInt32(r["uValue"]));
            }
        }
    }

    public uint SetDword(string sub, string name, uint val)
    {
        using (var c = mc.GetMethodParameters("CreateKey"))
        {
            c["hDefKey"] = HKLM; c["sSubKeyName"] = sub;
            using (mc.InvokeMethod("CreateKey", c, null)) { }
        }
        using (var p = mc.GetMethodParameters("SetDWORDValue"))
        {
            p["hDefKey"] = HKLM; p["sSubKeyName"] = sub; p["sValueName"] = name; p["uValue"] = val;
            using (var r = mc.InvokeMethod("SetDWORDValue", p, null))
                return Convert.ToUInt32(r["ReturnValue"]);
        }
    }

    public string[] EnumKey(string sub)
    {
        using (var p = mc.GetMethodParameters("EnumKey"))
        {
            p["hDefKey"] = HKLM; p["sSubKeyName"] = sub;
            using (var r = mc.InvokeMethod("EnumKey", p, null))
            {
                if (Convert.ToUInt32(r["ReturnValue"]) != 0) return new string[0];
                return (r["sNames"] as string[]) ?? new string[0];
            }
        }
    }

    public string GetStr(string sub, string name)
    {
        using (var p = mc.GetMethodParameters("GetStringValue"))
        {
            p["hDefKey"] = HKLM; p["sSubKeyName"] = sub; p["sValueName"] = name;
            using (var r = mc.InvokeMethod("GetStringValue", p, null))
            {
                if (Convert.ToUInt32(r["ReturnValue"]) != 0) return null;
                return Convert.ToString(r["sValue"]);
            }
        }
    }

    public string[] EnumValueNames(string sub)
    {
        using (var p = mc.GetMethodParameters("EnumValues"))
        {
            p["hDefKey"] = HKLM; p["sSubKeyName"] = sub;
            using (var r = mc.InvokeMethod("EnumValues", p, null))
            {
                if (Convert.ToUInt32(r["ReturnValue"]) != 0) return new string[0];
                return (r["sNames"] as string[]) ?? new string[0];
            }
        }
    }

    public string GetExpStr(string sub, string name)
    {
        using (var p = mc.GetMethodParameters("GetExpandedStringValue"))
        {
            p["hDefKey"] = HKLM; p["sSubKeyName"] = sub; p["sValueName"] = name;
            using (var r = mc.InvokeMethod("GetExpandedStringValue", p, null))
            {
                if (Convert.ToUInt32(r["ReturnValue"]) != 0) return null;
                return Convert.ToString(r["sValue"]);
            }
        }
    }

    public uint DelValue(string sub, string name)
    {
        using (var p = mc.GetMethodParameters("DeleteValue"))
        {
            p["hDefKey"] = HKLM; p["sSubKeyName"] = sub; p["sValueName"] = name;
            using (var r = mc.InvokeMethod("DeleteValue", p, null))
                return Convert.ToUInt32(r["ReturnValue"]);
        }
    }

    public void Dispose()
    {
        if (mc != null) { mc.Dispose(); mc = null; }
    }
}

partial class MainForm
{
    // ---------- WinAPI ----------
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern uint GetLongPathName(string s, StringBuilder buf, uint n);

    static readonly uint WM_SHOWME = RegisterWindowMessage("ShadowRDP.ShowMe");
    const int SW_MAXIMIZE = 3;
    const string PolKey = @"SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services";

    static void MaximizeWhenReady(Process p)
    {
        new Thread(delegate()
        {
            try
            {
                using (p)
                {
                    for (int i = 0; i < 100; i++)
                    {
                        try
                        {
                            if (p.HasExited) return;
                            IntPtr h = p.MainWindowHandle;
                            if (h != IntPtr.Zero) { ShowWindow(h, SW_MAXIMIZE); return; }
                            p.Refresh();
                        }
                        catch { return; }
                        Thread.Sleep(150);
                    }
                }
            }
            catch { }
        }) { IsBackground = true }.Start();
    }

    // ---------- валидация и хост ----------
    static bool IsValidHost(string pc)
    {
        return !string.IsNullOrEmpty(pc) && Regex.IsMatch(pc, @"^[\w.\-]+$");
    }

    static bool IsLocalPc(string pc)
    {
        return pc.Equals("localhost", StringComparison.OrdinalIgnoreCase) || pc == "127.0.0.1" || pc == "." ||
            pc.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);
    }

    static string SafeQuoteArg(string s)
    {
        return (s ?? "").Replace("\"", "'").Replace("\r", " ").Replace("\n", " ").Trim().TrimEnd('\\');
    }

    // ---------- учётная запись в памяти (SecureString) ----------
    static string credUser;
    static SecureString credPass;
    static readonly HashSet<string> credConn = new HashSet<string>();

    static void SetCred(string user, string pass)
    {
        if (credPass != null) { credPass.Dispose(); credPass = null; }
        credUser = user;
        if (pass != null)
        {
            var ss = new SecureString();
            foreach (char ch in pass) ss.AppendChar(ch);
            ss.MakeReadOnly();
            credPass = ss;
        }
    }

    static T WithCredPass<T>(Func<string, T> fn)
    {
        if (credPass == null) return fn(null);
        IntPtr ptr = IntPtr.Zero;
        try
        {
            ptr = Marshal.SecureStringToGlobalAllocUnicode(credPass);
            return fn(Marshal.PtrToStringUni(ptr));
        }
        finally
        {
            if (ptr != IntPtr.Zero) Marshal.ZeroFreeGlobalAllocUnicode(ptr);
        }
    }

    static System.DirectoryServices.DirectoryEntry CreateDirectoryEntry(string path)
    {
        if (credUser == null) return new System.DirectoryServices.DirectoryEntry(path);
        return WithCredPass(delegate(string pw)
        {
            return new System.DirectoryServices.DirectoryEntry(path, credUser, pw);
        });
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NETRESOURCE { public int dwScope, dwType, dwDisplayType, dwUsage; public string lpLocalName, lpRemoteName, lpComment, lpProvider; }
    [DllImport("mpr.dll", CharSet = CharSet.Unicode)] static extern int WNetAddConnection2(ref NETRESOURCE nr, string pw, string user, int flags);
    [DllImport("mpr.dll", CharSet = CharSet.Unicode)] static extern int WNetCancelConnection2(string name, int flags, bool force);

    static string EnsureConn(string pc)
    {
        if (credUser == null || pc == null || IsLocalPc(pc)) return "";
        string key = pc.ToLowerInvariant();
        lock (credConn) { if (credConn.Contains(key)) return ""; }
        string remote = "\\\\" + pc + "\\IPC$";
        int rc = WithCredPass(delegate(string pw)
        {
            int code = 0;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var nr = new NETRESOURCE { dwType = 0, lpRemoteName = remote };
                code = WNetAddConnection2(ref nr, pw, credUser, 0);
                if (code == 1219 || code == 85) { WNetCancelConnection2(remote, 0, true); continue; }
                break;
            }
            return code;
        });
        if (rc != 0) return new System.ComponentModel.Win32Exception(rc).Message + " (" + rc + ")";
        lock (credConn) credConn.Add(key);
        return "";
    }

    static void AutoConn(string args)
    {
        if (credUser == null || args == null) return;
        foreach (Match m in Regex.Matches(args, @"(?:\\\\|/server:|/s |/r:|/v:|/computer=)([\w.\-]+)"))
            EnsureConn(m.Groups[1].Value);
    }

    static void ClearCred()
    {
        lock (credConn)
        {
            foreach (var k in credConn)
            {
                try { WNetCancelConnection2("\\\\" + k + "\\IPC$", 0, true); } catch { }
            }
            credConn.Clear();
        }
        credUser = null;
        if (credPass != null) { credPass.Dispose(); credPass = null; }
    }

    // ---------- сеть: Ping, TCP, WoL ----------
    static bool PingHost(string pc, int timeout, out string ip, out string info)
    {
        ip = null;
        try
        {
            using (var p = new Ping())
            {
                var r = p.Send(pc, timeout);
                if (r.Status == IPStatus.Success) { ip = r.Address.ToString(); info = r.RoundtripTime + " мс"; return true; }
                info = r.Status.ToString();
                return false;
            }
        }
        catch (Exception ex) { info = ex.InnerException != null ? ex.InnerException.Message : ex.Message; return false; }
    }

    static bool TestPort(string host, int port, int ms)
    {
        try
        {
            using (var c = new TcpClient())
            {
                var ar = c.BeginConnect(host, port, null, null);
                using (var wh = ar.AsyncWaitHandle)
                {
                    if (!wh.WaitOne(ms)) return false;
                }
                c.EndConnect(ar);
                return c.Connected;
            }
        }
        catch { return false; }
    }

    static string SendMagic(string hex)
    {
        var m6 = new byte[6];
        for (int i = 0; i < 6; i++) m6[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        var pkt = new byte[102];
        for (int i = 0; i < 6; i++) pkt[i] = 0xFF;
        for (int r = 0; r < 16; r++) Array.Copy(m6, 0, pkt, 6 + r * 6, 6);
        try
        {
            using (var u = new UdpClient())
            {
                u.EnableBroadcast = true;
                u.Send(pkt, pkt.Length, new IPEndPoint(IPAddress.Broadcast, 9));
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
                        byte[] a = ua.Address.GetAddressBytes(), k = ua.IPv4Mask.GetAddressBytes();
                        var b = new byte[4];
                        for (int j = 0; j < 4; j++) b[j] = (byte)(a[j] | ~k[j]);
                        try { u.Send(pkt, pkt.Length, new IPEndPoint(new IPAddress(b), 9)); } catch { }
                    }
                }
            }
            return "";
        }
        catch (Exception ex) { return ex.Message; }
    }

    // ---------- WMI ----------
    public static ManagementScope Scope(string pc, string ns)
    {
        var o = new ConnectionOptions { Timeout = TimeSpan.FromSeconds(6), Impersonation = ImpersonationLevel.Impersonate, EnablePrivileges = true };
        if (credUser != null && !IsLocalPc(pc)) { o.Username = credUser; o.SecurePassword = credPass; }
        return new ManagementScope("\\\\" + pc + "\\" + ns, o);
    }

    static void WmiEach(ManagementScope s, string q, Action<ManagementObject> fn)
    {
        using (var searcher = new ManagementObjectSearcher(s, new ObjectQuery(q)))
        using (var col = searcher.Get())
        {
            foreach (ManagementObject o in col)
                using (o) fn(o);
        }
    }

    static void WmiEach(ManagementScope s, string q, Func<ManagementObject, bool> fn)
    {
        using (var searcher = new ManagementObjectSearcher(s, new ObjectQuery(q)))
        using (var col = searcher.Get())
        {
            foreach (ManagementObject o in col)
            {
                bool cont;
                using (o) cont = fn(o);
                if (!cont) break;
            }
        }
    }

    static int? GetDword(string pc, string sub, string name)
    {
        using (var reg = new StdRegHelper(pc)) return reg.GetDword(sub, name);
    }

    static uint RegWrite(string pc, string sub, string name, uint val)
    {
        using (var reg = new StdRegHelper(pc)) return reg.SetDword(sub, name, val);
    }

    static uint DelValue(string pc, string sub, string name)
    {
        using (var reg = new StdRegHelper(pc)) return reg.DelValue(sub, name);
    }

    // Быстрый список установленных программ через одно подключение StdRegProv + фикс SystemComponent (REG_DWORD)
    static List<AppEntry> ListApps(string pc)
    {
        var res = new List<AppEntry>();
        string[] roots = {
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
        };
        var seen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        using (var reg = new StdRegHelper(pc))
        {
            foreach (var root in roots)
            {
                foreach (var key in reg.EnumKey(root))
                {
                    string sub = root + "\\" + key;
                    string name = reg.GetStr(sub, "DisplayName");
                    if (string.IsNullOrEmpty(name)) continue;
                    if (reg.GetDword(sub, "SystemComponent") == 1) continue;
                    if (!string.IsNullOrEmpty(reg.GetStr(sub, "ParentKeyName"))) continue;
                    if (seen.ContainsKey(name)) continue;
                    seen[name] = true;
                    res.Add(new AppEntry
                    {
                        Name = name,
                        Version = reg.GetStr(sub, "DisplayVersion") ?? "",
                        Publisher = reg.GetStr(sub, "Publisher") ?? "",
                        Uninstall = reg.GetStr(sub, "UninstallString"),
                        Quiet = reg.GetStr(sub, "QuietUninstallString"),
                        Key = sub
                    });
                }
            }
        }
        res.Sort(delegate(AppEntry a, AppEntry b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
        return res;
    }

    static List<AutoEntry> ListAuto(string pc)
    {
        var res = new List<AutoEntry>();
        string[][] roots = {
            new string[] { "HKLM Run", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run" },
            new string[] { "HKLM Run (32-бит)", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run" },
            new string[] { "HKLM RunOnce", @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce" }
        };
        using (var reg = new StdRegHelper(pc))
        {
            foreach (var r in roots)
            {
                foreach (var name in reg.EnumValueNames(r[1]))
                {
                    string cmd = reg.GetStr(r[1], name) ?? reg.GetExpStr(r[1], name) ?? "";
                    res.Add(new AutoEntry { Source = r[0], Name = name, Command = cmd, RegSub = r[1] });
                }
            }
        }
        try
        {
            EnsureConn(pc);
            string dir = Unc(pc, @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\StartUp");
            foreach (var file in Directory.GetFiles(dir))
            {
                string fn = Path.GetFileName(file);
                if (fn.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                res.Add(new AutoEntry { Source = "Папка автозагрузки (все)", Name = fn, Command = file, FilePath = file });
            }
        }
        catch { }
        return res;
    }

    static string RemoteCmd(string pc, string cmd)
    {
        try
        {
            using (var mc = new ManagementClass(Scope(pc, @"root\cimv2"), new ManagementPath("Win32_Process"), null))
            using (var p = mc.GetMethodParameters("Create"))
            {
                p["CommandLine"] = cmd;
                using (var r = mc.InvokeMethod("Create", p, null))
                {
                    uint rv = Convert.ToUInt32(r["ReturnValue"]);
                    return rv == 0 ? "" : "Win32_Process.Create вернул код " + rv;
                }
            }
        }
        catch (Exception ex) { return ShortErr(ex); }
    }

    static string ShortErr(Exception ex)
    {
        if (ex is UnauthorizedAccessException) return "доступ запрещён (нужны права администратора на ПК)";
        string m = ex.Message.Trim().Replace("\r", " ").Replace("\n", " ");
        if (m.IndexOf("RPC", StringComparison.OrdinalIgnoreCase) >= 0 || m.IndexOf("0x800706BA", StringComparison.OrdinalIgnoreCase) >= 0)
            return "RPC недоступен (выключен ПК, брандмауэр или служба WMI)";
        return m;
    }

    static Info Gather(string pc, bool skipWmiIfOffline, bool includeSensors)
    {
        var i = new Info();
        string ip = null, pingInfo = "";
        bool up = false, port = false;

        // Ping и проверку порта 3389 выполняем параллельно
        var tPort = new Thread(delegate() { port = TestPort(pc, 3389, 1500); }) { IsBackground = true };
        tPort.Start();
        up = PingHost(pc, 1500, out ip, out pingInfo);
        tPort.Join();

        i.Up = up;
        i.Ip = ip;
        i.PingInfo = pingInfo;
        i.Port = port;

        if (skipWmiIfOffline && !up && !port)
        {
            i.WmiError = "хост не отвечает";
            return i;
        }

        try
        {
            var scope = Scope(pc, @"root\cimv2");
            scope.Connect();
            WmiEach(scope, "SELECT Caption,BuildNumber,LastBootUpTime,TotalVisibleMemorySize,FreePhysicalMemory FROM Win32_OperatingSystem", delegate(ManagementObject o)
            {
                i.Os = Convert.ToString(o["Caption"]).Trim();
                int.TryParse(Convert.ToString(o["BuildNumber"]), out i.Build);
                try { i.Boot = ManagementDateTimeConverter.ToDateTime(Convert.ToString(o["LastBootUpTime"])); } catch { }
                i.RamTotalMb = Convert.ToDouble(o["TotalVisibleMemorySize"]) / 1024.0;
                i.RamFreeMb = Convert.ToDouble(o["FreePhysicalMemory"]) / 1024.0;
            });
            try
            {
                int sum = 0, cnt = 0;
                WmiEach(scope, "SELECT LoadPercentage FROM Win32_Processor", delegate(ManagementObject o)
                {
                    if (o["LoadPercentage"] != null) { sum += Convert.ToInt32(o["LoadPercentage"]); cnt++; }
                });
                if (cnt > 0) i.Cpu = sum / cnt;
            }
            catch { }
            try
            {
                WmiEach(scope, "SELECT UserName FROM Win32_ComputerSystem", delegate(ManagementObject o)
                {
                    i.User = Convert.ToString(o["UserName"]);
                });
            }
            catch { }
            try
            {
                WmiEach(scope, "SELECT Size,FreeSpace FROM Win32_LogicalDisk WHERE DeviceID='C:'", delegate(ManagementObject o)
                {
                    i.DiskTotalGb = Convert.ToDouble(o["Size"]) / 1073741824.0;
                    i.DiskFreeGb = Convert.ToDouble(o["FreeSpace"]) / 1073741824.0;
                });
            }
            catch { }
            try
            {
                WmiEach(scope, "SELECT MACAddress,IPAddress FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled=TRUE", delegate(ManagementObject o)
                {
                    if (o["MACAddress"] != null) { i.Mac = Convert.ToString(o["MACAddress"]); return false; }
                    return true;
                });
            }
            catch { }
            try { i.Shadow = GetDword(pc, PolKey, "Shadow"); } catch { }
            if (includeSensors)
            {
                try
                {
                    string tSrc;
                    i.CpuTemp = ReadCpuTemp(pc, scope, out tSrc);
                    i.CpuTempSource = tSrc;
                }
                catch { }
                try
                {
                    int sev; int? maxDT;
                    i.DiskHealth = ReadDiskHealthSummary(pc, scope, out sev, out maxDT);
                    i.DiskHealthSev = sev;
                    i.MaxDiskTemp = maxDT;
                }
                catch { }
            }
        }
        catch (Exception ex) { i.WmiError = ShortErr(ex); }

        if (i.Mac == null && i.Up && ip != null)
        {
            try
            {
                string o = Run("arp.exe", "-a " + ip, 5000);
                var m = Regex.Match(o, @"([0-9a-fA-F]{2}[-:]){5}[0-9a-fA-F]{2}");
                if (m.Success) i.Mac = m.Value.Replace('-', ':').ToUpperInvariant();
            }
            catch { }
        }
        return i;
    }

    static Info Gather(string pc, bool skipWmiIfOffline) { return Gather(pc, skipWmiIfOffline, true); }
    static Info Gather(string pc) { return Gather(pc, false, true); }

    // ---------- температура ЦП и состояние дисков (мульти-источники WMI) ----------
    static Color TempColor(double t) { return t >= 85 ? CBad : (t >= 70 ? CWarn : CGood); }

    static string MediaTypeName(int mt)
    {
        switch (mt)
        {
            case 3: return "HDD";
            case 4: return "SSD";
            case 5: return "SCM";
            default: return "";
        }
    }

    static string DiskHealthWord(int hs)
    {
        switch (hs)
        {
            case 0: return "Здоров";
            case 1: return "Предупреждение";
            case 2: return "Неисправен";
            default: return "Неизвестно";
        }
    }

    static void WalkLhmJsonTemps(object nodeObj, List<KeyValuePair<string, double>> list)
    {
        var d = nodeObj as Dictionary<string, object>;
        if (d == null) return;
        object tObj, vObj, txtObj, sidObj, chObj;
        string type = d.TryGetValue("Type", out tObj) ? Convert.ToString(tObj) : "";
        string val = d.TryGetValue("Value", out vObj) ? Convert.ToString(vObj) : "";
        string txt = d.TryGetValue("Text", out txtObj) ? Convert.ToString(txtObj) : "";
        string sid = d.TryGetValue("SensorId", out sidObj) ? Convert.ToString(sidObj) : "";
        if (string.Equals(type, "Temperature", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(val))
        {
            var m = Regex.Match(val, @"-?\d+(?:[.,]\d+)?");
            double v;
            if (m.Success && double.TryParse(m.Value.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) && v > 5 && v < 130)
            {
                string label = txt;
                if (!string.IsNullOrEmpty(sid) && sid.IndexOf("/cpu/", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    label.IndexOf("cpu", StringComparison.OrdinalIgnoreCase) < 0 && label.IndexOf("core", StringComparison.OrdinalIgnoreCase) < 0 &&
                    label.IndexOf("package", StringComparison.OrdinalIgnoreCase) < 0 && label.IndexOf("tctl", StringComparison.OrdinalIgnoreCase) < 0)
                    label = "CPU " + label;
                list.Add(new KeyValuePair<string, double>(label, v));
            }
        }
        var ch = d.TryGetValue("Children", out chObj) ? chObj as System.Collections.IEnumerable : null;
        if (ch != null)
            foreach (var c in ch) WalkLhmJsonTemps(c, list);
    }

    static List<KeyValuePair<string, double>> ReadLhmHttpTemps(string pc)
    {
        var list = new List<KeyValuePair<string, double>>();
        try
        {
            var rq = (HttpWebRequest)WebRequest.Create("http://" + pc + ":8085/data.json");
            rq.Proxy = null;
            rq.Timeout = 1500;
            rq.ReadWriteTimeout = 2000;
            using (var rs = rq.GetResponse())
            using (var sr = new StreamReader(rs.GetResponseStream(), Encoding.UTF8))
            {
                string json = sr.ReadToEnd();
                var ser = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                WalkLhmJsonTemps(ser.DeserializeObject(json), list);
            }
        }
        catch { }
        return list;
    }

    static double? ReadLhmHttpCpuTemp(string pc)
    {
        var list = ReadLhmHttpTemps(pc);
        if (list.Count == 0) return null;
        double? best = null, fallback = null;
        foreach (var kv in list)
        {
            string l = (kv.Key ?? "").ToLowerInvariant();
            if (l.Contains("package") || l.Contains("tctl") || l.Contains("tdie") || l.Contains("cpu"))
            {
                if (!best.HasValue || kv.Value > best.Value) best = kv.Value;
            }
            else if (l.Contains("core"))
            {
                if (!fallback.HasValue || kv.Value > fallback.Value) fallback = kv.Value;
            }
        }
        return best ?? fallback;
    }

    static double? ReadHwMonitorCpuTemp(string pc, string ns)
    {
        double? best = null, fallback = null;
        try
        {
            var sc = Scope(pc, ns);
            sc.Connect();
            WmiEach(sc, "SELECT Name,Value FROM Sensor WHERE SensorType='Temperature'", delegate(ManagementObject o)
            {
                string nm = Convert.ToString(o["Name"]) ?? "";
                double v = Convert.ToDouble(o["Value"] ?? 0);
                if (v <= 5 || v >= 130) return;
                string l = nm.ToLowerInvariant();
                if (l.Contains("package") || l.Contains("tctl") || l.Contains("tdie") || l.Contains("cpu"))
                {
                    if (!best.HasValue || v > best.Value) best = v;
                }
                else if (l.Contains("core"))
                {
                    if (!fallback.HasValue || v > fallback.Value) fallback = v;
                }
            });
        }
        catch { }
        return best ?? fallback;
    }

    static double? ReadCpuTemp(string pc, ManagementScope cimv2, out string source)
    {
        source = null;
        double? t = ReadLhmHttpCpuTemp(pc);
        if (t.HasValue) { source = "LibreHardwareMonitor"; return t; }
        t = ReadHwMonitorCpuTemp(pc, @"root\LibreHardwareMonitor");
        if (t.HasValue) { source = "LibreHardwareMonitor"; return t; }
        t = ReadHwMonitorCpuTemp(pc, @"root\OpenHardwareMonitor");
        if (t.HasValue) { source = "OpenHardwareMonitor"; return t; }

        try
        {
            double maxT = -1;
            bool onlyStub = true;
            WmiEach(Scope(pc, @"root\wmi"), "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature", delegate(ManagementObject o)
            {
                int raw = Convert.ToInt32(o["CurrentTemperature"] ?? 0);
                double v = raw / 10.0 - 273.15;
                if (v <= 5 || v >= 130) return;
                // Известные константы-заглушки десктопных BIOS: 3010 (27.85°C), 3030 (29.85°C), 3000 (26.85°C)
                bool isStub = (raw == 3010 || raw == 3030 || raw == 3000);
                if (!isStub) onlyStub = false;
                if (v > maxT) maxT = v;
            });
            if (maxT > 0)
            {
                if (onlyStub) { source = "ACPI (заглушка BIOS)"; return null; }
                source = "ACPI";
                return maxT;
            }
        }
        catch { }

        try
        {
            double maxT = -1;
            WmiEach(cimv2, "SELECT Temperature,HighPrecisionTemperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation", delegate(ManagementObject o)
            {
                double hp = Convert.ToDouble(o["HighPrecisionTemperature"] ?? 0);
                double v = hp > 2000 ? (hp / 10.0 - 273.15) : (Convert.ToDouble(o["Temperature"] ?? 0) - 273.15);
                if (v > 5 && v < 130 && v > maxT) maxT = v;
            });
            if (maxT > 0) { source = "ThermalZone"; return maxT; }
        }
        catch { }

        try
        {
            double maxT = -1;
            WmiEach(cimv2, "SELECT CurrentReading FROM Win32_TemperatureProbe", delegate(ManagementObject o)
            {
                if (o["CurrentReading"] == null) return;
                double v = Convert.ToDouble(o["CurrentReading"]) / 10.0;
                if (v > 5 && v < 130 && v > maxT) maxT = v;
            });
            if (maxT > 0) { source = "TemperatureProbe"; return maxT; }
        }
        catch { }
        return null;
    }

    static string ReadDiskHealthSummary(string pc, ManagementScope cimv2, out int sev, out int? maxDiskTemp)
    {
        sev = -1;
        maxDiskTemp = null;
        int total = 0, warn = 0, bad = 0;

        // 1. Современный Storage WMI (Windows 8/10/11)
        try
        {
            var st = Scope(pc, @"root\Microsoft\Windows\Storage");
            st.Connect();
            WmiEach(st, "SELECT HealthStatus FROM MSFT_PhysicalDisk", delegate(ManagementObject o)
            {
                total++;
                int hs = Convert.ToInt32(o["HealthStatus"] ?? 5);
                if (hs == 2) bad++;
                else if (hs == 1) warn++;
            });
            try
            {
                int mx = -1;
                WmiEach(st, "SELECT Temperature,Wear FROM MSFT_StorageReliabilityCounter", delegate(ManagementObject o)
                {
                    int dt = Convert.ToInt32(o["Temperature"] ?? 0);
                    if (dt > 5 && dt < 110 && dt > mx) mx = dt;
                    int wear = Convert.ToInt32(o["Wear"] ?? 0);
                    if (wear >= 90) warn++;
                });
                if (mx > 0) maxDiskTemp = mx;
            }
            catch { }
        }
        catch { }

        // 2. Fallback на Win32_DiskDrive (Windows 7 и др.)
        if (total == 0)
        {
            try
            {
                WmiEach(cimv2, "SELECT Status FROM Win32_DiskDrive", delegate(ManagementObject o)
                {
                    total++;
                    string s = Convert.ToString(o["Status"]) ?? "";
                    if (!string.Equals(s, "OK", StringComparison.OrdinalIgnoreCase)) bad++;
                });
            }
            catch { }
        }

        // 3. Проверка SMART PredictFailure
        try
        {
            WmiEach(Scope(pc, @"root\wmi"), "SELECT PredictFailure FROM MSStorageDriver_FailureStatus", delegate(ManagementObject o)
            {
                if (Convert.ToBoolean(o["PredictFailure"])) bad++;
            });
        }
        catch { }

        if (total == 0) return null;
        string tempPart = maxDiskTemp.HasValue ? ", до " + maxDiskTemp.Value + " °C" : "";
        if (bad > 0) { sev = 2; return "ОШИБКА / SMART (" + bad + " из " + total + tempPart + ")"; }
        if (warn > 0) { sev = 1; return "Предупреждение (" + warn + " из " + total + tempPart + ")"; }
        sev = 0;
        return "OK (" + total + " шт." + tempPart + ")";
    }

    // ---------- безопасный запуск внешних утилит (без deadlock, с таймаутом) ----------
    static int RunEx(string exe, string args, out string output, int timeoutMs, Encoding enc)
    {
        output = "";
        try
        {
            AutoConn(args);
            if (enc == null) enc = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = enc,
                StandardErrorEncoding = enc
            };
            using (var p = Process.Start(psi))
            using (var outDone = new ManualResetEventSlim(false))
            using (var errDone = new ManualResetEventSlim(false))
            {
                var sbOut = new StringBuilder();
                var sbErr = new StringBuilder();
                object sbLock = new object();
                int closedFlag = 0;
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null)
                    {
                        if (Interlocked.CompareExchange(ref closedFlag, 0, 0) == 0)
                            try { outDone.Set(); } catch (ObjectDisposedException) { }
                    }
                    else lock (sbLock) sbOut.AppendLine(e.Data);
                };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null)
                    {
                        if (Interlocked.CompareExchange(ref closedFlag, 0, 0) == 0)
                            try { errDone.Set(); } catch (ObjectDisposedException) { }
                    }
                    else lock (sbLock) sbErr.AppendLine(e.Data);
                };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    try { p.WaitForExit(1000); } catch { }
                    outDone.Wait(1000);
                    errDone.Wait(1000);
                    Interlocked.Exchange(ref closedFlag, 1);
                    output = "превышен таймаут ожидания (" + (timeoutMs / 1000) + " с)";
                    return -2;
                }
                outDone.Wait(3000);
                errDone.Wait(3000);
                Interlocked.Exchange(ref closedFlag, 1);
                lock (sbLock) output = sbOut.ToString() + sbErr.ToString();
                return p.ExitCode;
            }
        }
        catch (Exception ex) { output = ex.Message; return -1; }
    }

    static int RunEx(string exe, string args, out string output, int timeoutMs) { return RunEx(exe, args, out output, timeoutMs, null); }
    static int RunEx(string exe, string args, out string output) { return RunEx(exe, args, out output, 60000, null); }
    static string Run(string exe, string args, int timeoutMs) { string o; RunEx(exe, args, out o, timeoutMs); return o; }
    static string Run(string exe, string args) { return Run(exe, args, 45000); }

    // ---------- парсеры и форматтеры ----------
    static string Unc(string pc, string localPath)
    {
        var m = Regex.Match(localPath.Trim(), @"^([A-Za-z]):\\?(.*)$");
        if (!m.Success) return null;
        return "\\\\" + pc + "\\" + m.Groups[1].Value + "$\\" + m.Groups[2].Value.TrimEnd('\\');
    }

    static string FmtSize(long b)
    {
        if (b >= 1073741824) return (b / 1073741824.0).ToString("0.0") + " ГБ";
        return (b / 1048576.0).ToString("0.0") + " МБ";
    }

    static void CopyWithProgress(string src, string dst, Action<string> report)
    {
        string name = Path.GetFileName(src);
        using (var i = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var o = new FileStream(dst, FileMode.Create, FileAccess.Write))
        {
            var buf = new byte[1 << 20];
            long total = i.Length, done = 0;
            int n;
            var sw = Stopwatch.StartNew();
            while ((n = i.Read(buf, 0, buf.Length)) > 0)
            {
                o.Write(buf, 0, n);
                done += n;
                if (sw.ElapsedMilliseconds > 250) { sw.Reset(); sw.Start(); report(name + ": " + FmtSize(done) + " / " + FmtSize(total)); }
            }
        }
    }

    static bool IsValidSessionState(string st)
    {
        if (string.IsNullOrEmpty(st)) return false;
        string s = st.ToLowerInvariant();
        return s.StartsWith("act") || s.StartsWith("disc") || s.StartsWith("conn") || s.StartsWith("list") ||
               s.StartsWith("down") || s.StartsWith("init") || s.StartsWith("reset") || s.StartsWith("shadow") ||
               s.StartsWith("акт") || s.StartsWith("откл") || s.StartsWith("диск") || s.StartsWith("подкл") ||
               s.StartsWith("прием") || s.StartsWith("приём") || s.StartsWith("просл") || s.StartsWith("сброс") || s.StartsWith("выкл");
    }

    static bool IsQueryErrorLine(string line)
    {
        return line.StartsWith("Ошибка", StringComparison.OrdinalIgnoreCase) ||
               line.StartsWith("Error", StringComparison.OrdinalIgnoreCase);
    }

    static string FormatQueryError(string raw, int code)
    {
        string msg = (raw ?? "").Trim().Replace("\r", " ").Replace("\n", " ");
        msg = Regex.Replace(msg, @"\s+", " ");
        if (Regex.IsMatch(msg, @"(?:Ошибка|Error)\s*\[?5\]?", RegexOptions.IgnoreCase))
            return "Отказано в доступе (ошибка 5): проверьте права администратора или AllowRemoteRPC=1 на ПК";
        if (Regex.IsMatch(msg, @"(?:Ошибка|Error)\s*\[?1722\]?", RegexOptions.IgnoreCase))
            return "RPC-сервер недоступен (ошибка 1722): ПК выключен или закрыт брандмауэром";
        if (msg.Length > 0) return msg;
        return code != 0 ? "query.exe вернул код " + code : "Сессии не найдены";
    }

    static List<Sess> Parse(string text)
    {
        var res = new List<Sess>();
        if (string.IsNullOrEmpty(text)) return res;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r').TrimStart('>', ' ');
            if (line.Length == 0 || IsQueryErrorLine(line)) continue;
            var m = Regex.Match(line, @"^(.*?)\s+(\d+)\s+(\S+)");
            if (!m.Success) continue;
            if (!IsValidSessionState(m.Groups[3].Value)) continue;
            int id = int.Parse(m.Groups[2].Value);
            if (id <= 0 || id >= 65536) continue;
            var toks = m.Groups[1].Value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (toks.Length == 0) continue;
            string name = "", user;
            if (toks.Length >= 2) { name = toks[0]; user = toks[1]; }
            else
            {
                string t = toks[0].ToLowerInvariant();
                if (t.StartsWith("rdp-tcp") || t.StartsWith("console") || t == "services") continue;
                user = toks[0];
            }
            res.Add(new Sess { Id = m.Groups[2].Value, User = user, State = m.Groups[3].Value, Name = name });
        }
        return res;
    }

    static List<string[]> ParseUsers(string text)
    {
        var res = new List<string[]>();
        if (string.IsNullOrEmpty(text)) return res;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r').TrimStart('>', ' ');
            if (line.Length == 0 || IsQueryErrorLine(line)) continue;
            var m = Regex.Match(line, @"^(.*?)\s+(\d+)\s+(\S+)");
            if (!m.Success) continue;
            if (!IsValidSessionState(m.Groups[3].Value)) continue;
            var toks = m.Groups[1].Value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (toks.Length == 0) continue;
            res.Add(new string[] { toks[0], m.Groups[2].Value, m.Groups[3].Value });
        }
        return res;
    }

    static Dictionary<string, string> ParseIdle(string text)
    {
        var res = new Dictionary<string, string>();
        if (string.IsNullOrEmpty(text)) return res;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r').TrimStart('>', ' ');
            if (line.Length == 0 || IsQueryErrorLine(line)) continue;
            var m = Regex.Match(line, @"^(.*?)\s+(\d+)\s+(\S+)(.*)$");
            if (!m.Success) continue;
            if (!IsValidSessionState(m.Groups[3].Value)) continue;
            string id = m.Groups[2].Value;
            string tail = m.Groups[4].Value.Trim();
            if (tail.Length == 0) continue;
            string raw2 = tail.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)[0];
            res[id] = FormatIdle(raw2);
        }
        return res;
    }

    static string FormatIdle(string raw)
    {
        if (raw == "." || raw.Equals("none", StringComparison.OrdinalIgnoreCase)) return "активен";
        int mins;
        if (int.TryParse(raw, out mins))
            return mins == 0 ? "активен" : mins + " мин";
        var m = Regex.Match(raw, @"^(?:(\d+)\+)?(\d+):(\d+)$");
        if (m.Success)
        {
            int days = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : 0;
            int h = int.Parse(m.Groups[2].Value), mm = int.Parse(m.Groups[3].Value);
            if (days > 0) return days + " дн " + h + " ч";
            if (h > 0) return h + " ч " + mm + " мин";
            return mm + " мин";
        }
        return raw;
    }

    static List<string[]> ParseCsv(string text)
    {
        var rows = new List<string[]>(); var row = new List<string>(); var sb = new StringBuilder();
        bool q = false, any = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (q)
            {
                if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; } else q = false; }
                else sb.Append(c);
            }
            else if (c == '"') { q = true; any = true; }
            else if (c == ',') { row.Add(sb.ToString()); sb.Length = 0; any = true; }
            else if (c == '\r') { }
            else if (c == '\n')
            {
                if (any || sb.Length > 0) { row.Add(sb.ToString()); rows.Add(row.ToArray()); }
                row.Clear(); sb.Length = 0; any = false;
            }
            else { sb.Append(c); any = true; }
        }
        if (any || sb.Length > 0) { row.Add(sb.ToString()); rows.Add(row.ToArray()); }
        return rows;
    }

    static string Uptime(DateTime boot)
    {
        var t = DateTime.Now - boot;
        if (t.TotalDays >= 1) return (int)t.TotalDays + " д " + t.Hours + " ч";
        return t.Hours + " ч " + t.Minutes + " мин";
    }

    static string FmtUptime(DateTime started)
    {
        if (started == DateTime.MinValue) return "";
        var t = DateTime.Now - started;
        if (t.TotalSeconds < 0) t = TimeSpan.Zero;
        if (t.TotalDays >= 1) return ((int)t.TotalDays) + " д " + t.Hours + " ч";
        if (t.TotalHours >= 1) return t.Hours + " ч " + t.Minutes + " мин";
        if (t.TotalMinutes >= 1) return t.Minutes + " мин";
        return ((int)t.TotalSeconds) + " с";
    }

    static string Ago(DateTime d)
    {
        var t = DateTime.Now - d;
        if (t.TotalMinutes < 1) return "только что";
        if (t.TotalHours < 1) return (int)t.TotalMinutes + " мин назад";
        if (t.TotalDays < 1) return (int)t.TotalHours + " ч назад";
        return (int)t.TotalDays + " дн назад";
    }

    static string Gb(double bytes) { return (bytes / 1073741824.0).ToString("0.0") + " ГБ"; }
    static Color PctColor(double pct) { return pct >= 90 ? CBad : (pct >= 75 ? CWarn : CGood); }
    static string PctWord(double pct) { return pct >= 90 ? "Критично" : (pct >= 75 ? "Высокая" : "Норма"); }
    static string Clean(string s) { return (s ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " ").Trim(); }

    static string JoinArr(object o, bool v4only)
    {
        var a = o as string[]; if (a == null) return "";
        var l = new List<string>();
        foreach (var s in a) { if (v4only && s.Contains(":")) continue; l.Add(s); }
        return string.Join(", ", l.ToArray());
    }

    static string SvcErr(uint rc)
    {
        switch (rc)
        {
            case 0: return "";
            case 2: return "доступ запрещён";
            case 3: return "есть зависимые службы, которые нужно остановить сначала";
            case 5: return "служба сейчас не может принять команду (возможно, уже остановлена)";
            case 6: return "служба не запущена";
            case 7: return "служба не ответила на запрос";
            case 10: return "служба уже запущена";
            case 14: return "служба отключена";
            default: return "код ошибки " + rc;
        }
    }

    static string SvcState(string s)
    {
        switch (s)
        {
            case "Running": return "Работает";
            case "Stopped": return "Остановлена";
            case "Paused": return "Приостановлена";
            case "Start Pending": return "Запускается";
            case "Stop Pending": return "Останавливается";
            default: return s;
        }
    }

    static string SvcMode(string s)
    {
        switch (s)
        {
            case "Auto": return "Авто";
            case "Manual": return "Вручную";
            case "Disabled": return "Отключена";
            default: return s;
        }
    }

    static string TcpState(int s)
    {
        switch (s)
        {
            case 1: return "Closed"; case 2: return "Слушает"; case 3: return "SynSent"; case 4: return "SynReceived";
            case 5: return "Соединено"; case 6: return "FinWait1"; case 7: return "FinWait2"; case 8: return "CloseWait";
            case 9: return "Closing"; case 10: return "LastAck"; case 11: return "TimeWait"; case 12: return "DeleteTCB";
            default: return s.ToString();
        }
    }

    static string PrinterStateText(int st, bool offline)
    {
        if (offline) return "Не в сети";
        switch (st)
        {
            case 1: return "Другое"; case 3: return "Готов"; case 4: return "Печатает"; case 5: return "Прогрев";
            case 6: return "Остановлен"; case 7: return "Не в сети"; default: return "Неизвестно";
        }
    }

    static string LicWord(int s)
    {
        switch (s)
        {
            case 0: return "не лицензирован";
            case 1: return "активирован";
            case 2: return "льготный период";
            case 3: return "льготный период (OOT)";
            case 4: return "льготный период (не подлинная)";
            case 5: return "уведомление: активируйте";
            case 6: return "расширенный льготный период";
            default: return "статус " + s;
        }
    }

    static string LongPath(string p)
    {
        try { var sb = new StringBuilder(1024); uint r = GetLongPathName(p, sb, 1024); return r > 0 && r < 1024 ? sb.ToString() : p; }
        catch { return p; }
    }

    // Ограниченный параллельный перебор списка (без переполнения ThreadPool)
    static void RunLimited<T>(IList<T> items, int maxConcurrency, Func<bool> shouldStop, Action<T> work, Action onAllDone)
    {
        if (items.Count == 0) { if (onAllDone != null) onAllDone(); return; }
        var queue = new Queue<T>(items);
        object sync = new object();
        int workers = Math.Min(maxConcurrency, items.Count);
        int alive = workers;
        for (int w = 0; w < workers; w++)
        {
            new Thread(delegate()
            {
                try
                {
                    while (shouldStop == null || !shouldStop())
                    {
                        T item;
                        lock (sync)
                        {
                            if (queue.Count == 0) break;
                            item = queue.Dequeue();
                        }
                        work(item);
                    }
                }
                finally
                {
                    if (Interlocked.Decrement(ref alive) == 0 && onAllDone != null)
                        onAllDone();
                }
            }) { IsBackground = true }.Start();
        }
    }
}
