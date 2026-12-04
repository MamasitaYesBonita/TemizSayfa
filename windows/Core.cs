using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;

namespace TemizSayfa;

/// <summary>Ana servisin bütün işi: DNS filtresi, korumalar, kodlar, alarm sinyali.</summary>
public sealed class Core
{
    const string RemoteListUrl = "https://raw.githubusercontent.com/blocklistproject/Lists/master/gambling.txt";

    readonly object gate = new();
    readonly Blocklist blocklist = new();
    readonly List<BlockEvent> events = new();
    long eventId;
    int blockedToday;
    DateTime blockedDay = DateTime.Today;

    Config cfg = new();
    State st = new();
    Notifier notifier = null!;
    DnsProxy proxy = null!;
    DateTime startedUtc = DateTime.UtcNow;
    DateTime bootUtc;
    CancellationToken ct;
    volatile bool uninstallStarted;
    volatile bool stopping; // kaldırma veya güncelleme başladı

    string User => string.IsNullOrWhiteSpace(cfg.UserName) ? "Kullanıcı" : cfg.UserName;

    public async Task RunAsync(CancellationToken token)
    {
        ct = token;
        Log.Write($"Temiz Sayfa servisi başlıyor (sürüm {Paths.Version})");
        var loaded = Store.LoadConfig();
        if (loaded == null) { Log.Write("config.json okunamadı, servis boşta."); return; }
        cfg = loaded;

        bootUtc = DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);
        bool killed;
        lock (gate)
        {
            st = Store.LoadState();
            bool sameBoot = Math.Abs((bootUtc - st.LastBootUtc).TotalMinutes) < 2;
            killed = !st.CleanStop && sameBoot && st.InstallNotified;
            st.CleanStop = false;
            st.LastBootUtc = bootUtc;
            if (st.Updating) { st.Updating = false; killed = false; Log.Write("Güncelleme tamamlandı"); }
            Save();
        }

        try { File.Delete(Path.Combine(Paths.InstallDir, "TemizSayfa.old.exe")); } catch { }

        Heartbeat.Cfg = cfg;
        notifier = new Notifier(cfg);
        _ = Task.Run(() => notifier.Run(ct));

        blocklist.SetWhitelist(st.Whitelist);
        try { blocklist.LoadRemoteFile(Paths.RemoteListFile); } catch (Exception ex) { Log.Write("Liste okunamadı: " + ex.Message); }
        Log.Write($"Site listesi: {blocklist.RemoteCount} adres");

        proxy = new DnsProxy(blocklist.IsBlocked, OnBlocked) { OnPortBusy = ResolvePortConflict };
        proxy.Start(ct);
        for (int i = 0; i < 120 && !proxy.Listening; i++) await Task.Delay(250, ct);

        if (st.Uninstalling) { _ = Task.Run(Uninstall); return; }

        try { lock (gate) { Hardening.ApplyAll(st, blocklist); st.HardeningApplied = true; Save(); } }
        catch (Exception ex) { Log.Write("Koruma uygulanırken hata: " + ex); }

        if (!st.InstallNotified)
        {
            notifier.Send(
                $"🛡 Merhaba {cfg.FriendName}!\n\n{User} seni Temiz Sayfa programında güvendiği kişi olarak seçti. " +
                "Temiz Sayfa, bilgisayarında bahis ve kumar sitelerini engelliyor.\n\n" +
                $"• {User} yanlışlıkla engellenen bir siteye erişmek istediğinde onay kodu sana gelecek.\n" +
                $"• Programı kaldırmak isterse önce {cfg.UninstallDelayHours} saat bekleme başlayacak, sonra kod sana gelecek.\n" +
                "• Programla oynanırsa sana haber vereceğim.\n\n" +
                "Kodu vermek tamamen senin kararın. Emin değilsen önce onunla konuş. Desteğin için teşekkürler 🙏");
            lock (gate) { st.InstallNotified = true; Save(); }
        }
        else if (killed)
        {
            notifier.Alert("kill", "Temiz Sayfa servisi zorla kapatıldı ve otomatik olarak yeniden başlatıldı.");
        }

        _ = Task.Run(PipeLoop);
        _ = SendHeartbeat("start");

        await Task.WhenAll(
            Loop(TimeSpan.FromSeconds(15), EnforceTick),
            Loop(TimeSpan.FromMinutes(5), () => SendHeartbeat("alive").Wait()),
            Loop(TimeSpan.FromMinutes(1), UninstallTick),
            Loop(TimeSpan.FromSeconds(10), WatchdogTick),
            Loop(TimeSpan.FromHours(1), () => UpdateRemoteList().Wait()),
            Loop(TimeSpan.FromHours(1), WeeklyTick));
    }

    async Task Loop(TimeSpan every, Action work)
    {
        while (!ct.IsCancellationRequested && !stopping)
        {
            try { work(); } catch (Exception ex) { Log.Write("Döngü hatası: " + ex.Message); }
            try { await Task.Delay(every, ct); } catch (OperationCanceledException) { return; }
        }
    }

    void Save() => Store.SaveState(st);

    public void OnStopping(string ev)
    {
        try
        {
            lock (gate) { st.CleanStop = true; Save(); }
            if (!uninstallStarted) SendHeartbeat(ev).Wait(4000);
        }
        catch { }
    }

    public void PowerEvent(string ev) => _ = SendHeartbeat(ev);

    Task SendHeartbeat(string ev) => Heartbeat.Send(cfg.HeartbeatUrl, cfg.HeartbeatSecret, ev, startedUtc, bootUtc);

    DateTime lastConflictFix = DateTime.MinValue;

    void ResolvePortConflict()
    {
        if (DateTime.UtcNow - lastConflictFix < TimeSpan.FromSeconds(60)) return;
        lastConflictFix = DateTime.UtcNow;
        var stopped = Hardening.FreePort53();
        if (stopped.Count > 0)
            notifier.Alert("dnsconflict",
                $"Bilgisayardaki şu DNS programı durduruldu: {string.Join(", ", stopped.Distinct())}. " +
                "Bu tür programlar bahis engelini atlatabildiği için Temiz Sayfa çalışırken kapalı kalır " +
                "(program silinmedi, sadece durduruldu).");
    }

    // ---------------- Engelleme olayları ----------------

    void OnBlocked(string domain)
    {
        lock (events)
        {
            var now = DateTime.UtcNow;
            if (DateTime.Today != blockedDay) { blockedDay = DateTime.Today; blockedToday = 0; }
            if (events.Any(e => e.Domain == domain && now - e.Utc < TimeSpan.FromSeconds(30))) return;
            blockedToday++;
            events.Add(new BlockEvent { Id = ++eventId, Utc = now, Domain = domain, Reason = blocklist.Check(domain) ?? "" });
            if (events.Count > 200) events.RemoveRange(0, events.Count - 200);
        }
    }

    // ---------------- Periyodik kontroller ----------------

    int enforceTicks;

    void EnforceTick()
    {
        enforceTicks++;
        List<string> tampered;
        lock (gate)
        {
            int before = st.Whitelist.Count;
            st.Whitelist.RemoveAll(w => w.UntilUtc is { } u && u < DateTime.UtcNow);
            if (st.Whitelist.Count != before) { blocklist.SetWhitelist(st.Whitelist); Shell.FlushDns(); }
            tampered = Hardening.EnforceDns(st);
            Save();
        }
        if (tampered.Count > 0)
            notifier.Alert("dns", $"Ağ bağdaştırıcısının DNS ayarı değiştirilmişti ({string.Join(", ", tampered)}). Temiz Sayfa geri aldı.");

        if (Hardening.CleanHosts(blocklist))
            notifier.Alert("hosts", "hosts dosyasına bahis sitesi eklenmişti. Temiz Sayfa devre dışı bıraktı.");

        if (enforceTicks % 4 == 0)
        {
            if (Hardening.EnsureFirewall())
                notifier.Alert("firewall", "Güvenlik duvarındaki Temiz Sayfa kuralı silinmişti. Temiz Sayfa geri ekledi.");
            if (Hardening.EnsureBrowserPolicies())
                notifier.Alert("policy", "Tarayıcı güvenlik ayarları değiştirilmişti. Temiz Sayfa geri aldı.");
            Hardening.EnsureStartupAndUninstallEntry();
        }
        if (enforceTicks % 40 == 0) Hardening.ProtectServices();
    }

    bool watchdogSeenRunning;

    void WatchdogTick()
    {
        using var sc = new ServiceController(Paths.WatchdogService);
        sc.Refresh();
        if (sc.Status == ServiceControllerStatus.Running) { watchdogSeenRunning = true; return; }
        if (sc.Status == ServiceControllerStatus.Stopped)
        {
            if (watchdogSeenRunning) notifier.Alert("watchdog", "Temiz Sayfa bekçi servisi durdurulmuştu. Yeniden başlatıldı.");
            sc.Start();
        }
    }

    async Task UpdateRemoteList()
    {
        DateTime? last;
        lock (gate) last = st.RemoteListUpdatedUtc;
        if (last is { } l && DateTime.UtcNow - l < TimeSpan.FromHours(24) && File.Exists(Paths.RemoteListFile)) return;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
            var bytes = await http.GetByteArrayAsync(RemoteListUrl, ct);
            if (bytes.Length < 10_000) return;
            var tmp = Paths.RemoteListFile + ".tmp";
            await File.WriteAllBytesAsync(tmp, bytes, ct);
            File.Move(tmp, Paths.RemoteListFile, true);
            blocklist.LoadRemoteFile(Paths.RemoteListFile);
            lock (gate) { st.RemoteListUpdatedUtc = DateTime.UtcNow; Save(); }
            Log.Write($"Site listesi güncellendi: {blocklist.RemoteCount} adres");
        }
        catch (Exception ex) { Log.Write("Liste indirilemedi: " + ex.Message); }
    }

    void UninstallTick()
    {
        string? code = null;
        bool lapsed = false;
        lock (gate)
        {
            var now = DateTime.UtcNow;
            st.Codes.RemoveAll(c => c.ExpiresUtc < now);
            if (st.UninstallRequestedUtc is not { } req) return;
            if (!st.UninstallCodeSent && now >= req.AddHours(cfg.UninstallDelayHours))
            {
                code = NewCode("uninstall", "", 0, TimeSpan.FromHours(24));
                st.UninstallCodeSent = true;
                Save();
            }
            else if (st.UninstallCodeSent && !st.Codes.Any(c => c.Purpose == "uninstall"))
            {
                st.UninstallRequestedUtc = null;
                st.UninstallCodeSent = false;
                lapsed = true;
                Save();
            }
        }
        if (code != null)
            notifier.Send(
                $"⏳ {User} için bekleme süresi doldu.\n\nTemiz Sayfa'ı KALDIRMA kodu: {code}\n(24 saat geçerli)\n\n" +
                "Bu kodu verirsen bahis engeli tamamen kalkar. Vermemek de tamamen senin hakkın; önce onunla konuşmak iyi olabilir.");
        if (lapsed)
            notifier.Send($"ℹ️ {User}'nin kaldırma kodu kullanılmadan süresi doldu. Temiz Sayfa çalışmaya devam ediyor.");
    }

    // ---------------- Haftalık durum mesajı ----------------

    /// <summary>
    /// Arkadaşa haftada bir "çalışıyor" mesajı. Alarm sunucusu kurmayanlar için basit bir güvence:
    /// mesaj gelmeyi bırakırsa arkadaş bir şeylerin ters gittiğini anlar.
    /// </summary>
    void WeeklyTick()
    {
        int days;
        lock (gate)
        {
            var now = DateTime.UtcNow;
            st.InstalledUtc ??= now;
            var last = st.LastWeeklyUtc ?? st.InstalledUtc.Value;
            if (now - last < TimeSpan.FromDays(7)) { Save(); return; }
            st.LastWeeklyUtc = now;
            days = (int)(now - st.InstalledUtc.Value).TotalDays;
            Save();
        }
        notifier.Send(
            $"📅 Haftalık durum\n\n{User}'nin bilgisayarında Temiz Sayfa {days} gündür çalışıyor ✅\n\n" +
            "Bu mesaj her hafta gelir. Bir hafta gelmezse program kapatılmış olabilir; ona bir sor. Desteğin için teşekkürler 🙏");
    }

    // ---------------- Kodlar ----------------

    string NewCode(string purpose, string domain, int minutes, TimeSpan validity)
    {
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var salt = RandomNumberGenerator.GetBytes(16);
        st.Codes.Add(new PendingCode
        {
            Id = Guid.NewGuid().ToString("N"),
            Purpose = purpose,
            Domain = domain,
            Minutes = minutes,
            Salt = Convert.ToBase64String(salt),
            Hash = Convert.ToBase64String(HashCode(salt, code)),
            ExpiresUtc = DateTime.UtcNow + validity,
        });
        return code;
    }

    static byte[] HashCode(byte[] salt, string code) =>
        SHA256.HashData(salt.Concat(Encoding.UTF8.GetBytes(code)).ToArray());

    static string DurationText(int minutes) => minutes switch
    {
        0 => "kalıcı olarak",
        60 => "1 saatliğine",
        1440 => "1 günlüğüne",
        _ => $"{minutes} dakikalığına",
    };

    // ---------------- Uygulama ile iletişim ----------------

    async Task PipeLoop()
    {
        while (!ct.IsCancellationRequested && !stopping)
        {
            NamedPipeServerStream server;
            try
            {
                var ps = new PipeSecurity();
                ps.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
                    PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
                ps.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                    PipeAccessRights.FullControl, AccessControlType.Allow));
                server = NamedPipeServerStreamAcl.Create(Paths.PipeName, PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous,
                    8192, 8192, ps);
            }
            catch (Exception ex)
            {
                Log.Write("Pipe açılamadı: " + ex.Message);
                await Task.Delay(5000);
                continue;
            }

            try { await server.WaitForConnectionAsync(ct); }
            catch { server.Dispose(); continue; }
            _ = Task.Run(() => HandleClient(server));
        }
    }

    async Task HandleClient(NamedPipeServerStream server)
    {
        using (server)
        {
            try
            {
                var reader = new StreamReader(server, Encoding.UTF8);
                var writer = new StreamWriter(server, new UTF8Encoding(false)) { AutoFlush = true };
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var line = await reader.ReadLineAsync(cts.Token);
                if (line == null) return;
                var req = JsonSerializer.Deserialize<Req>(line, Json.Compact) ?? new Req();
                Resp resp;
                try { resp = await HandleRequest(req); }
                catch (Exception ex) { Log.Write("İstek hatası: " + ex); resp = Resp.Bad("Beklenmeyen hata: " + ex.Message); }
                await writer.WriteLineAsync(JsonSerializer.Serialize(resp, Json.Compact));
            }
            catch { }
        }
    }

    async Task<Resp> HandleRequest(Req req)
    {
        switch (req.Cmd)
        {
            case "status": return StatusResp();
            case "events":
                lock (events) return new Resp { Ok = true, Events = events.Where(e => e.Id > req.Since).ToList() };
            case "request_unlock": return RequestUnlock(req);
            case "submit_code": return SubmitCode(req.Code);
            case "request_uninstall": return RequestUninstall(req.Reason);
            case "cancel_uninstall": return CancelUninstall();
            case "set_heartbeat": return await SetHeartbeat(req);
            case "request_update": return RequestUpdate(req.Url);
            case "find_pair":
            {
                var c = await Telegram.FindPairing(cfg.BotToken, req.Domain ?? "");
                return new Resp { Ok = c != null, Chats = c == null ? new() : new() { c } };
            }
            case "test_telegram":
            {
                var r = await Telegram.Send(cfg.BotToken, cfg.FriendChatId,
                    $"🔧 Temiz Sayfa bağlantı testi ({User} - bilgisayar). Bu mesajı aldıysan her şey yolunda.");
                return r == 0 ? Resp.Good("Test mesajı arkadaşına gönderildi.") : Resp.Bad("Gönderilemedi:\n" + Telegram.LastError);
            }
            case "repair_link": return await RepairLink(req);
            case "bot_name":
            {
                var n = await Telegram.GetMe(cfg.BotToken);
                return n == null ? Resp.Bad("Bot tokenı geçersiz.") : Resp.Good(n);
            }
            case "list_chats": return new Resp { Ok = true, Chats = await Telegram.GetPrivateChats(cfg.BotToken) };
            case "request_friend_change": return await RequestFriendChange(req);
            default: return Resp.Bad("Bilinmeyen komut");
        }
    }

    Resp StatusResp()
    {
        lock (gate)
        {
            var info = new StatusInfo
            {
                UserName = User,
                FriendName = cfg.FriendName,
                FriendChatId = cfg.FriendChatId,
                BotToken = string.IsNullOrWhiteSpace(cfg.HeartbeatUrl) ? cfg.BotToken : "",
                DnsActive = proxy.Listening,
                ListCount = blocklist.RemoteCount,
                UninstallRequestedUtc = st.UninstallRequestedUtc,
                UninstallCodeAtUtc = st.UninstallRequestedUtc?.AddHours(cfg.UninstallDelayHours),
                UninstallCodeSent = st.UninstallCodeSent,
                HeartbeatConfigured = !string.IsNullOrWhiteSpace(cfg.HeartbeatUrl),
                TelegramError = Telegram.LastError,
                TelegramErrorUtc = Telegram.LastErrorUtc,
                TelegramOkUtc = Telegram.LastOkUtc,
                PendingMessages = notifier.Pending,
                Whitelist = st.Whitelist.ToList(),
            };
            lock (events) info.BlockedToday = DateTime.Today == blockedDay ? blockedToday : 0;
            return new Resp { Ok = true, Status = info };
        }
    }

    Resp RequestUnlock(Req req)
    {
        var domain = Blocklist.Normalize(req.Domain ?? "");
        if (domain.StartsWith("www.")) domain = domain[4..];
        if (domain.Length < 3 || domain.Length > 200 || !domain.Contains('.') ||
            !domain.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-'))
            return Resp.Bad("Geçerli bir adres yaz (örnek: ornek.com).");
        if (blocklist.IsHardBlocked(domain))
            return Resp.Bad("Bu adres filtreyi atlatmak için kullanılan bir şifreli DNS servisi; açılamaz.");
        if (!blocklist.IsBlocked(domain) && !blocklist.IsBlocked("www." + domain))
            return Resp.Bad("Bu adres zaten engelli değil. Sayfa açılmıyorsa başka bir alt adres engelleniyor olabilir; engel bildirimindeki adresi kullan.");
        var reason = (req.Reason ?? "").Trim();
        if (reason.Length < 5) return Resp.Bad("Arkadaşının karar verebilmesi için kısa bir sebep yaz.");
        if (reason.Length > 300) reason = reason[..300];
        int minutes = req.Minutes is 60 or 1440 or 0 ? req.Minutes : 60;

        string code;
        lock (gate)
        {
            var now = DateTime.UtcNow;
            st.UnlockRequests.RemoveAll(t => now - t > TimeSpan.FromHours(1));
            if (st.UnlockRequests.Count >= 5)
                return Resp.Bad("Bir saat içinde en fazla 5 istek gönderebilirsin. Biraz sonra tekrar dene.");
            st.UnlockRequests.Add(now);
            code = NewCode("unlock", domain, minutes, TimeSpan.FromMinutes(30));
            Save();
        }

        var why = blocklist.Check(domain) ?? blocklist.Check("www." + domain) ?? "";
        notifier.Send(
            $"🔓 Erişim isteği\n\n{User} şu adresin {DurationText(minutes)} açılmasını istiyor:\n{domain}\n" +
            $"(Engel sebebi: {why})\n\nSebep: {reason}\n\n" +
            $"Adres bahis/kumarla ilgili DEĞİLSE ve uygun görüyorsan bu kodu ona ver:\n{code}\n(30 dakika geçerli)\n\n" +
            "Bahisle ilgiliyse ya da emin değilsen kodu verme.");
        return Resp.Good($"İstek {cfg.FriendName} adlı arkadaşına gönderildi. Kodu sana iletirse buraya gir.");
    }

    Resp SubmitCode(string? raw)
    {
        var code = new string((raw ?? "").Where(char.IsDigit).ToArray());
        if (code.Length != 6) return Resp.Bad("Kod 6 haneli olmalı.");

        PendingCode? match = null;
        bool lockout = false;
        lock (gate)
        {
            var now = DateTime.UtcNow;
            st.FailedAttempts.RemoveAll(t => now - t > TimeSpan.FromMinutes(15));
            if (st.FailedAttempts.Count >= 5) return Resp.Bad("Çok fazla yanlış deneme. 15 dakika sonra tekrar dene.");
            st.Codes.RemoveAll(c => c.ExpiresUtc < now);
            foreach (var c in st.Codes)
            {
                var h = HashCode(Convert.FromBase64String(c.Salt), code);
                if (CryptographicOperations.FixedTimeEquals(h, Convert.FromBase64String(c.Hash))) { match = c; break; }
            }
            if (match == null)
            {
                st.FailedAttempts.Add(now);
                lockout = st.FailedAttempts.Count >= 5;
                Save();
            }
            else
            {
                st.Codes.Remove(match);
                if (match.Purpose == "unlock")
                {
                    st.Whitelist.RemoveAll(w => w.Domain == match.Domain);
                    st.Whitelist.Add(new WhitelistEntry
                    {
                        Domain = match.Domain,
                        UntilUtc = match.Minutes == 0 ? null : now.AddMinutes(match.Minutes),
                    });
                    blocklist.SetWhitelist(st.Whitelist);
                }
                Save();
            }
        }

        if (match == null)
        {
            if (lockout) notifier.Alert("bruteforce", "Arka arkaya 5 kez yanlış onay kodu girildi.");
            return Resp.Bad("Kod yanlış ya da süresi dolmuş.");
        }

        if (match.Purpose == "unlock")
        {
            Shell.FlushDns();
            notifier.Send($"✅ {User} verdiğin kodu girdi: {match.Domain} {DurationText(match.Minutes)} açıldı.");
            return Resp.Good($"{match.Domain} {DurationText(match.Minutes)} açıldı. Tarayıcıyı yenile.");
        }

        if (match.Purpose == "friend")
        {
            ApplyFriendChange(match.Domain);
            return Resp.Good($"Güvendiğin kişi artık {cfg.FriendName}. Ona bilgilendirme mesajı gönderildi.");
        }

        if (match.Purpose == "update")
        {
            _ = Task.Run(async () => { await Task.Delay(1500); ApplyUpdate(); });
            return Resp.Good("Kod doğru. Temiz Sayfa güncelleniyor; yaklaşık 30 saniye sürecek. " +
                             "Sonra Temiz Sayfa simgesi kaybolursa C:\\Program Files\\TemizSayfa\\TemizSayfa.exe'yi tekrar aç.");
        }

        _ = Task.Run(async () => { await Task.Delay(1500); Uninstall(); });
        return Resp.Good("Kod doğru. Temiz Sayfa kaldırılıyor; birkaç saniye içinde tamamen silinecek.");
    }

    Resp RequestUninstall(string? reason)
    {
        lock (gate)
        {
            if (st.UninstallRequestedUtc != null) return Resp.Good("Zaten bekleyen bir kaldırma talebin var.");
            st.UninstallRequestedUtc = DateTime.UtcNow;
            st.UninstallCodeSent = false;
            Save();
        }
        var r = string.IsNullOrWhiteSpace(reason) ? "(yazılmadı)" : reason.Trim()[..Math.Min(reason.Trim().Length, 300)];
        notifier.Send(
            $"⚠️ {User}, Temiz Sayfa'ı kaldırmak için talepte bulundu.\nSebep: {r}\n\n" +
            $"{cfg.UninstallDelayHours} saatlik bekleme süresi başladı. Süre dolunca kaldırma kodu sana gelecek. " +
            "Bu arada onu arayıp nasıl olduğunu sormak iyi olabilir.");
        return Resp.Good($"Talep oluşturuldu. {cfg.UninstallDelayHours} saat sonra kod arkadaşına gidecek. İstediğin zaman iptal edebilirsin.");
    }

    Resp CancelUninstall()
    {
        lock (gate)
        {
            if (st.UninstallRequestedUtc == null) return Resp.Good("Bekleyen kaldırma talebi yok.");
            st.UninstallRequestedUtc = null;
            st.UninstallCodeSent = false;
            st.Codes.RemoveAll(c => c.Purpose == "uninstall");
            Save();
        }
        notifier.Send($"💪 {User} kaldırma talebini iptal etti. Temiz Sayfa çalışmaya devam ediyor.");
        return Resp.Good("Kaldırma talebi iptal edildi. Güzel karar 💪");
    }

    async Task<Resp> SetHeartbeat(Req req)
    {
        if (!string.IsNullOrWhiteSpace(cfg.HeartbeatUrl))
            return Resp.Bad("Alarm sunucusu zaten ayarlı. Değiştirmek için programı yeniden kurman gerekir.");
        var url = (req.Url ?? "").Trim().TrimEnd('/');
        if (!url.StartsWith("https://")) return Resp.Bad("Adres https:// ile başlamalı.");
        var secret = string.IsNullOrWhiteSpace(req.Secret) ? Telegram.NewSecret() : req.Secret.Trim();
        if (!await Heartbeat.Send(url, secret, "test", startedUtc, bootUtc, cfg))
            return Resp.Bad("Alarm sunucusuna bağlanılamadı ya da sunucu başka bir kuruluma ait. Adresi kontrol et.");
        cfg.HeartbeatUrl = url;
        cfg.HeartbeatSecret = secret;
        Store.SaveConfig(cfg);
        return Resp.Good("Alarm sunucusu bağlandı.");
    }

    // ---------------- Telegram bağlantısını onarma ----------------

    /// <summary>
    /// Bozuk bağlantıyı (iptal edilmiş token ve/veya yanlış arkadaş numarası) onarır.
    /// Çalışan bir bağlantı ya da çalışan arkadaş numarası değiştirilemez; yeni ayarla arkadaşa
    /// mesaj başarıyla gitmeden hiçbir şey kaydedilmez.
    /// </summary>
    async Task<Resp> RepairLink(Req req)
    {
        var oldTok = cfg.BotToken;
        var oldChat = cfg.FriendChatId;
        int ts = await Telegram.TokenStatus(oldTok);
        if (ts == -1) return Resp.Bad("Telegram'a ulaşılamadı. İnternet bağlantını kontrol et.");
        bool oldTokOk = ts == 200, oldChatOk = false;
        if (oldTokOk)
        {
            int cs = await Telegram.ChatStatus(oldTok, oldChat);
            if (cs == -1) return Resp.Bad("Telegram'a ulaşılamadı. Tekrar dene.");
            oldChatOk = cs == 200;
        }
        if (oldTokOk && oldChatOk) return Resp.Bad("Bağlantı zaten çalışıyor; değiştirilecek bir şey yok.");

        var newTok = Telegram.CleanToken(req.Url);
        if (newTok.Length == 0) newTok = oldTok;
        if (await Telegram.TokenStatus(newTok) != 200) return Resp.Bad("Bot tokenı doğrulanamadı. BotFather'daki güncel tokenı tamamen kopyala.");

        long newChat = oldChat;
        if (!string.IsNullOrWhiteSpace(req.Domain) && !long.TryParse(req.Domain, out newChat))
            return Resp.Bad("Arkadaş numarası geçersiz.");
        if (newChat != oldChat && await Telegram.ChatStatus(newTok, oldChat) == 200)
            return Resp.Bad("Kayıtlı arkadaşın bu botla çalışıyor; arkadaşı değiştirmek için \"Güvendiğim kişiyi değiştir\"i kullan.");

        var name = string.IsNullOrWhiteSpace(req.Reason) ? cfg.FriendName : req.Reason.Trim();
        var r = await Telegram.Send(newTok, newChat,
            $"🛡 Merhaba {name}!\n\n{User} bilgisayarındaki Temiz Sayfa'nın Telegram bağlantısını onardı; onay kodları ve uyarılar artık sana gelecek. " +
            "Kodu vermek tamamen senin kararın. Teşekkürler 🙏");
        if (r != 0) return Resp.Bad("Bu ayarlarla arkadaşına mesaj gönderilemedi. Arkadaşın bota BAŞLAT demiş olmalı.\n\nAyrıntı: " + Telegram.LastError);
        cfg.BotToken = newTok;
        cfg.FriendChatId = newChat;
        cfg.FriendName = name;
        Store.SaveConfig(cfg);
        Log.Write("Telegram bağlantısı onarıldı");
        return Resp.Good("Bağlantı onarıldı. Arkadaşına bilgilendirme mesajı gönderildi.");
    }

    // ---------------- Güvendiğin kişiyi değiştirme ----------------

    async Task<Resp> RequestFriendChange(Req req)
    {
        if (!long.TryParse(req.Domain, out var newId)) return Resp.Bad("Listeden bir kişi seç.");
        var chats = await Telegram.GetPrivateChats(cfg.BotToken);
        var chat = chats.FirstOrDefault(c => c.Id == newId);
        if (chat == null) return Resp.Bad("Bu kişi bota yazmamış görünüyor. BAŞLAT'a bastığından emin ol ve listeyi yenile.");
        if (newId == cfg.FriendChatId) return Resp.Bad("Bu kişi zaten güvendiğin kişi.");

        string code;
        lock (gate)
        {
            var now = DateTime.UtcNow;
            st.UnlockRequests.RemoveAll(t => now - t > TimeSpan.FromHours(1));
            if (st.UnlockRequests.Count >= 5) return Resp.Bad("Bir saat içinde en fazla 5 istek gönderebilirsin.");
            st.UnlockRequests.Add(now);
            st.Codes.RemoveAll(c => c.Purpose == "friend");
            code = NewCode("friend", $"{chat.Id}|{chat.Title}", 0, TimeSpan.FromMinutes(30));
            Save();
        }
        notifier.Send(
            $"👥 Değişiklik isteği\n\n{User}, Temiz Sayfa'daki güvendiği kişiyi değiştirmek istiyor.\n" +
            $"Yeni kişi: {chat.Title}\n\nBundan sonra kodlar ve uyarılar sana değil ona gidecek. " +
            $"Uygun görüyorsan bu kodu ver:\n{code}\n(30 dakika geçerli)");
        return Resp.Good($"Onay kodu şu anki güvendiğin kişiye ({cfg.FriendName}) gönderildi. Kodu buraya gir.");
    }

    void ApplyFriendChange(string data)
    {
        var parts = data.Split('|', 2);
        var oldName = cfg.FriendName;
        var oldId = cfg.FriendChatId;
        cfg.FriendChatId = long.Parse(parts[0]);
        cfg.FriendName = parts.Length > 1 ? parts[1] : "";
        Store.SaveConfig(cfg);
        Log.Write($"Güvendiğin kişi değişti: {oldName} -> {cfg.FriendName}");
        _ = Telegram.SendMessage(cfg.BotToken, oldId,
            $"ℹ️ Temiz Sayfa'da güvendiği kişi artık {cfg.FriendName}. Bundan sonra sana mesaj gelmeyecek. Teşekkürler 🙏");
        notifier.Send(
            $"🛡 Merhaba {cfg.FriendName}!\n\n{User} seni Temiz Sayfa programında güvendiği kişi olarak seçti. " +
            "Temiz Sayfa, bilgisayarında bahis ve kumar sitelerini engelliyor.\n\n" +
            $"• {User} yanlışlıkla engellenen bir siteye erişmek istediğinde onay kodu sana gelecek.\n" +
            $"• Programı kaldırmak isterse önce {cfg.UninstallDelayHours} saat bekleme başlayacak, sonra kod sana gelecek.\n" +
            "• Programla oynanırsa sana haber vereceğim.\n\n" +
            "Kodu vermek tamamen senin kararın. Emin değilsen önce onunla konuş. Desteğin için teşekkürler 🙏");
    }

    // ---------------- Güncelleme ----------------

    Resp RequestUpdate(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return Resp.Bad("Dosya bulunamadı.");
        var vi = FileVersionInfo.GetVersionInfo(path);
        if (vi.ProductName != "Temiz Sayfa") return Resp.Bad("Bu dosya bir Temiz Sayfa programı değil.");
        if (!Version.TryParse(vi.FileVersion, out var newVer) || newVer <= Version.Parse(Paths.Version))
            return Resp.Bad($"Bu dosyanın sürümü ({vi.FileVersion}) yüklü sürümden ({Paths.Version}) yeni değil.");

        // Dosya onaydan sonra değiştirilemesin diye hemen Temiz Sayfa'ın kendi klasörüne kopyalanır.
        File.Copy(path, Paths.StagedUpdate, true);
        string hash;
        using (var fs = File.OpenRead(Paths.StagedUpdate)) hash = Convert.ToHexString(SHA256.HashData(fs))[..16];

        string code;
        lock (gate)
        {
            var now = DateTime.UtcNow;
            st.UnlockRequests.RemoveAll(t => now - t > TimeSpan.FromHours(1));
            if (st.UnlockRequests.Count >= 5) return Resp.Bad("Bir saat içinde en fazla 5 istek gönderebilirsin.");
            st.UnlockRequests.Add(now);
            st.Codes.RemoveAll(c => c.Purpose == "update");
            code = NewCode("update", newVer.ToString(3), 0, TimeSpan.FromMinutes(30));
            Save();
        }
        notifier.Send(
            $"🔄 Güncelleme isteği\n\n{User}, Temiz Sayfa'ı {newVer.ToString(3)} sürümüne güncellemek istiyor (şu anki: {Paths.Version}).\n" +
            $"Dosya parmak izi: {hash}\n\n" +
            $"Sadece {User} sana güncelleme yaptığını kendisi söylediyse bu kodu ver:\n{code}\n(30 dakika geçerli)");
        return Resp.Good($"Güncelleme isteği {cfg.FriendName} adlı arkadaşına gönderildi. Kodu sana iletirse buraya gir.");
    }

    void ApplyUpdate()
    {
        if (stopping) return;
        stopping = true;
        Log.Write("Güncelleme başlıyor");
        lock (gate) { st.Updating = true; Save(); }
        notifier.SendNow($"✅ {User} güncelleme kodunu girdi, Temiz Sayfa güncelleniyor.").Wait(5000);

        var script = Path.Combine(Path.GetTempPath(), "temizsayfa-guncelle.cmd");
        File.WriteAllText(script, string.Join("\r\n", new[]
        {
            "@echo off",
            "ping -n 3 127.0.0.1 >nul",
            $"sc.exe stop {Paths.WatchdogService}",
            $"sc.exe stop {Paths.MainService}",
            "ping -n 6 127.0.0.1 >nul",
            "taskkill /f /im TemizSayfa.exe >nul 2>&1",
            "ping -n 3 127.0.0.1 >nul",
            $"copy /y \"{Paths.StagedUpdate}\" \"{Paths.InstalledExe}\"",
            $"del /f \"{Paths.StagedUpdate}\"",
            $"sc.exe start {Paths.MainService}",
            "del \"%~f0\"",
        }), Encoding.ASCII);
        Process.Start(new ProcessStartInfo(Paths.Sys("cmd.exe"), $"/c \"{script}\"") { UseShellExecute = false, CreateNoWindow = true });
    }

    // ---------------- Kaldırma ----------------

    void Uninstall()
    {
        if (uninstallStarted) return;
        uninstallStarted = true;
        stopping = true;
        Log.Write("Kaldırma başladı");
        try
        {
            lock (gate) { st.Uninstalling = true; Save(); }
            SendHeartbeat("uninstalled").Wait(5000);
            notifier.SendNow($"ℹ️ Temiz Sayfa, {User}'nin bilgisayarından kaldırıldı.").Wait(5000);
            lock (gate) { Hardening.RemoveAll(st); Save(); }
        }
        catch (Exception ex) { Log.Write("Kaldırma hatası: " + ex); }

        var script = Path.Combine(Path.GetTempPath(), "temizsayfa-kaldir.cmd");
        File.WriteAllText(script, string.Join("\r\n", new[]
        {
            "@echo off",
            "ping -n 4 127.0.0.1 >nul",
            $"sc.exe stop {Paths.WatchdogService}",
            $"sc.exe stop {Paths.MainService}",
            "ping -n 6 127.0.0.1 >nul",
            $"sc.exe delete {Paths.WatchdogService}",
            $"sc.exe delete {Paths.MainService}",
            "taskkill /f /im TemizSayfa.exe >nul 2>&1",
            "ping -n 3 127.0.0.1 >nul",
            $"rmdir /s /q \"{Paths.InstallDir}\"",
            $"rmdir /s /q \"{Paths.DataDir}\"",
            "del \"%~f0\"",
        }), Encoding.ASCII);
        Process.Start(new ProcessStartInfo(Paths.Sys("cmd.exe"), $"/c \"{script}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        });
    }
}
