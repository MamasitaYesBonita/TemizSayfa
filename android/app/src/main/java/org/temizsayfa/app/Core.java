package org.temizsayfa.app;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.admin.DevicePolicyManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.net.ConnectivityManager;
import android.net.LinkProperties;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.Uri;
import android.net.VpnService;
import android.util.Base64;

import java.io.File;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.SecureRandom;
import java.util.HashMap;
import java.util.Iterator;
import java.util.List;
import java.util.Map;

/** Uygulamanın asıl mantığı: kodlar, istekler, VPN yönetimi, periyodik kontroller. */
public final class Core {
    public static final class Result {
        public final boolean ok; public final String msg;
        Result(boolean ok, String msg) { this.ok = ok; this.msg = msg; }
    }

    static final String LIST_URL = "https://raw.githubusercontent.com/blocklistproject/Lists/master/gambling.txt";
    static final SecureRandom rnd = new SecureRandom();
    static final Object lock = new Object();

    static String user(Context c) { return Store.userName(c); }

    public static boolean guardSuspended(Context c) {
        return !Store.active(c) || Store.uninstalled(c) || Store.suspendUntil(c) > System.currentTimeMillis();
    }

    public static void init(Context c) {
        Rules.whitelist = Store.whitelist(c);
        if (Rules.remote.length == 0) Net.bg.execute(() -> Rules.loadHashFile(new File(c.getFilesDir(), "liste.bin")));
    }

    static String dur(int minutes) {
        if (minutes == 0) return "kalıcı olarak";
        if (minutes == 60) return "1 saatliğine";
        if (minutes == 1440) return "1 günlüğüne";
        return minutes + " dakikalığına";
    }

    // ---------------- Bot tokenı yenileme ----------------

    /** Kopyala-yapıştırdan gelen görünmez karakterleri ve boşlukları temizler. */
    public static String cleanToken(String t) {
        return t == null ? "" : t.replaceAll("[^A-Za-z0-9:_-]", "");
    }

    /**
     * Bozuk Telegram bağlantısını onarır (token ve/veya arkadaş numarası).
     * Kurallar: bağlantı çalışıyorsa hiçbir şey değiştirilemez; arkadaş numarası çalışıyorsa o numara
     * değiştirilemez; yeni ayarla arkadaşa karşılama mesajı başarıyla gönderilmeden hiçbir şey kaydedilmez.
     */
    public static Result repairLink(Context c, String tokenIn, String chatIn, String nameIn) {
        String oldTok = Store.botToken(c);
        long oldChat = Store.friendId(c);
        int ts = Net.tokenStatus(oldTok);
        if (ts == -1) return new Result(false, "Telegram'a ulaşılamadı. İnternet bağlantını kontrol edip tekrar dene.");
        boolean oldTokOk = ts == 200;
        boolean oldChatOk = false;
        if (oldTokOk) {
            int cs = Net.chatStatus(oldTok, oldChat);
            if (cs == -1) return new Result(false, "Telegram'a ulaşılamadı. Tekrar dene.");
            oldChatOk = cs == 200;
        }
        if (oldTokOk && oldChatOk) return new Result(false, "Bağlantı zaten çalışıyor; değiştirilecek bir şey yok.");

        String newTok = cleanToken(tokenIn);
        if (newTok.isEmpty()) newTok = oldTok;
        if (Net.tokenStatus(newTok) != 200) return new Result(false, "Bot tokenı doğrulanamadı. BotFather'daki güncel tokenı tamamen kopyala.");

        long newChat = oldChat;
        String digits = chatIn == null ? "" : chatIn.replaceAll("[^0-9-]", "");
        if (!digits.isEmpty()) {
            try { newChat = Long.parseLong(digits); } catch (Exception e) { return new Result(false, "CHAT_ID sadece rakamlardan oluşmalı."); }
        }
        // Eski numara geçerli bir sohbetse (sadece token bozuksa) numara değiştirilemez.
        if (oldTokOk && oldChatOk && newChat != oldChat) return new Result(false, "Arkadaşının numarası çalışıyor; değiştirilemez.");
        if (!oldTokOk && newChat != oldChat && Net.chatStatus(newTok, oldChat) == 200)
            return new Result(false, "Kayıtlı arkadaş numarası bu botla çalışıyor; numarayı değiştirmeye gerek yok. CHAT_ID alanını boş bırak.");

        String name = nameIn == null || nameIn.trim().isEmpty() ? Store.friendName(c) : nameIn.trim();
        int r = Net.sendResult(newTok, newChat,
                "🛡 Merhaba " + name + "!\n\n" + user(c) + " telefonundaki Temiz Sayfa'ın bağlantısını onardı; telefondan gelen " +
                "onay kodları ve uyarılar artık sana gelecek. Kodu vermek tamamen senin kararın. Teşekkürler 🙏");
        if (r != 0) return new Result(false, "Bu ayarlarla arkadaşına mesaj gönderilemedi. CHAT_ID'nin bilgisayardaki Durum penceresindekiyle " +
                "aynı olduğundan ve arkadaşının bota BAŞLAT dediğinden emin ol.\n\nAyrıntı: " + Net.lastError);
        Store.p(c).edit().putString("botToken", newTok).putLong("friendId", newChat).putString("friendName", name).apply();
        return new Result(true, "Bağlantı onarıldı. Arkadaşına bilgilendirme mesajı gönderildi.");
    }

    // ---------------- Kodlar ----------------

    static String newCode(Context c, String purpose, String data, long validMs) {
        String code = String.format("%06d", rnd.nextInt(1_000_000));
        byte[] salt = new byte[16];
        rnd.nextBytes(salt);
        Store.Code k = new Store.Code();
        k.purpose = purpose; k.data = data; k.expires = System.currentTimeMillis() + validMs;
        k.salt = Base64.encodeToString(salt, Base64.NO_WRAP);
        k.hash = Base64.encodeToString(hash(salt, code), Base64.NO_WRAP);
        List<Store.Code> list = Store.codes(c);
        list.add(k);
        Store.saveCodes(c, list);
        return code;
    }

    static byte[] hash(byte[] salt, String code) {
        try {
            MessageDigest md = MessageDigest.getInstance("SHA-256");
            md.update(salt);
            md.update(code.getBytes(StandardCharsets.UTF_8));
            return md.digest();
        } catch (Exception e) { throw new RuntimeException(e); }
    }

    static boolean rateLimited(Context c) {
        long now = System.currentTimeMillis();
        List<Long> req = Store.times(c, "requests");
        req.removeIf(t -> now - t > 3_600_000L);
        if (req.size() >= 5) return true;
        req.add(now);
        Store.saveTimes(c, "requests", req);
        return false;
    }

    public static Result requestUnlock(Context c, String rawDomain, String reason, int minutes) {
        synchronized (lock) {
            String d = Rules.normalize(rawDomain);
            if (d.startsWith("www.")) d = d.substring(4);
            if (d.length() < 3 || !d.contains(".") || !d.matches("[a-z0-9.-]+")) return new Result(false, "Geçerli bir adres yaz (örnek: ornek.com).");
            if (Rules.isHard(d)) return new Result(false, "Bu adres filtreyi atlatmaya yarayan bir şifreli DNS servisi; açılamaz.");
            if (Rules.check(d) == null && Rules.check("www." + d) == null) return new Result(false, "Bu adres zaten engelli değil.");
            reason = reason == null ? "" : reason.trim();
            if (reason.length() < 5) return new Result(false, "Arkadaşının karar verebilmesi için kısa bir sebep yaz.");
            if (rateLimited(c)) return new Result(false, "Bir saat içinde en fazla 5 istek gönderebilirsin.");
            String why = Rules.check(d);
            String code = newCode(c, "unlock", d + "|" + minutes, 30 * 60_000L);
            Net.send(c, "🔓 Erişim isteği (telefon)\n\n" + user(c) + " şu adresin " + dur(minutes) + " açılmasını istiyor:\n" + d +
                    "\n(Engel sebebi: " + why + ")\n\nSebep: " + reason +
                    "\n\nAdres bahis/kumarla ilgili DEĞİLSE ve uygun görüyorsan bu kodu ona ver:\n" + code +
                    "\n(30 dakika geçerli)\n\nBahisle ilgiliyse ya da emin değilsen kodu verme.");
            return new Result(true, "İstek " + Store.friendName(c) + " adlı arkadaşına gönderildi. Kodu sana iletirse \"Kodu gir\" bölümüne yaz.");
        }
    }

    public static Result requestMaintenance(Context c, String reason) {
        synchronized (lock) {
            reason = reason == null ? "" : reason.trim();
            if (reason.length() < 5) return new Result(false, "Arkadaşının karar verebilmesi için kısa bir sebep yaz.");
            if (rateLimited(c)) return new Result(false, "Bir saat içinde en fazla 5 istek gönderebilirsin.");
            String code = newCode(c, "maint", "", 30 * 60_000L);
            Net.send(c, "🛠 Bakım modu isteği (telefon)\n\n" + user(c) + ", telefondaki Temiz Sayfa ekran koruyucusunu 15 dakikalığına " +
                    "durdurmak istiyor (örneğin bir güncelleme ya da ayar için). Bu sürede DNS filtresi çalışmaya devam eder ama " +
                    "uygulama ayarlarına erişilebilir.\n\nSebep: " + reason +
                    "\n\nSadece sebebi sana mantıklı geliyorsa bu kodu ver:\n" + code + "\n(30 dakika geçerli)");
            return new Result(true, "İstek arkadaşına gönderildi. Kodu sana iletirse \"Kodu gir\" bölümüne yaz.");
        }
    }

    public static Result requestUninstall(Context c, String reason) {
        synchronized (lock) {
            if (Store.uninstallRequested(c) > 0) return new Result(true, "Zaten bekleyen bir kaldırma talebin var.");
            Store.setUninstall(c, System.currentTimeMillis(), false);
            String r = reason == null || reason.trim().isEmpty() ? "(yazılmadı)" : reason.trim();
            int h = Store.delayHours(c);
            Net.send(c, "⚠️ " + user(c) + ", telefonundaki Temiz Sayfa'ı kaldırmak için talepte bulundu.\nSebep: " + r +
                    "\n\n" + h + " saatlik bekleme süresi başladı. Süre dolunca kaldırma kodu sana gelecek. " +
                    "Bu arada onu arayıp nasıl olduğunu sormak iyi olabilir.");
            return new Result(true, "Talep oluşturuldu. " + h + " saat sonra kod arkadaşına gidecek. İstediğin zaman iptal edebilirsin.");
        }
    }

    public static Result cancelUninstall(Context c) {
        synchronized (lock) {
            if (Store.uninstallRequested(c) == 0) return new Result(true, "Bekleyen kaldırma talebi yok.");
            Store.setUninstall(c, 0, false);
            List<Store.Code> list = Store.codes(c);
            list.removeIf(k -> k.purpose.equals("uninstall"));
            Store.saveCodes(c, list);
            Net.send(c, "💪 " + user(c) + " telefondaki kaldırma talebini iptal etti. Temiz Sayfa çalışmaya devam ediyor.");
            return new Result(true, "Kaldırma talebi iptal edildi. Güzel karar 💪");
        }
    }

    public static Result submitCode(Context c, String raw) {
        String code = raw == null ? "" : raw.replaceAll("[^0-9]", "");
        if (code.length() != 6) return new Result(false, "Kod 6 haneli olmalı.");
        Store.Code match = null;
        synchronized (lock) {
            long now = System.currentTimeMillis();
            List<Long> fails = Store.times(c, "fails");
            fails.removeIf(t -> now - t > 15 * 60_000L);
            if (fails.size() >= 5) return new Result(false, "Çok fazla yanlış deneme. 15 dakika sonra tekrar dene.");
            List<Store.Code> list = Store.codes(c);
            list.removeIf(k -> k.expires < now);
            for (Store.Code k : list) {
                byte[] h = hash(Base64.decode(k.salt, Base64.NO_WRAP), code);
                if (MessageDigest.isEqual(h, Base64.decode(k.hash, Base64.NO_WRAP))) { match = k; break; }
            }
            if (match == null) {
                fails.add(now);
                Store.saveTimes(c, "fails", fails);
                Store.saveCodes(c, list);
                if (fails.size() >= 5) Net.alert(c, "bruteforce", "Arka arkaya 5 kez yanlış onay kodu girildi.");
                return new Result(false, "Kod yanlış ya da süresi dolmuş.");
            }
            list.remove(match);
            Store.saveCodes(c, list);
        }

        switch (match.purpose) {
            case "unlock": {
                String[] parts = match.data.split("\\|");
                String d = parts[0];
                int minutes = Integer.parseInt(parts[1]);
                List<Store.WhiteEntry> wl = Store.whitelist(c);
                wl.removeIf(w -> w.domain.equals(d));
                wl.add(new Store.WhiteEntry(d, minutes == 0 ? 0 : System.currentTimeMillis() + minutes * 60_000L));
                Store.saveWhitelist(c, wl);
                Net.send(c, "✅ " + user(c) + " verdiğin kodu girdi: " + d + " telefonda " + dur(minutes) + " açıldı.");
                return new Result(true, d + " " + dur(minutes) + " açıldı. Tarayıcıyı yenile.");
            }
            case "maint":
                Store.setSuspendUntil(c, System.currentTimeMillis() + 15 * 60_000L);
                Net.send(c, "✅ " + user(c) + " bakım kodunu girdi. Ekran koruyucu 15 dakika duraklatıldı.");
                return new Result(true, "Ekran koruyucu 15 dakika duraklatıldı. Süre dolunca kendiliğinden geri açılır.");
            case "uninstall":
                doUninstall(c);
                return new Result(true, "Kod doğru. Temiz Sayfa'ın korumaları kaldırıldı; açılan ekranda \"Kaldır\"a bas.");
        }
        return new Result(false, "Bilinmeyen kod türü.");
    }

    static void doUninstall(Context c) {
        Store.setUninstalled(c);
        Net.send(c, "ℹ️ Temiz Sayfa, " + user(c) + "'nin telefonundan kaldırılıyor.");
        Net.bg.execute(() -> Net.heartbeat(c, "uninstalled"));
        DnsVpn.stop(c);
        try {
            DevicePolicyManager dpm = (DevicePolicyManager) c.getSystemService(Context.DEVICE_POLICY_SERVICE);
            dpm.removeActiveAdmin(new ComponentName(c, AdminReceiver.class));
        } catch (Exception ignored) { }
        try {
            Intent i = new Intent(Intent.ACTION_DELETE, Uri.parse("package:" + c.getPackageName()));
            i.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
            c.startActivity(i);
        } catch (Exception ignored) { }
    }

    // ---------------- VPN ----------------

    /** Başka bir VPN (ör. FortiVPN) açıksa true. */
    public static boolean otherVpnActive(Context c) {
        if (DnsVpn.running) return false;
        ConnectivityManager cm = (ConnectivityManager) c.getSystemService(Context.CONNECTIVITY_SERVICE);
        for (Network n : cm.getAllNetworks()) {
            NetworkCapabilities caps = cm.getNetworkCapabilities(n);
            if (caps != null && caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN)) return true;
        }
        return false;
    }

    public static void ensureVpn(Context c) {
        if (!Store.configured(c) || Store.uninstalled(c)) return;
        if (DnsVpn.running || otherVpnActive(c)) { Store.setVpnDownSince(c, 0); return; }
        if (VpnService.prepare(c) == null) {
            DnsVpn.start(c);
            Store.setVpnDownSince(c, 0);
            return;
        }
        // VPN izni geri alınmış.
        long since = Store.vpnDownSince(c);
        if (since == 0) Store.setVpnDownSince(c, System.currentTimeMillis());
        else if (Store.active(c) && System.currentTimeMillis() - since > 15 * 60_000L)
            Net.alert(c, "vpnperm", "Telefondaki Temiz Sayfa DNS filtresinin VPN izni kaldırılmış; filtre 15 dakikadır kapalı. Ekran koruyucu çalışmaya devam ediyor.");
        notify(c, 2, "Temiz Sayfa filtresi kapalı", "Uygulamayı açıp VPN iznini yeniden ver.", null);
    }

    /** Özel DNS (Private DNS) bir sunucu adına ayarlanmışsa filtre atlanır. */
    public static String strictPrivateDns(Context c) {
        try {
            ConnectivityManager cm = (ConnectivityManager) c.getSystemService(Context.CONNECTIVITY_SERVICE);
            for (Network n : cm.getAllNetworks()) {
                LinkProperties lp = cm.getLinkProperties(n);
                if (lp != null && lp.getPrivateDnsServerName() != null) return lp.getPrivateDnsServerName();
            }
        } catch (Exception ignored) { }
        return null;
    }

    // ---------------- Açılış kontrolü (güvenli mod tespiti) ----------------

    /**
     * Ekran koruyucu her bağlandığında çağrılır. Android'in açılış sayacına bakar:
     * arada Temiz Sayfa'ın çalışmadığı bir açılış olduysa (ör. güvenli mod) ya da
     * ekran koruyucu bu açılışta uzun süre kapalı kaldıysa arkadaşa haber verir.
     */
    public static void checkStartup(Context c) {
        android.content.SharedPreferences p = Store.p(c);
        int boot = android.provider.Settings.Global.getInt(c.getContentResolver(), android.provider.Settings.Global.BOOT_COUNT, -1);
        long ver = 0;
        try { ver = c.getPackageManager().getPackageInfo(c.getPackageName(), 0).getLongVersionCode(); } catch (Exception ignored) { }
        int lastBoot = p.getInt("lastBoot", -1);
        long lastAlive = p.getLong("lastAlive", 0);
        long lastVer = p.getLong("lastVer", 0);
        long now = System.currentTimeMillis();

        if (Store.active(c) && !Store.uninstalled(c) && boot >= 0 && lastBoot >= 0) {
            if (boot > lastBoot + 1) {
                int missed = boot - lastBoot - 1;
                Net.alert(c, "safemode", "Telefon " + (missed == 1 ? "bir kez" : missed + " kez") +
                        " Temiz Sayfa çalışmadan açılmış. Bu genelde güvenli modda açıldığı anlamına gelir" +
                        (ver != lastVer && lastVer > 0 ? " ve bu sırada Temiz Sayfa güncellenmiş." : ".") +
                        " Merak edersen ona sor.");
            }
        }
        p.edit().putInt("lastBoot", boot).putLong("lastVer", ver).putLong("lastAlive", now).apply();
    }

    // ---------------- Periyodik iş (her dakika) ----------------

    static long lastHb, lastTick;

    public static void tick(Context c) {
        long now = System.currentTimeMillis();
        lastTick = now;
        if (Guard.instance != null) Store.p(c).edit().putLong("lastAlive", now).apply();
        if (!Store.configured(c) || Store.uninstalled(c)) return;

        // Süresi dolan beyaz liste kayıtları
        List<Store.WhiteEntry> wl = Store.whitelist(c);
        if (wl.removeIf(w -> w.until > 0 && w.until < now)) Store.saveWhitelist(c, wl);

        ensureVpn(c);

        String pdns = strictPrivateDns(c);
        if (pdns != null && Store.active(c))
            Net.alert(c, "privatedns", "Telefonda \"Özel DNS\" ayarı " + pdns + " olarak açılmış; bu, DNS filtresini atlatabilir. Ekran koruyucu çalışmaya devam ediyor.");

        uninstallTick(c);
        weeklyTick(c);

        if (now - lastHb > 5 * 60_000L) { lastHb = now; Net.bg.execute(() -> Net.heartbeat(c, "alive")); }

        if (now - Store.listUpdated(c) > 24 * 3_600_000L) {
            Store.setListUpdated(c, now - 23 * 3_600_000L); // başarısız olursa 1 saat sonra tekrar
            Net.bg.execute(() -> {
                try {
                    File txt = new File(c.getCacheDir(), "liste.txt");
                    byte[] data = Net.http("GET", LIST_URL, null, null, 90_000);
                    if (data.length < 10_000) return;
                    java.nio.file.Files.write(txt.toPath(), data);
                    Rules.buildHashFile(txt, new File(c.getFilesDir(), "liste.bin"));
                    txt.delete();
                    Store.setListUpdated(c, System.currentTimeMillis());
                } catch (Exception ignored) { }
            });
        }
    }

    /** Arkadaşa haftada bir "çalışıyor" mesajı (alarm sunucusu kurmayanlar için basit güvence). */
    static void weeklyTick(Context c) {
        if (!Store.active(c)) return;
        android.content.SharedPreferences p = Store.p(c);
        long now = System.currentTimeMillis();
        long installed = p.getLong("installedAt", 0);
        if (installed == 0) { p.edit().putLong("installedAt", now).apply(); return; }
        long last = p.getLong("lastWeekly", installed);
        if (now - last < 7L * 24 * 3_600_000L) return;
        p.edit().putLong("lastWeekly", now).apply();
        long days = (now - installed) / (24 * 3_600_000L);
        Net.send(c, "📅 Haftalık durum\n\n" + user(c) + "'nin telefonunda Temiz Sayfa " + days + " gündür çalışıyor ✅\n\n" +
                "Bu mesaj her hafta gelir. Bir hafta gelmezse program kapatılmış olabilir; ona bir sor. Desteğin için teşekkürler 🙏");
    }

    static void uninstallTick(Context c) {
        long req = Store.uninstallRequested(c);
        if (req == 0) return;
        synchronized (lock) {
            long now = System.currentTimeMillis();
            List<Store.Code> codes = Store.codes(c);
            boolean hasCode = false;
            for (Store.Code k : codes) if (k.purpose.equals("uninstall") && k.expires > now) hasCode = true;
            if (!Store.uninstallCodeSent(c) && now >= req + Store.delayHours(c) * 3_600_000L) {
                String code = newCode(c, "uninstall", "", 24 * 3_600_000L);
                Store.setUninstall(c, req, true);
                Net.send(c, "⏳ " + user(c) + " için bekleme süresi doldu.\n\nTelefondaki Temiz Sayfa'ı KALDIRMA kodu: " + code +
                        "\n(24 saat geçerli)\n\nBu kodu verirsen telefondaki bahis engeli kalkar. Vermemek de tamamen senin hakkın.");
            } else if (Store.uninstallCodeSent(c) && !hasCode) {
                Store.setUninstall(c, 0, false);
                Net.send(c, "ℹ️ " + user(c) + "'nin telefon kaldırma kodu kullanılmadan süresi doldu. Temiz Sayfa çalışmaya devam ediyor.");
            }
        }
    }

    // ---------------- Bildirimler ----------------

    static final Map<String, Long> notified = new HashMap<>();
    static long lastNotify;

    /** DNS filtresi bir adresi engellediğinde: bilinçli olarak bildirim GÖSTERİLMEZ (tetikleyici olmasın diye). */
    public static void onDnsBlocked(Context c, String domain) { }

    static final String CH_STATUS = "durum", CH_ALERT = "uyari";

    static void channels(Context c) {
        NotificationManager nm = c.getSystemService(NotificationManager.class);
        try { nm.deleteNotificationChannel("temizsayfa"); } catch (Exception ignored) { }
        if (nm.getNotificationChannel(CH_STATUS) == null) {
            NotificationChannel ch = new NotificationChannel(CH_STATUS, "Durum", NotificationManager.IMPORTANCE_MIN);
            ch.setShowBadge(false);
            nm.createNotificationChannel(ch);
        }
        if (nm.getNotificationChannel(CH_ALERT) == null)
            nm.createNotificationChannel(new NotificationChannel(CH_ALERT, "Uyarılar", NotificationManager.IMPORTANCE_DEFAULT));
    }

    /** Sürekli duran sessiz bildirim: sadece "Temiz Sayfa". */
    public static Notification statusNotification(Context c) {
        channels(c);
        Intent open = new Intent(c, MainActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        return new Notification.Builder(c, CH_STATUS)
                .setSmallIcon(R.drawable.ic_stat).setColor(0xFF1D4ED8)
                .setContentTitle("Temiz Sayfa").setOngoing(true).setShowWhen(false)
                .setContentIntent(PendingIntent.getActivity(c, 1, open, PendingIntent.FLAG_IMMUTABLE))
                .build();
    }

    public static Notification buildNotification(Context c, String title, String text, Intent tap) {
        channels(c);
        Notification.Builder b = new Notification.Builder(c, CH_ALERT)
                .setSmallIcon(R.drawable.ic_stat).setColor(0xFF1D4ED8)
                .setContentTitle(title).setContentText(text)
                .setStyle(new Notification.BigTextStyle().bigText(text));
        Intent open = tap != null ? tap : new Intent(c, MainActivity.class);
        open.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        b.setContentIntent(PendingIntent.getActivity(c, (int) (System.nanoTime() & 0xffff), open,
                PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT));
        b.setAutoCancel(true);
        return b.build();
    }

    public static void notify(Context c, int id, String title, String text, Intent tap) {
        try { c.getSystemService(NotificationManager.class).notify(id, buildNotification(c, title, text, tap)); }
        catch (Exception ignored) { }
    }
}
