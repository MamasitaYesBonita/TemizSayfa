package org.temizsayfa.app;

import android.content.Context;
import android.content.SharedPreferences;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.List;

/** Ayarlar ve durum. Telefonun uygulamaya özel deposunda tutulur. */
public final class Store {
    public static final class WhiteEntry {
        public String domain; public long until; // 0 = kalıcı
        WhiteEntry(String d, long u) { domain = d; until = u; }
    }

    public static final class Code {
        public String purpose, data, salt, hash; public long expires;
    }

    static SharedPreferences p(Context c) { return c.getApplicationContext().getSharedPreferences("temizsayfa", Context.MODE_PRIVATE); }

    // ---- Ayarlar
    public static String botToken(Context c) { return p(c).getString("botToken", ""); }
    public static long friendId(Context c) { return p(c).getLong("friendId", 0); }
    public static String friendName(Context c) { return p(c).getString("friendName", ""); }
    public static String userName(Context c) { return p(c).getString("userName", "Kullanıcı"); }
    public static String hbUrl(Context c) { return p(c).getString("hbUrl", ""); }
    public static String hbSecret(Context c) { return p(c).getString("hbSecret", ""); }
    public static int delayHours(Context c) { return p(c).getInt("delayHours", 24); }

    public static void saveConfig(Context c, String user, String token, long friendId, String friendName,
                                  String hbUrl, String hbSecret, int delay) {
        p(c).edit().putString("userName", user).putString("botToken", token).putLong("friendId", friendId)
                .putString("friendName", friendName).putString("hbUrl", hbUrl).putString("hbSecret", hbSecret)
                .putInt("delayHours", delay).putBoolean("configured", true).apply();
    }

    public static boolean configured(Context c) { return p(c).getBoolean("configured", false); }

    // ---- Koruma durumu
    /** Koruma devreye alındı mı (kurulum ve izinler tamamlandıktan sonra). */
    public static boolean active(Context c) { return p(c).getBoolean("active", false); }
    public static void setActive(Context c, boolean v) { p(c).edit().putBoolean("active", v).apply(); }

    public static boolean uninstalled(Context c) { return p(c).getBoolean("uninstalled", false); }
    public static void setUninstalled(Context c) { p(c).edit().putBoolean("uninstalled", true).apply(); }

    public static long suspendUntil(Context c) { return p(c).getLong("suspendUntil", 0); }
    public static void setSuspendUntil(Context c, long t) { p(c).edit().putLong("suspendUntil", t).apply(); }

    public static long uninstallRequested(Context c) { return p(c).getLong("uninstallReq", 0); }
    public static boolean uninstallCodeSent(Context c) { return p(c).getBoolean("uninstallSent", false); }
    public static void setUninstall(Context c, long req, boolean sent) {
        p(c).edit().putLong("uninstallReq", req).putBoolean("uninstallSent", sent).apply();
    }

    public static boolean adblock(Context c) { return p(c).getBoolean("adblock", false); }
    public static void setAdblock(Context c, boolean v) { p(c).edit().putBoolean("adblock", v).apply(); }

    public static long listUpdated(Context c) { return p(c).getLong("listUpdated", 0); }
    public static void setListUpdated(Context c, long t) { p(c).edit().putLong("listUpdated", t).apply(); }

    public static long vpnDownSince(Context c) { return p(c).getLong("vpnDownSince", 0); }
    public static void setVpnDownSince(Context c, long t) { p(c).edit().putLong("vpnDownSince", t).apply(); }

    // ---- Listeler
    public static List<WhiteEntry> whitelist(Context c) {
        List<WhiteEntry> list = new ArrayList<>();
        try {
            JSONArray a = new JSONArray(p(c).getString("whitelist", "[]"));
            for (int i = 0; i < a.length(); i++) {
                JSONObject o = a.getJSONObject(i);
                list.add(new WhiteEntry(o.getString("d"), o.optLong("u", 0)));
            }
        } catch (Exception ignored) { }
        return list;
    }

    public static void saveWhitelist(Context c, List<WhiteEntry> list) {
        JSONArray a = new JSONArray();
        try { for (WhiteEntry w : list) a.put(new JSONObject().put("d", w.domain).put("u", w.until)); } catch (Exception ignored) { }
        p(c).edit().putString("whitelist", a.toString()).apply();
        Rules.whitelist = list;
    }

    public static List<Code> codes(Context c) {
        List<Code> list = new ArrayList<>();
        try {
            JSONArray a = new JSONArray(p(c).getString("codes", "[]"));
            for (int i = 0; i < a.length(); i++) {
                JSONObject o = a.getJSONObject(i);
                Code k = new Code();
                k.purpose = o.getString("p"); k.data = o.optString("d"); k.salt = o.getString("s");
                k.hash = o.getString("h"); k.expires = o.getLong("e");
                list.add(k);
            }
        } catch (Exception ignored) { }
        return list;
    }

    public static void saveCodes(Context c, List<Code> list) {
        JSONArray a = new JSONArray();
        try {
            for (Code k : list) a.put(new JSONObject().put("p", k.purpose).put("d", k.data).put("s", k.salt).put("h", k.hash).put("e", k.expires));
        } catch (Exception ignored) { }
        p(c).edit().putString("codes", a.toString()).apply();
    }

    public static List<Long> times(Context c, String key) {
        List<Long> list = new ArrayList<>();
        try {
            JSONArray a = new JSONArray(p(c).getString(key, "[]"));
            for (int i = 0; i < a.length(); i++) list.add(a.getLong(i));
        } catch (Exception ignored) { }
        return list;
    }

    public static void saveTimes(Context c, String key, List<Long> list) {
        JSONArray a = new JSONArray();
        for (Long t : list) a.put(t);
        p(c).edit().putString(key, a.toString()).apply();
    }
}
