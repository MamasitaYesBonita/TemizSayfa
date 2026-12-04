using System.Net;
using System.Net.NetworkInformation;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace TemizSayfa;

/// <summary>Temiz Sayfa'ın kendini ve DNS ayarlarını koruyan katmanları.</summary>
public static class Hardening
{
    // Yöneticiler: sadece sorgulama ve başlatma. Durdurma, ayar değiştirme, silme, izin değiştirme yok.
    const string SddlProtected =
        "D:(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;SY)(A;;CCLCSWRPLOCRRC;;;BA)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)(A;;CCLCSWLOCRRC;;;AU)";
    const string SddlDefault =
        "D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;IU)(A;;CCLCSWLOCRRC;;;SU)";

    const string FwUdp = "TemizSayfaDNS-UDP";
    const string FwTcp = "TemizSayfaDNS-TCP";
    // Loopback (127.0.0.1 ve ::1) hariç tüm uzak adresler.
    const string FwRemoteIps = "0.0.0.1-126.255.255.255,128.0.0.0-255.255.255.255,::2-ffff:ffff:ffff:ffff:ffff:ffff:ffff:ffff";

    static readonly string[] Services = { Paths.MainService, Paths.WatchdogService };

    static readonly SecurityIdentifier SidSystem = new(WellKnownSidType.LocalSystemSid, null);
    static readonly SecurityIdentifier SidAdmins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    static readonly SecurityIdentifier SidUsers = new(WellKnownSidType.BuiltinUsersSid, null);

    // ---------------- Servis koruması ----------------

    public static void ProtectServices()
    {
        foreach (var s in Services)
        {
            var r = Shell.Sc("sdset", s, SddlProtected);
            if (r.Code != 0) Log.Write($"sdset {s}: {r.Output.Trim()}");
            ProtectServiceRegistry(s, true);
        }
    }

    public static void UnprotectServices()
    {
        foreach (var s in Services)
        {
            ProtectServiceRegistry(s, false);
            Shell.Sc("sdset", s, SddlDefault);
            Shell.Sc("failure", s, "reset=", "0", "actions=", "");
        }
    }

    public static void ConfigureRecovery(string svc)
    {
        Shell.Sc("failure", svc, "reset=", "0", "actions=", "restart/1000/restart/1000/restart/3000");
        Shell.Sc("failureflag", svc, "1");
    }

    static void ProtectServiceRegistry(string svc, bool protect)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{svc}",
                RegistryKeyPermissionCheck.ReadWriteSubTree,
                RegistryRights.ChangePermissions | RegistryRights.ReadKey | RegistryRights.ReadPermissions);
            if (key == null) return;
            var sec = new RegistrySecurity();
            var inh = InheritanceFlags.ContainerInherit;
            if (protect)
            {
                sec.SetAccessRuleProtection(true, false);
                sec.AddAccessRule(new RegistryAccessRule(SidSystem, RegistryRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
                sec.AddAccessRule(new RegistryAccessRule(SidAdmins, RegistryRights.ReadKey, inh, PropagationFlags.None, AccessControlType.Allow));
                sec.AddAccessRule(new RegistryAccessRule(SidUsers, RegistryRights.ReadKey, inh, PropagationFlags.None, AccessControlType.Allow));
            }
            else
            {
                sec.SetAccessRuleProtection(false, false);
                sec.AddAccessRule(new RegistryAccessRule(SidSystem, RegistryRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
                sec.AddAccessRule(new RegistryAccessRule(SidAdmins, RegistryRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
            }
            key.SetAccessControl(sec);
        }
        catch (Exception ex) { Log.Write($"Servis kayıt defteri izni ({svc}): {ex.Message}"); }
    }

    // ---------------- Dosya izinleri ----------------

    public static void ProtectFolders()
    {
        // İzinler sadece klasörün kendisine verilir; içindeki dosyalar /reset ile klasörden miras alır.
        // (Dosyalara doğrudan (OI)(CI) izni vermek izin listesini boşaltıyordu.)
        var icacls = Paths.Sys("icacls.exe");
        Shell.Run(icacls, Paths.InstallDir, "/inheritance:r", "/grant:r",
            "*S-1-5-18:(OI)(CI)F", "*S-1-5-32-544:(OI)(CI)RX", "*S-1-5-32-545:(OI)(CI)RX", "/C", "/Q");
        Shell.Run(icacls, Path.Combine(Paths.InstallDir, "*"), "/reset", "/T", "/C", "/Q");
        Shell.Run(icacls, Paths.InstallDir, "/setowner", "*S-1-5-18", "/T", "/C", "/Q");
        Shell.Run(icacls, Paths.DataDir, "/inheritance:r", "/grant:r",
            "*S-1-5-18:(OI)(CI)F", "*S-1-5-32-544:(OI)(CI)RX", "/C", "/Q");
        Shell.Run(icacls, Path.Combine(Paths.DataDir, "*"), "/reset", "/T", "/C", "/Q");
        Shell.Run(icacls, Paths.DataDir, "/setowner", "*S-1-5-18", "/T", "/C", "/Q");
    }

    public static void UnprotectFolders()
    {
        var icacls = Paths.Sys("icacls.exe");
        foreach (var dir in new[] { Paths.InstallDir, Paths.DataDir })
        {
            Shell.Run(icacls, dir, "/setowner", "*S-1-5-32-544", "/T", "/C", "/Q");
            Shell.Run(icacls, dir, "/reset", "/T", "/C", "/Q");
        }
    }

    // ---------------- Güvenlik duvarı ----------------

    /// <summary>Dışarıya doğrudan DNS (53) ve DNS-over-TLS (853) trafiğini engeller. Eksikse true döner.</summary>
    public static bool EnsureFirewall()
    {
        bool missing = false;
        var netsh = Paths.Sys("netsh.exe");
        foreach (var (name, proto) in new[] { (FwUdp, "UDP"), (FwTcp, "TCP") })
        {
            var show = Shell.Run(netsh, "advfirewall", "firewall", "show", "rule", "name=" + name);
            if (show.Code == 0) continue;
            missing = true;
            var add = Shell.Run(netsh, "advfirewall", "firewall", "add", "rule", "name=" + name, "dir=out",
                "action=block", "protocol=" + proto, "remoteport=53,853", "remoteip=" + FwRemoteIps, "profile=any");
            if (add.Code != 0) Log.Write($"Güvenlik duvarı kuralı eklenemedi ({name}): {add.Output.Trim()}");
        }
        return missing;
    }

    public static void RemoveFirewall()
    {
        var netsh = Paths.Sys("netsh.exe");
        Shell.Run(netsh, "advfirewall", "firewall", "delete", "rule", "name=" + FwUdp);
        Shell.Run(netsh, "advfirewall", "firewall", "delete", "rule", "name=" + FwTcp);
    }

    // ---------------- Tarayıcı politikaları ----------------

    static readonly (string Key, string Name, object Value, RegistryValueKind Kind)[] Policies =
    {
        (@"SOFTWARE\Policies\Google\Chrome", "DnsOverHttpsMode", "off", RegistryValueKind.String),
        (@"SOFTWARE\Policies\Microsoft\Edge", "DnsOverHttpsMode", "off", RegistryValueKind.String),
        (@"SOFTWARE\Policies\BraveSoftware\Brave", "DnsOverHttpsMode", "off", RegistryValueKind.String),
        (@"SOFTWARE\Policies\BraveSoftware\Brave", "TorDisabled", 1, RegistryValueKind.DWord),
        (@"SOFTWARE\Policies\Vivaldi", "DnsOverHttpsMode", "off", RegistryValueKind.String),
        (@"SOFTWARE\Policies\Yandex\YandexBrowser", "DnsOverHttpsMode", "off", RegistryValueKind.String),
        (@"SOFTWARE\Policies\Mozilla\Firefox\DNSOverHTTPS", "Enabled", 0, RegistryValueKind.DWord),
        (@"SOFTWARE\Policies\Mozilla\Firefox\DNSOverHTTPS", "Locked", 1, RegistryValueKind.DWord),
    };

    /// <summary>Tarayıcıların kendi şifreli DNS'ini kapatır. Bir değer silinmiş/değişmişse true döner.</summary>
    public static bool EnsureBrowserPolicies()
    {
        bool changed = false;
        foreach (var p in Policies)
        {
            try
            {
                using var k = Registry.LocalMachine.CreateSubKey(p.Key, true);
                var cur = k.GetValue(p.Name);
                if (cur == null || cur.ToString() != p.Value.ToString())
                {
                    k.SetValue(p.Name, p.Value, p.Kind);
                    changed = true;
                }
            }
            catch (Exception ex) { Log.Write($"Politika {p.Key}\\{p.Name}: {ex.Message}"); }
        }
        return changed;
    }

    public static void RemoveBrowserPolicies()
    {
        foreach (var p in Policies)
        {
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(p.Key, true);
                k?.DeleteValue(p.Name, false);
            }
            catch { }
        }
    }

    // ---------------- Başlangıç, kaldırma kaydı, güvenli mod ----------------

    const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\TemizSayfa";

    public static void EnsureStartupAndUninstallEntry()
    {
        try
        {
            using (var run = Registry.LocalMachine.CreateSubKey(RunKey, true))
            {
                var want = $"\"{Paths.InstalledExe}\" --tray";
                if (run.GetValue("TemizSayfa") as string != want) run.SetValue("TemizSayfa", want);
            }
            using var u = Registry.LocalMachine.CreateSubKey(UninstallKey, true);
            u.SetValue("DisplayName", "Temiz Sayfa - Bahis Engelleyici");
            u.SetValue("UninstallString", $"\"{Paths.InstalledExe}\" --uninstall");
            u.SetValue("DisplayIcon", Paths.InstalledExe);
            u.SetValue("DisplayVersion", Paths.Version);
            u.SetValue("Publisher", "Temiz Sayfa");
            u.SetValue("NoModify", 1, RegistryValueKind.DWord);
            u.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        catch (Exception ex) { Log.Write("Başlangıç kaydı: " + ex.Message); }
    }

    public static void RemoveStartupAndUninstallEntry()
    {
        try
        {
            using (var run = Registry.LocalMachine.OpenSubKey(RunKey, true)) run?.DeleteValue("TemizSayfa", false);
            Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, false);
        }
        catch { }
    }

    public static void EnsureSafeMode()
    {
        foreach (var mode in new[] { "Minimal", "Network" })
            foreach (var s in Services)
            {
                try
                {
                    using var k = Registry.LocalMachine.CreateSubKey($@"SYSTEM\CurrentControlSet\Control\SafeBoot\{mode}\{s}", true);
                    k.SetValue("", "Service");
                }
                catch (Exception ex) { Log.Write("Güvenli mod kaydı: " + ex.Message); }
            }
    }

    public static void RemoveSafeMode()
    {
        foreach (var mode in new[] { "Minimal", "Network" })
            foreach (var s in Services)
                try { Registry.LocalMachine.DeleteSubKeyTree($@"SYSTEM\CurrentControlSet\Control\SafeBoot\{mode}\{s}", false); } catch { }
    }

    const string PowerKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Power";

    /// <summary>Hızlı başlatma kapatılır ki kapanışlar alarm sunucusuna doğru bildirilsin.</summary>
    public static void DisableFastStartup(State st)
    {
        try
        {
            using var k = Registry.LocalMachine.CreateSubKey(PowerKey, true);
            if (st.OriginalHiberboot == null) st.OriginalHiberboot = k.GetValue("HiberbootEnabled") as int? ?? 1;
            k.SetValue("HiberbootEnabled", 0, RegistryValueKind.DWord);
        }
        catch (Exception ex) { Log.Write("Hızlı başlatma: " + ex.Message); }
    }

    public static void RestoreFastStartup(State st)
    {
        try
        {
            using var k = Registry.LocalMachine.CreateSubKey(PowerKey, true);
            k.SetValue("HiberbootEnabled", st.OriginalHiberboot ?? 1, RegistryValueKind.DWord);
        }
        catch { }
    }

    // ---------------- DNS ayarları ----------------

    static bool IsOurs(IPAddress a) =>
        IPAddress.IsLoopback(a) ||
        (a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && a.ToString().StartsWith("fec0:0:0:ffff::", StringComparison.OrdinalIgnoreCase));

    static IEnumerable<(NetworkInterface Ni, int Index)> Adapters(bool onlyUp)
    {
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            if (onlyUp && ni.OperationalStatus != OperationalStatus.Up) continue;
            int idx = -1;
            try
            {
                var p = ni.GetIPProperties();
                try { idx = p.GetIPv4Properties()?.Index ?? -1; } catch { }
                if (idx < 0) try { idx = p.GetIPv6Properties()?.Index ?? -1; } catch { }
            }
            catch { }
            if (idx >= 0) yield return (ni, idx);
        }
    }

    /// <summary>
    /// Tüm etkin ağ bağdaştırıcılarının DNS'ini 127.0.0.1 / ::1 yapar.
    /// Daha önce ayarlanmış bir bağdaştırıcı değiştirilmişse adını döndürür (kurcalama).
    /// </summary>
    public static List<string> EnforceDns(State st)
    {
        var tampered = new List<string>();
        bool any = false;
        foreach (var (ni, idx) in Adapters(onlyUp: true))
        {
            IPAddressCollection dns;
            try { dns = ni.GetIPProperties().DnsAddresses; } catch { continue; }
            bool ok = dns.Count > 0 && dns.All(IsOurs) && dns.Any(IPAddress.IsLoopback);
            if (ok)
            {
                if (!st.ConfiguredAdapters.Contains(ni.Id)) st.ConfiguredAdapters.Add(ni.Id);
                continue;
            }

            if (st.ConfiguredAdapters.Contains(ni.Id)) tampered.Add(ni.Name);
            var r = Shell.PowerShell($"Set-DnsClientServerAddress -InterfaceIndex {idx} -ServerAddresses ('127.0.0.1','::1') -ErrorAction Stop");
            if (r.Code != 0)
                r = Shell.PowerShell($"Set-DnsClientServerAddress -InterfaceIndex {idx} -ServerAddresses ('127.0.0.1') -ErrorAction Stop");
            if (r.Code == 0)
            {
                if (!st.ConfiguredAdapters.Contains(ni.Id)) st.ConfiguredAdapters.Add(ni.Id);
                Log.Write($"DNS ayarlandı: {ni.Name}");
                any = true;
            }
            else Log.Write($"DNS ayarlanamadı ({ni.Name}): {r.Output.Trim()}");
        }
        if (any) Shell.FlushDns();
        return tampered;
    }

    public static void ResetDns(State st)
    {
        foreach (var (ni, idx) in Adapters(onlyUp: false))
        {
            if (!st.ConfiguredAdapters.Contains(ni.Id)) continue;
            Shell.PowerShell($"Set-DnsClientServerAddress -InterfaceIndex {idx} -ResetServerAddresses");
        }
        st.ConfiguredAdapters.Clear();
        Shell.FlushDns();
    }

    // ---------------- 53. port çakışması ----------------

    /// <summary>
    /// 127.0.0.1:53'ü tutan başka bir DNS programı (dnscrypt-proxy vb.) varsa durdurur ve servisini
    /// devre dışı bırakır (silmez). Durdurulan programların adlarını döndürür.
    /// </summary>
    public static List<string> FreePort53()
    {
        var stopped = new List<string>();
        const string find =
            "$a='127.0.0.1','::1','0.0.0.0','::'; $p=@();" +
            "$p += Get-NetUDPEndpoint -LocalPort 53 -EA SilentlyContinue | ? { $a -contains $_.LocalAddress } | % OwningProcess;" +
            "$p += Get-NetTCPConnection -LocalPort 53 -State Listen -EA SilentlyContinue | ? { $a -contains $_.LocalAddress } | % OwningProcess;" +
            "$p | sort -Unique";
        var r = Shell.PowerShell(find);
        foreach (var line in r.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(line, out var pid) || pid <= 4 || pid == Environment.ProcessId) continue;
            string name;
            System.Diagnostics.Process proc;
            try { proc = System.Diagnostics.Process.GetProcessById(pid); name = proc.ProcessName; }
            catch { continue; }
            if (name.Equals("svchost", StringComparison.OrdinalIgnoreCase))
            {
                Log.Write("53. port bir Windows hizmeti (svchost) tarafından kullanılıyor; dokunulmadı.");
                continue;
            }
            var svcs = Shell.PowerShell($"Get-CimInstance Win32_Service -Filter 'ProcessId={pid}' | % Name").Output
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var svc in svcs)
            {
                Shell.Sc("config", svc, "start=", "disabled");
                Shell.Sc("stop", svc);
            }
            try { proc.Kill(true); } catch { }
            Log.Write($"53. portu tutan program durduruldu: {name} (pid {pid}, servis: {string.Join(",", svcs)})");
            stopped.Add(name);
        }
        return stopped;
    }

    // ---------------- hosts dosyası ----------------

    /// <summary>hosts dosyasına eklenmiş bahis adreslerini devre dışı bırakır. Değişiklik yaptıysa true.</summary>
    public static bool CleanHosts(Blocklist bl)
    {
        try
        {
            var path = Paths.HostsFile;
            if (!File.Exists(path)) return false;
            var lines = File.ReadAllLines(path);
            bool changed = false;
            for (int i = 0; i < lines.Length; i++)
            {
                var t = lines[i].Trim();
                if (t.Length == 0 || t.StartsWith('#')) continue;
                var body = t.Split('#')[0];
                var parts = body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Skip(1).Any(bl.IsBlocked))
                {
                    lines[i] = "# [Temiz Sayfa devre dışı bıraktı] " + lines[i];
                    changed = true;
                }
            }
            if (changed)
            {
                var attr = File.GetAttributes(path);
                if (attr.HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(path, attr & ~FileAttributes.ReadOnly);
                File.WriteAllLines(path, lines);
                Shell.FlushDns();
            }
            return changed;
        }
        catch (Exception ex) { Log.Write("hosts: " + ex.Message); return false; }
    }

    // ---------------- Hepsi ----------------

    public static void ApplyAll(State st, Blocklist bl)
    {
        Shell.Sc("config", Paths.MainService, "DisplayName=", "Temiz Sayfa Koruma Servisi");
        Shell.Sc("config", Paths.WatchdogService, "DisplayName=", "Temiz Sayfa Bekçi Servisi");
        Shell.Sc("description", Paths.MainService, "Temiz Sayfa: bahis ve kumar sitelerini engeller.");
        Shell.Sc("description", Paths.WatchdogService, "Temiz Sayfa koruma servisinin çalışmasını denetler.");
        ProtectServices();
        foreach (var s in Services) ConfigureRecovery(s);
        EnsureSafeMode();
        DisableFastStartup(st);
        EnsureStartupAndUninstallEntry();
        EnsureBrowserPolicies();
        EnsureFirewall();
        EnforceDns(st);
        CleanHosts(bl);
        ProtectFolders();
    }

    public static void RemoveAll(State st)
    {
        ResetDns(st);
        RemoveFirewall();
        RemoveBrowserPolicies();
        RemoveStartupAndUninstallEntry();
        RemoveSafeMode();
        RestoreFastStartup(st);
        UnprotectServices();
        UnprotectFolders();
    }
}
