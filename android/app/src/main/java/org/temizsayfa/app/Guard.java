package org.temizsayfa.app;

import android.accessibilityservice.AccessibilityService;
import android.content.Intent;
import android.content.pm.ApplicationInfo;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.net.ConnectivityManager;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.NetworkRequest;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.view.accessibility.AccessibilityEvent;
import android.view.accessibility.AccessibilityNodeInfo;

import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;

/**
 * Ekran koruyucu. FortiVPN açıkken de çalışır:
 * tarayıcı adres çubuklarını kontrol eder, bahis ve (FortiClient dışındaki) VPN uygulamalarını engeller,
 * Temiz Sayfa'ı kapatmaya yarayan ayar ekranlarını kilitler.
 */
public class Guard extends AccessibilityService {
    static volatile Guard instance;
    static final Locale TR = new Locale("tr");

    static final Map<String, String> URL_IDS = new HashMap<>();
    static {
        URL_IDS.put("com.android.chrome", "com.android.chrome:id/url_bar");
        URL_IDS.put("com.chrome.beta", "com.chrome.beta:id/url_bar");
        URL_IDS.put("com.brave.browser", "com.brave.browser:id/url_bar");
        URL_IDS.put("com.microsoft.emmx", "com.microsoft.emmx:id/url_bar");
        URL_IDS.put("com.opera.browser", "com.opera.browser:id/url_field");
        URL_IDS.put("com.opera.mini.native", "com.opera.mini.native:id/url_field");
        URL_IDS.put("org.mozilla.firefox", "org.mozilla.firefox:id/mozac_browser_toolbar_url_view");
        URL_IDS.put("com.sec.android.app.sbrowser", "com.sec.android.app.sbrowser:id/location_bar_edit_text");
        URL_IDS.put("com.yandex.browser", "com.yandex.browser:id/bro_omnibar_address_title_text");
        URL_IDS.put("com.duckduckgo.mobile.android", "com.duckduckgo.mobile.android:id/omnibarTextInput");
        URL_IDS.put("com.mi.globalbrowser", "com.mi.globalbrowser:id/url");
        URL_IDS.put("com.android.browser", "com.android.browser:id/url");
        URL_IDS.put("com.vivaldi.browser", "com.vivaldi.browser:id/url_bar");
        URL_IDS.put("com.kiwibrowser.browser", "com.kiwibrowser.browser:id/url_bar");
    }

    static final String[] GUARDED = {
        "com.android.settings", "com.miui.securitycenter", "com.miui.securitycore", "com.miui.securityadd",
        "com.android.permissioncontroller", "com.google.android.permissioncontroller", "com.android.vpndialogs",
        "com.miui.powerkeeper", "com.xiaomi.misettings",
    };

    static final String[] DANGER = {
        "kaldır", "durdur", "zorla", "temizle", "devre dışı", "bağlantıyı kes", "unut", "kapat", "kullan",
        "kısayol", "izinleri", "uninstall", "force stop", "clear", "deactivate", "disable", "disconnect",
        "forget", "turn off", "shortcut", "use temiz sayfa", "remove",
    };

    final Handler h = new Handler(Looper.getMainLooper());
    final Map<String, Boolean> vpnCache = new HashMap<>();
    final Map<String, Boolean> gambleCache = new HashMap<>();
    final Map<String, Long> lastCheck = new HashMap<>();
    final Set<String> launcherPkgs = new HashSet<>();
    long lastBlock;
    String lastBlockedHost = "";
    ConnectivityManager.NetworkCallback netCb;

    final Runnable ticker = new Runnable() {
        @Override public void run() {
            Net.bg.execute(() -> Core.tick(Guard.this));
            h.postDelayed(this, 60_000);
        }
    };

    @Override
    protected void onServiceConnected() {
        instance = this;
        Core.init(this);
        Intent home = new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_HOME);
        for (ResolveInfo ri : getPackageManager().queryIntentActivities(home, 0)) launcherPkgs.add(ri.activityInfo.packageName);

        ConnectivityManager cm = getSystemService(ConnectivityManager.class);
        netCb = new ConnectivityManager.NetworkCallback() {
            @Override public void onAvailable(Network n) { later(); }
            @Override public void onLost(Network n) { later(); }
            void later() { h.postDelayed(() -> Net.bg.execute(() -> Core.ensureVpn(Guard.this)), 3000); }
        };
        try {
            cm.registerNetworkCallback(new NetworkRequest.Builder()
                    .removeCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN).build(), netCb);
        } catch (Exception ignored) { }
        Net.bg.execute(() -> Core.checkStartup(this));
        h.postDelayed(ticker, 2000);
        Net.bg.execute(() -> Net.heartbeat(this, "start"));
    }

    @Override
    public void onAccessibilityEvent(AccessibilityEvent e) {
        if (e.getPackageName() == null || Core.guardSuspended(this)) return;
        String pkg = e.getPackageName().toString();
        if (pkg.equals(getPackageName()) || pkg.equals("com.android.systemui") || launcherPkgs.contains(pkg)) return;

        if (e.getEventType() == AccessibilityEvent.TYPE_WINDOW_STATE_CHANGED) {
            if (isVpnApp(pkg) && !pkg.startsWith("com.fortinet.")) { blockApp(pkg, "vpn"); return; }
            if (isGamblingApp(pkg)) { blockApp(pkg, "app"); return; }
        }

        if (isGuarded(pkg)) {
            if (throttle(pkg, 250)) checkSettings(pkg);
            return;
        }
        if (URL_IDS.containsKey(pkg) || pkg.contains("browser")) {
            if (throttle(pkg, 400)) checkBrowser(pkg);
        }
    }

    boolean throttle(String key, long ms) {
        long now = SystemClock.uptimeMillis();
        Long t = lastCheck.get(key);
        if (t != null && now - t < ms) return false;
        lastCheck.put(key, now);
        return true;
    }

    static boolean isGuarded(String pkg) {
        if (pkg.contains("packageinstaller")) return true;
        for (String g : GUARDED) if (g.equals(pkg)) return true;
        return false;
    }

    // ---------------- Ayar ekranları ----------------

    void checkSettings(String pkg) {
        AccessibilityNodeInfo root = getRootInActiveWindow();
        if (root == null) return;
        StringBuilder sb = new StringBuilder();
        collect(root, sb, new int[]{0});
        String text = sb.toString().toLowerCase(TR);
        if (!text.contains("temiz sayfa")) return;
        boolean danger = pkg.contains("packageinstaller") || pkg.equals("com.android.vpndialogs");
        if (!danger) for (String d : DANGER) if (text.contains(d)) { danger = true; break; }
        if (!danger) return;
        performGlobalAction(GLOBAL_ACTION_BACK);
        performGlobalAction(GLOBAL_ACTION_HOME);
        showBlock("settings", "Ayarlar", "");
    }

    static void collect(AccessibilityNodeInfo n, StringBuilder sb, int[] count) {
        if (n == null || count[0]++ > 600) return;
        if (n.getText() != null) sb.append(n.getText()).append('\n');
        if (n.getContentDescription() != null) sb.append(n.getContentDescription()).append('\n');
        for (int i = 0; i < n.getChildCount(); i++) collect(n.getChild(i), sb, count);
    }

    // ---------------- Tarayıcılar ----------------

    void checkBrowser(String pkg) {
        AccessibilityNodeInfo root = getRootInActiveWindow();
        if (root == null) return;
        String host = null;
        String id = URL_IDS.get(pkg);
        if (id != null) {
            List<AccessibilityNodeInfo> nodes = root.findAccessibilityNodeInfosByViewId(id);
            if (nodes != null) for (AccessibilityNodeInfo n : nodes) {
                if (n.isFocused() || n.getText() == null) continue;
                host = hostOf(n.getText().toString());
                if (host != null) break;
            }
        }
        if (host == null) host = findUrlEdit(root, new int[]{0});
        if (host == null) return;
        String reason = Rules.check(host);
        if (reason == null || reason.equals("şifreli DNS")) return;
        performGlobalAction(GLOBAL_ACTION_BACK);
        showBlock("site", host, reason);
    }

    /** Bilinmeyen tarayıcılar için: odakta olmayan, adres gibi görünen ilk metin kutusu. */
    static String findUrlEdit(AccessibilityNodeInfo n, int[] count) {
        if (n == null || count[0]++ > 120) return null;
        CharSequence cls = n.getClassName();
        if (cls != null && cls.toString().contains("EditText") && !n.isFocused() && n.getText() != null) {
            String host = hostOf(n.getText().toString());
            if (host != null) return host;
        }
        for (int i = 0; i < n.getChildCount(); i++) {
            String r = findUrlEdit(n.getChild(i), count);
            if (r != null) return r;
        }
        return null;
    }

    static String hostOf(String text) {
        if (text == null) return null;
        text = text.trim();
        if (text.isEmpty() || text.contains(" ")) return null;
        String host = Rules.normalize(text);
        if (!host.contains(".") || !host.matches("[a-z0-9.-]+") || host.startsWith(".")) return null;
        return host;
    }

    // ---------------- Uygulamalar ----------------

    boolean isVpnApp(String pkg) {
        Boolean v = vpnCache.get(pkg);
        if (v != null) return v;
        Intent i = new Intent("android.net.VpnService").setPackage(pkg);
        List<ResolveInfo> list = getPackageManager().queryIntentServices(i, 0);
        v = list != null && !list.isEmpty() && !isSystem(pkg);
        vpnCache.put(pkg, v);
        return v;
    }

    boolean isGamblingApp(String pkg) {
        Boolean v = gambleCache.get(pkg);
        if (v != null) return v;
        v = false;
        try {
            PackageManager pm = getPackageManager();
            ApplicationInfo ai = pm.getApplicationInfo(pkg, 0);
            if ((ai.flags & ApplicationInfo.FLAG_SYSTEM) == 0) {
                String label = String.valueOf(pm.getApplicationLabel(ai));
                v = Rules.isGamblingName(label) || Rules.isGamblingName(pkg.replace("com.", "").replace("android", ""));
            }
        } catch (Exception ignored) { }
        gambleCache.put(pkg, v);
        return v;
    }

    boolean isSystem(String pkg) {
        try { return (getPackageManager().getApplicationInfo(pkg, 0).flags & ApplicationInfo.FLAG_SYSTEM) != 0; }
        catch (Exception e) { return false; }
    }

    String label(String pkg) {
        try {
            PackageManager pm = getPackageManager();
            return String.valueOf(pm.getApplicationLabel(pm.getApplicationInfo(pkg, 0)));
        } catch (Exception e) { return pkg; }
    }

    void blockApp(String pkg, String kind) {
        performGlobalAction(GLOBAL_ACTION_HOME);
        showBlock(kind, label(pkg), "");
    }

    void showBlock(String kind, String what, String reason) {
        long now = SystemClock.uptimeMillis();
        if (now - lastBlock < 1500 && what.equals(lastBlockedHost)) return;
        lastBlock = now;
        lastBlockedHost = what;
        Intent i = new Intent(this, BlockActivity.class)
                .putExtra("kind", kind).putExtra("what", what).putExtra("reason", reason)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TOP);
        startActivity(i);
    }

    @Override public void onInterrupt() { }

    @Override
    public boolean onUnbind(Intent intent) {
        reportStopped();
        return super.onUnbind(intent);
    }

    @Override
    public void onDestroy() {
        h.removeCallbacksAndMessages(null);
        try { if (netCb != null) getSystemService(ConnectivityManager.class).unregisterNetworkCallback(netCb); } catch (Exception ignored) { }
        reportStopped();
        if (instance == this) instance = null;
        super.onDestroy();
    }

    void reportStopped() {
        if (Store.active(this) && !Store.uninstalled(this) && Store.suspendUntil(this) < System.currentTimeMillis())
            Net.alert(this, "guard", "Telefondaki Temiz Sayfa ekran koruyucusu (erişilebilirlik izni) kapatıldı.");
    }
}
