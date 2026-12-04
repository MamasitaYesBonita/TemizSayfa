package org.temizsayfa.app;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.app.admin.DevicePolicyManager;
import android.content.ComponentName;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.net.Uri;
import android.net.VpnService;
import android.os.Build;
import android.os.Bundle;
import android.os.PowerManager;
import android.provider.Settings;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.RadioButton;
import android.widget.RadioGroup;
import android.widget.TextView;
import android.widget.Toast;

import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.List;
import java.util.Locale;

public class MainActivity extends Activity {
    Ui ui;
    String pendingAction, pendingDomain;

    // Kurulum sırasında toplanan bilgiler
    String botUser = "";
    boolean testOk;

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        ui = new Ui(this);
        Core.init(this);
        takeAction(getIntent());
    }

    @Override
    protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        takeAction(intent);
    }

    void takeAction(Intent i) {
        pendingAction = i.getStringExtra("action");
        pendingDomain = i.getStringExtra("domain");
    }

    @Override
    protected void onResume() {
        super.onResume();
        render();
        if (pendingAction != null && Store.active(this)) {
            String a = pendingAction;
            pendingAction = null;
            if (a.equals("unlock")) unlockDialog(pendingDomain);
            else if (a.equals("maint")) maintDialog();
        }
    }

    void render() {
        ui.clear();
        if (Store.uninstalled(this)) renderUninstalled();
        else if (!Store.configured(this)) renderSetup();
        else if (!Store.active(this)) renderPermissions();
        else renderStatus();
    }

    void bg(Runnable r) { Net.bg.execute(r); }

    void toast(String s) { runOnUiThread(() -> Toast.makeText(this, s, Toast.LENGTH_LONG).show()); }

    void info(String s) {
        runOnUiThread(() -> new AlertDialog.Builder(this).setMessage(s).setPositiveButton("Tamam", null).show());
    }

    // ---------------- 1) Kurulum ----------------

    String pairCode;
    Net.Chat paired;
    final android.os.Handler pairHandler = new android.os.Handler(android.os.Looper.getMainLooper());

    void renderSetup() {
        ui.logo();
        ui.title("Temiz Sayfa kurulumu");
        ui.text("Temiz Sayfa, bahis ve kumar sitelerini engeller. Kilidin anahtarı güvendiğin bir arkadaşında olur: " +
                "yanlış engel, kaldırma ve bakım istekleri için onay kodu ona Telegram'dan gider.");

        ui.heading("1. Adın");
        EditText name = ui.edit("Arkadaşına giden mesajlarda görünecek isim", false);

        ui.heading("2. Telegram botu");
        ui.text("Telegram'da @BotFather'ı aç > /newbot yaz > bota bir isim ve sonu \"bot\" ile biten bir kullanıcı adı ver. " +
                "BotFather'ın verdiği tokenı kopyalayıp aşağıya yapıştır. (Bilgisayarda Temiz Sayfa kullanıyorsan aynı botun tokenını gir.)");
        ui.button("BotFather'ı aç", v -> {
            try { startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse("https://t.me/BotFather"))); } catch (Exception ignored) { }
        });
        EditText token = ui.edit("123456789:AA...", false);
        TextView botInfo = ui.text("");
        ui.button("Tokenı doğrula", v -> {
            String t = Core.cleanToken(token.getText().toString());
            bg(() -> {
                String u = Net.getMe(t);
                runOnUiThread(() -> {
                    botUser = u == null ? "" : u;
                    botInfo.setText(u == null ? "❌ Token doğrulanamadı." : "✅ Bot: @" + u);
                });
            });
        });

        ui.heading("3. Güvendiğin arkadaşın");
        ui.text("Davet linkini arkadaşına gönder. Linke tıklayıp Telegram'da BAŞLAT'a basması yeterli; eşleşme kendiliğinden tamamlanır.");
        TextView pairInfo = ui.text(paired == null ? "" : "✅ " + paired.title + " bağlandı.");
        ui.button("Davet linki oluştur ve paylaş", v -> {
            if (botUser.isEmpty()) { info("Önce tokenı doğrula."); return; }
            if (pairCode == null) pairCode = Net.newCode(10);
            String link = "https://t.me/" + botUser + "?start=" + pairCode;
            Intent share = new Intent(Intent.ACTION_SEND).setType("text/plain")
                    .putExtra(Intent.EXTRA_TEXT, "Temiz Sayfa'da güvendiğim kişi olur musun? Bu linke tıklayıp Telegram'da BAŞLAT'a basman yeterli: " + link);
            startActivity(Intent.createChooser(share, "Davet linkini gönder"));
            pairInfo.setText("⏳ Arkadaşının linke tıklayıp BAŞLAT'a basması bekleniyor...");
            String tok = Core.cleanToken(token.getText().toString());
            String uname = name.getText().toString().trim();
            pairHandler.removeCallbacksAndMessages(null);
            Runnable poll = new Runnable() {
                @Override public void run() {
                    if (paired != null || isFinishing()) return;
                    bg(() -> {
                        Net.Chat c = Net.findPairing(tok, pairCode);
                        if (c == null) { pairHandler.postDelayed(this, 3000); return; }
                        boolean ok = Net.sendTo(tok, c.id, "👋 Merhaba! " + uname + " seni Temiz Sayfa'da güvendiği kişi olarak eklemek üzere. " +
                                "Kurulum bitince sana ne işe yaradığını anlatan bir mesaj gelecek.");
                        runOnUiThread(() -> {
                            if (ok) { paired = c; testOk = true; pairInfo.setText("✅ " + c.title + " bağlandı."); }
                            else pairHandler.postDelayed(this, 3000);
                        });
                    });
                }
            };
            pairHandler.postDelayed(poll, 3000);
        });

        ui.heading("4. Alarm sunucusu (isteğe bağlı)");
        ui.text("Kurduysan adresini yapıştır (rehberdeki \"Alarm sunucusu\" bölümü). Kurmadıysan boş bırak.");
        EditText url = ui.edit("https://....workers.dev", false);

        ui.heading("5. Kaldırma bekleme süresi");
        RadioGroup rg = new RadioGroup(this);
        int[] hours = {24, 48, 72};
        for (int i = 0; i < hours.length; i++) {
            RadioButton rb = new RadioButton(this);
            rb.setText(hours[i] + " saat");
            rb.setId(1000 + i);
            rg.addView(rb);
        }
        rg.check(1000);
        ui.box.addView(rg);

        ui.text("");
        ui.button("Kaydet ve devam et", v -> {
            String n = name.getText().toString().trim();
            String t = Core.cleanToken(token.getText().toString());
            String u = url.getText().toString().trim();
            int delay = hours[Math.max(0, rg.getCheckedRadioButtonId() - 1000)];
            if (n.length() < 2) { info("Adını yaz."); return; }
            if (botUser.isEmpty()) { info("Önce tokenı doğrula."); return; }
            if (paired == null || !testOk) { info("Arkadaşının davet linkine tıklayıp BAŞLAT'a basmasını bekle."); return; }
            final Net.Chat f = paired;
            bg(() -> {
                String secret = u.isEmpty() ? "" : Net.newCode(32);
                if (!u.isEmpty() && !Net.heartbeat(u, secret, "test", t, f.id, n)) {
                    info("Alarm sunucusuna bağlanılamadı ya da sunucu başka bir kuruluma ait. Adresi kontrol et ya da boş bırak.");
                    return;
                }
                Store.saveConfig(this, n, t, f.id, f.title, u, secret, delay);
                pairHandler.removeCallbacksAndMessages(null);
                runOnUiThread(this::render);
            });
        });
    }

    static long parseLong(String s) { try { return Long.parseLong(s.trim()); } catch (Exception e) { return 0; } }

    // ---------------- 2) İzinler ----------------

    boolean adminOk() {
        DevicePolicyManager dpm = getSystemService(DevicePolicyManager.class);
        return dpm.isAdminActive(new ComponentName(this, AdminReceiver.class));
    }

    boolean vpnOk() { return VpnService.prepare(this) == null; }

    boolean guardOk() {
        String s = Settings.Secure.getString(getContentResolver(), Settings.Secure.ENABLED_ACCESSIBILITY_SERVICES);
        return s != null && s.contains(getPackageName() + "/");
    }

    boolean batteryOk() { return getSystemService(PowerManager.class).isIgnoringBatteryOptimizations(getPackageName()); }

    boolean notifOk() {
        return Build.VERSION.SDK_INT < 33 || checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED;
    }

    boolean autostartOk() { return Store.p(this).getBoolean("autostartDone", false); }

    String mark(boolean ok) { return ok ? "✅ " : "⬜ "; }

    void renderPermissions() {
        ui.title("İzinler");
        ui.text("Temiz Sayfa'ın çalışması için aşağıdaki izinleri sırayla ver. Bu aşamada FortiVPN bağlıysa bağlantıyı kes.");

        ui.heading(mark(notifOk()) + "1. Bildirimler");
        ui.button("Bildirim izni ver", v -> {
            if (Build.VERSION.SDK_INT >= 33) requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS}, 1);
        });

        ui.heading(mark(adminOk()) + "2. Cihaz yöneticisi");
        ui.text("Temiz Sayfa'ın onaysız kaldırılmasını önler. Açılan ekranda \"Etkinleştir\"e bas.");
        ui.button("Cihaz yöneticisini etkinleştir", v -> {
            Intent i = new Intent(DevicePolicyManager.ACTION_ADD_DEVICE_ADMIN)
                    .putExtra(DevicePolicyManager.EXTRA_DEVICE_ADMIN, new ComponentName(this, AdminReceiver.class))
                    .putExtra(DevicePolicyManager.EXTRA_ADD_EXPLANATION, "Temiz Sayfa'ın arkadaşının onayı olmadan kaldırılmasını önler.");
            startActivity(i);
        });

        ui.heading(mark(vpnOk()) + "3. DNS filtresi (VPN izni)");
        ui.text("Bu gerçek bir VPN değil; sadece DNS isteklerini süzer. FortiVPN'e bağlandığında kenara çekilir, bağlantıyı kesince kendiliğinden geri açılır.");
        ui.button("VPN iznini ver", v -> {
            Intent i = VpnService.prepare(this);
            if (i != null) startActivityForResult(i, 2);
            else { DnsVpn.start(this); render(); }
        });

        ui.heading(mark(guardOk()) + "4. Ekran koruyucu (erişilebilirlik)");
        ui.text("Önce \"Uygulama bilgisi\"ne bas. Sağ üstteki ⋮ menüsünden \"Kısıtlanmış ayarlara izin ver\"i seç (bu seçenek yoksa atla). " +
                "Sonra \"Erişilebilirlik ayarları\"na bas, \"Yüklü uygulamalar\" (ya da \"İndirilen uygulamalar\") içinde " +
                "\"Temiz Sayfa ekran koruyucu\"yu bul ve aç.");
        ui.button("Uygulama bilgisi", v -> startActivity(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:" + getPackageName()))));
        ui.button("Erişilebilirlik ayarları", v -> startActivity(new Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS)));

        ui.heading(mark(batteryOk() || Store.p(this).getBoolean("batteryDone", false)) + "5. Pil kısıtlaması olmasın (önerilir)");
        ui.text("Xiaomi'de asıl önemli olan: Ayarlar > Uygulamalar > Uygulamaları yönet > Temiz Sayfa > Pil tasarrufu > \"Kısıtlama yok\". " +
                "Bunu yaptıysan aşağıdaki \"Yaptım\" butonuna bas.");
        ui.button("Yaptım (Kısıtlama yok seçili)", v -> { Store.p(this).edit().putBoolean("batteryDone", true).apply(); render(); });
        ui.button("Android pil optimizasyonunu da kapat", v -> {
            try {
                startActivity(new Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, Uri.parse("package:" + getPackageName())));
            } catch (Exception e) { startActivity(new Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS)); }
        });

        ui.heading(mark(autostartOk()) + "6. Otomatik başlatma (Xiaomi)");
        ui.text("Açılan listede Temiz Sayfa'ı aç. Ayrıca Ayarlar > Uygulamalar > Temiz Sayfa > Pil tasarrufu > \"Kısıtlama yok\" seç.");
        ui.button("Otomatik başlatma ayarı", v -> {
            Store.p(this).edit().putBoolean("autostartDone", true).apply();
            try {
                startActivity(new Intent().setComponent(new ComponentName("com.miui.securitycenter",
                        "com.miui.permcenter.autostart.AutoStartManagementActivity")));
            } catch (Exception e) {
                startActivity(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:" + getPackageName())));
            }
        });

        ui.text("");
        boolean all = adminOk() && vpnOk() && guardOk();
        if (!all) ui.text("Korumayı başlatmak için 2, 3 ve 4 numaralı adımlar tamamlanmalı.");
        ui.button("🛡 Korumayı başlat", v -> {
            if (!(adminOk() && vpnOk() && guardOk())) { info("Önce 2, 3 ve 4 numaralı adımları tamamla."); return; }
            Store.setActive(this, true);
            DnsVpn.start(this);
            String u = Store.userName(this);
            Net.send(this, "🛡 " + u + " telefonuna (" + Build.MODEL + ") da Temiz Sayfa'ı kurdu.\n\n" +
                    "Telefonda da bahis siteleri ve uygulamaları engelleniyor. Yanlış engel, bakım ve kaldırma istekleri için kodlar yine sana gelecek. " +
                    "Kodu vermek tamamen senin kararın. Teşekkürler 🙏");
            bg(() -> Net.heartbeat(this, "start"));
            render();
        });
    }

    @Override
    protected void onActivityResult(int req, int res, Intent data) {
        super.onActivityResult(req, res, data);
        if (req == 2 && res == RESULT_OK) DnsVpn.start(this);
    }

    // ---------------- 3) Durum ----------------

    static String fmt(long t) { return new SimpleDateFormat("dd.MM.yyyy HH:mm", new Locale("tr")).format(new Date(t)); }

    void renderStatus() {
        ui.logo();
        ui.title("Temiz Sayfa");
        boolean other = Core.otherVpnActive(this);
        String dns = DnsVpn.running ? "çalışıyor ✅" : other ? "FortiVPN açık, ekran koruyucu devrede" : "KAPALI ⚠";
        ui.text("DNS filtresi: " + dns);
        ui.text("Ekran koruyucu: " + (guardOk() ? "açık ✅" : "KAPALI ⚠"));
        ui.text("Cihaz yöneticisi: " + (adminOk() ? "açık ✅" : "KAPALI ⚠"));
        ui.text("Güvendiğin kişi: " + Store.friendName(this));
        if (Net.lastErrorAt > Net.lastOk) ui.text("⚠ Telegram hatası (" + fmt(Net.lastErrorAt) + "): " + Net.lastError);
        else if (Net.lastOk > 0) ui.text("Telegram: son mesaj " + fmt(Net.lastOk) + "'de gönderildi ✅");
        ui.text("Bekleyen mesaj: " + Net.queue.size());
        if (Net.lastErrorAt > Net.lastOk && (Net.lastError.startsWith("HTTP 401") || Net.lastError.startsWith("HTTP 404")
                || Net.lastError.contains("chat not found"))) {
            ui.heading("Bağlantıyı onar");
            ui.text("Telegram bağlantısı bozuk. Aşağıya botun GÜNCEL tokenını ve arkadaşının CHAT_ID numarasını gir. " +
                    "Arkadaşına mesaj gitmiyorsa ona yeni bir davet linki gönder; bağlanınca numarası kendiliğinden dolar.");
            android.widget.EditText nt = ui.edit("Bot tokenı (değişmediyse boş bırak)", false);
            android.widget.EditText nc = ui.edit("Arkadaşının CHAT_ID numarası", true);
            android.widget.EditText nn = ui.edit("Arkadaşının adı", false);
            ui.button("Arkadaşa davet linki gönder", v -> {
                String t = Core.cleanToken(nt.getText().toString());
                String tok = t.isEmpty() ? Store.botToken(this) : t;
                bg(() -> {
                    String bot = Net.getMe(tok);
                    runOnUiThread(() -> {
                        if (bot == null) { info("Bot tokenı geçersiz. Önce yukarıya botun güncel tokenını yapıştır."); return; }
                        String code = Net.newCode(10);
                        String link = "https://t.me/" + bot + "?start=" + code;
                        startActivity(Intent.createChooser(new Intent(Intent.ACTION_SEND).setType("text/plain")
                                .putExtra(Intent.EXTRA_TEXT, "Temiz Sayfa bağlantısını yeniliyorum, bu linke tıklayıp BAŞLAT'a basar mısın? " + link),
                                "Davet linkini gönder"));
                        pairHandler.removeCallbacksAndMessages(null);
                        Runnable poll = new Runnable() {
                            @Override public void run() {
                                if (isFinishing()) return;
                                bg(() -> {
                                    Net.Chat c = Net.findPairing(tok, code);
                                    runOnUiThread(() -> {
                                        if (c == null) { pairHandler.postDelayed(this, 3000); return; }
                                        nc.setText(String.valueOf(c.id));
                                        nn.setText(c.title);
                                        toast(c.title + " bağlandı. Şimdi \"Bağlantıyı onar\"a bas.");
                                    });
                                });
                            }
                        };
                        pairHandler.postDelayed(poll, 3000);
                    });
                });
            });
            ui.button("Bağlantıyı onar", v -> {
                String t = nt.getText().toString(), ch = nc.getText().toString(), nm = nn.getText().toString();
                bg(() -> { info(Core.repairLink(this, t, ch, nm).msg); runOnUiThread(this::render); });
            });
        }
        long sus = Store.suspendUntil(this);
        if (sus > System.currentTimeMillis()) ui.text("Bakım modu: " + fmt(sus) + "'e kadar açık");
        if (Rules.remote.length > 0) ui.text("Site listesi: " + String.format(new Locale("tr"), "%,d", Rules.remote.length) + " adres");
        String pdns = Core.strictPrivateDns(this);
        if (pdns != null) ui.text("⚠ Özel DNS açık (" + pdns + "). Ayarlar > Bağlantı ve paylaşım > Özel DNS > Kapalı yap.");

        if (!guardOk() || !adminOk() || (!DnsVpn.running && !other)) {
            ui.heading("Eksik koruma var");
            if (!vpnOk() || (!DnsVpn.running && !other)) ui.button("DNS filtresini aç", v -> {
                Intent i = VpnService.prepare(this);
                if (i != null) startActivityForResult(i, 2); else DnsVpn.start(this);
            });
            if (!guardOk()) ui.button("Ekran koruyucuyu aç (Erişilebilirlik)", v -> startActivity(new Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS)));
            if (!adminOk()) ui.button("Cihaz yöneticisini aç", v -> startActivity(new Intent(DevicePolicyManager.ACTION_ADD_DEVICE_ADMIN)
                    .putExtra(DevicePolicyManager.EXTRA_DEVICE_ADMIN, new ComponentName(this, AdminReceiver.class))));
        }

        List<Store.WhiteEntry> wl = Store.whitelist(this);
        if (!wl.isEmpty()) {
            ui.heading("Onayla açılmış adresler");
            StringBuilder sb = new StringBuilder();
            for (Store.WhiteEntry w : wl) sb.append("• ").append(w.domain).append(w.until == 0 ? " (kalıcı)" : " (" + fmt(w.until) + "'e kadar)").append('\n');
            ui.text(sb.toString().trim());
        }

        ui.heading("Reklam engelleme");
        ui.text(Store.adblock(this)
                ? "AÇIK ✅ Sorgular AdGuard DNS üzerinden gidiyor; reklamlar da engelleniyor. (Telefondaki \"Özel DNS\" ayarı kapalı kalmalı.)"
                : "Kapalı. Açarsan bahis filtresi aynen çalışmaya devam eder, ek olarak AdGuard DNS ile reklamlar da engellenir.");
        ui.button(Store.adblock(this) ? "Reklam engellemeyi kapat" : "Reklam engellemeyi aç", v -> {
            Store.setAdblock(this, !Store.adblock(this));
            DnsVpn.restart(this);
            toast(Store.adblock(this) ? "Reklam engelleme açıldı" : "Reklam engelleme kapatıldı");
            render();
        });

        ui.heading("İşlemler");
        ui.button("Bir siteye erişim iste", v -> unlockDialog(""));
        ui.button("Arkadaşımın verdiği kodu gir", v -> codeDialog());
        ui.button("Bakım modu iste (15 dk)", v -> maintDialog());

        long req = Store.uninstallRequested(this);
        if (req == 0) ui.button("Kaldırma talebi", v -> uninstallDialog());
        else {
            ui.text(Store.uninstallCodeSent(this)
                    ? "Kaldırma kodu arkadaşına gönderildi. Kodu verirse \"Kodu gir\"e yaz."
                    : "Kaldırma talebi var. Kod " + fmt(req + Store.delayHours(this) * 3_600_000L) + " tarihinde arkadaşına gidecek.");
            ui.button("Kaldırma talebini iptal et", v -> bg(() -> { info(Core.cancelUninstall(this).msg); runOnUiThread(this::render); }));
        }
        ui.button("Telegram'ı test et", v -> bg(() -> {
            int r = Net.sendResult(Store.botToken(this), Store.friendId(this),
                    "🔧 Temiz Sayfa bağlantı testi (" + Store.userName(this) + " - telefon). Bu mesajı aldıysan her şey yolunda.");
            info(r == 0 ? "Test mesajı arkadaşına gönderildi ✅" : "Gönderilemedi:\n" + Net.lastError);
            runOnUiThread(this::render);
        }));
        ui.button("Yenile", v -> render());
    }

    void renderUninstalled() {
        ui.title("Temiz Sayfa kaldırıldı");
        ui.text("Korumalar kapatıldı. Uygulamayı silmek için aşağıdaki butona bas.");
        ui.button("Uygulamayı kaldır", v -> startActivity(new Intent(Intent.ACTION_DELETE, Uri.parse("package:" + getPackageName()))));
    }

    // ---------------- Diyaloglar ----------------

    LinearLayout dialogBox() {
        LinearLayout l = new LinearLayout(this);
        l.setOrientation(LinearLayout.VERTICAL);
        int p = ui.dp(20);
        l.setPadding(p, ui.dp(8), p, 0);
        return l;
    }

    EditText dialogEdit(LinearLayout l, String hint, String value, boolean multi) {
        EditText e = new EditText(this);
        e.setHint(hint);
        if (value != null) e.setText(value);
        if (!multi) e.setSingleLine(true); else e.setMinLines(2);
        l.addView(e);
        return e;
    }

    void unlockDialog(String domain) {
        LinearLayout l = dialogBox();
        EditText d = dialogEdit(l, "Engellenen adres (ornek.com)", domain, false);
        EditText r = dialogEdit(l, "Neden lazım? (arkadaşın görecek)", null, true);
        RadioGroup rg = new RadioGroup(this);
        String[] labels = {"1 saat", "1 gün", "Kalıcı"};
        int[] mins = {60, 1440, 0};
        for (int i = 0; i < 3; i++) { RadioButton b = new RadioButton(this); b.setText(labels[i]); b.setId(2000 + i); rg.addView(b); }
        rg.check(2000);
        l.addView(rg);
        new AlertDialog.Builder(this).setTitle("Erişim isteği").setView(l)
                .setPositiveButton("Arkadaşıma gönder", (x, y) -> {
                    int m = mins[Math.max(0, rg.getCheckedRadioButtonId() - 2000)];
                    String dd = d.getText().toString(), rr = r.getText().toString();
                    bg(() -> {
                        Core.Result res = Core.requestUnlock(this, dd, rr, m);
                        info(res.msg);
                        if (res.ok) runOnUiThread(this::codeDialog);
                    });
                })
                .setNegativeButton("Vazgeç", null).show();
    }

    void codeDialog() {
        LinearLayout l = dialogBox();
        EditText c = dialogEdit(l, "6 haneli kod", null, false);
        c.setInputType(android.text.InputType.TYPE_CLASS_NUMBER);
        new AlertDialog.Builder(this).setTitle("Arkadaşının verdiği kod").setView(l)
                .setPositiveButton("Onayla", (x, y) -> {
                    String code = c.getText().toString();
                    bg(() -> { Core.Result res = Core.submitCode(this, code); info(res.msg); runOnUiThread(this::render); });
                })
                .setNegativeButton("Vazgeç", null).show();
    }

    void maintDialog() {
        LinearLayout l = dialogBox();
        TextView t = new TextView(this);
        t.setText("Bakım modu, ekran koruyucuyu 15 dakika duraklatır (örneğin güncelleme ya da bir ayar için). DNS filtresi çalışmaya devam eder.");
        l.addView(t);
        EditText r = dialogEdit(l, "Ne için lazım? (arkadaşın görecek)", null, true);
        new AlertDialog.Builder(this).setTitle("Bakım modu").setView(l)
                .setPositiveButton("Arkadaşıma gönder", (x, y) -> {
                    String rr = r.getText().toString();
                    bg(() -> {
                        Core.Result res = Core.requestMaintenance(this, rr);
                        info(res.msg);
                        if (res.ok) runOnUiThread(this::codeDialog);
                    });
                })
                .setNegativeButton("Vazgeç", null).show();
    }

    void uninstallDialog() {
        LinearLayout l = dialogBox();
        TextView t = new TextView(this);
        t.setText("Talepten sonra " + Store.delayHours(this) + " saat beklenir, sonra kod arkadaşına gider.\n\n" +
                "Bir dakika dur: Bunu bir dürtüyle mi yapıyorsun? Dürtüler genelde 20-30 dakikada geçer. Yeşilay 115 ücretsiz ve gizli.");
        l.addView(t);
        EditText r = dialogEdit(l, "Neden kaldırmak istiyorsun?", null, true);
        new AlertDialog.Builder(this).setTitle("Kaldırma talebi").setView(l)
                .setPositiveButton("Talep oluştur", (x, y) -> {
                    String rr = r.getText().toString();
                    bg(() -> { info(Core.requestUninstall(this, rr).msg); runOnUiThread(this::render); });
                })
                .setNegativeButton("Vazgeç", null).show();
    }
}
