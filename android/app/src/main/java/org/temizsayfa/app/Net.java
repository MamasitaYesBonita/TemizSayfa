package org.temizsayfa.app;

import android.content.Context;
import android.os.Build;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.LinkedBlockingDeque;

/** Telegram, alarm sunucusu ve genel HTTP işleri. */
public final class Net {
    public static final class HttpError extends Exception {
        public final int code;
        HttpError(int code, String detail) { super("HTTP " + code + (detail.isEmpty() ? "" : ": " + detail)); this.code = code; }
    }

    /** Son gönderim durumu (ana ekranda gösterilir). */
    public static volatile long lastOk;
    public static volatile String lastError = "";
    public static volatile long lastErrorAt;

    public static final class Chat { public long id; public String title; public String toString() { return title; } }

    static final ExecutorService bg = Executors.newCachedThreadPool();
    static final LinkedBlockingDeque<String> queue = new LinkedBlockingDeque<>();
    static final Map<String, Long> lastAlert = new HashMap<>();
    static volatile boolean senderStarted;
    static Context app;

    public static byte[] http(String method, String url, byte[] body, String contentType, int timeoutMs) throws Exception {
        HttpURLConnection c = (HttpURLConnection) new URL(url).openConnection();
        c.setConnectTimeout(timeoutMs);
        c.setReadTimeout(timeoutMs);
        c.setRequestMethod(method);
        if (contentType != null) { c.setRequestProperty("Content-Type", contentType); c.setRequestProperty("Accept", contentType); }
        if (body != null) {
            c.setDoOutput(true);
            try (OutputStream o = c.getOutputStream()) { o.write(body); }
        }
        int code = c.getResponseCode();
        if (code < 200 || code >= 300) {
            String detail = "";
            try (InputStream es = c.getErrorStream()) {
                if (es != null) {
                    ByteArrayOutputStream eb = new ByteArrayOutputStream();
                    byte[] buf = new byte[2048]; int n;
                    while ((n = es.read(buf)) > 0 && eb.size() < 2048) eb.write(buf, 0, n);
                    detail = new String(eb.toByteArray(), StandardCharsets.UTF_8);
                }
            } catch (Exception ignored) { }
            c.disconnect();
            throw new HttpError(code, detail);
        }
        try (InputStream in = c.getInputStream()) {
            ByteArrayOutputStream out = new ByteArrayOutputStream();
            byte[] buf = new byte[8192]; int n;
            while ((n = in.read(buf)) > 0) out.write(buf, 0, n);
            return out.toByteArray();
        } finally { c.disconnect(); }
    }

    static String api(String token, String method) { return "https://api.telegram.org/bot" + token + "/" + method; }

    public static boolean sendTo(String token, long chat, String text) { return sendResult(token, chat, text) == 0; }

    /** 0 = gönderildi, 1 = geçici hata (tekrar dene), 2 = kalıcı hata (vazgeç). */
    public static int sendResult(String token, long chat, String text) {
        try {
            JSONObject o = new JSONObject().put("chat_id", chat).put("text", text).put("disable_web_page_preview", true);
            http("POST", api(token, "sendMessage"), o.toString().getBytes(StandardCharsets.UTF_8), "application/json", 15000);
            lastOk = System.currentTimeMillis();
            return 0;
        } catch (HttpError e) {
            lastError = e.getMessage(); lastErrorAt = System.currentTimeMillis();
            return (e.code == 429 || e.code >= 500) ? 1 : 2;
        } catch (Exception e) {
            lastError = e.getClass().getSimpleName() + ": " + e.getMessage(); lastErrorAt = System.currentTimeMillis();
            return 1;
        }
    }

    /** getMe'nin HTTP sonucu: 200 geçerli, 401/404 geçersiz token, -1 ağ hatası. */
    public static int tokenStatus(String token) {
        try { http("GET", api(token, "getMe"), null, null, 15000); return 200; }
        catch (HttpError e) { return e.code; }
        catch (Exception e) { return -1; }
    }

    /** getChat sonucu: 200 sohbet var, 400 bulunamadı, -1 ağ hatası. Mesaj göndermez. */
    public static int chatStatus(String token, long chat) {
        try { http("GET", api(token, "getChat?chat_id=" + chat), null, null, 15000); return 200; }
        catch (HttpError e) { return e.code; }
        catch (Exception e) { return -1; }
    }

    /** Ağ isteği yapar; arayüz iş parçacığından çağrılmamalıdır. */
    public static String getMe(String token) {
        try {
            JSONObject o = new JSONObject(new String(http("GET", api(token, "getMe"), null, null, 15000), StandardCharsets.UTF_8));
            return o.getJSONObject("result").getString("username");
        } catch (Exception e) { return null; }
    }

    /** Davet linkine tıklayan kişiyi bulur (link: t.me/bot?start=KOD → mesaj "/start KOD"). */
    public static Chat findPairing(String token, String code) {
        try {
            JSONObject o = new JSONObject(new String(http("GET", api(token, "getUpdates"), null, null, 15000), StandardCharsets.UTF_8));
            JSONArray a = o.getJSONArray("result");
            for (int i = 0; i < a.length(); i++) {
                JSONObject m = a.getJSONObject(i).optJSONObject("message");
                if (m == null || !("/start " + code).equals(m.optString("text", "").trim())) continue;
                JSONObject ch = m.getJSONObject("chat");
                if (!"private".equals(ch.optString("type"))) continue;
                Chat c = new Chat();
                c.id = ch.getLong("id");
                String u = ch.optString("username", "");
                c.title = (ch.optString("first_name", "") + " " + ch.optString("last_name", "") + (u.isEmpty() ? "" : " @" + u)).trim();
                return c;
            }
        } catch (Exception ignored) { }
        return null;
    }

    public static String newCode(int len) {
        String abc = "abcdefghijkmnpqrstuvwxyz23456789";
        java.security.SecureRandom r = new java.security.SecureRandom();
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < len; i++) sb.append(abc.charAt(r.nextInt(abc.length())));
        return sb.toString();
    }

    public static List<Chat> chats(String token) {
        List<Chat> list = new ArrayList<>();
        try {
            JSONObject o = new JSONObject(new String(http("GET", api(token, "getUpdates"), null, null, 15000), StandardCharsets.UTF_8));
            JSONArray a = o.getJSONArray("result");
            for (int i = 0; i < a.length(); i++) {
                JSONObject m = a.getJSONObject(i).optJSONObject("message");
                if (m == null) continue;
                JSONObject ch = m.getJSONObject("chat");
                if (!"private".equals(ch.optString("type"))) continue;
                long id = ch.getLong("id");
                boolean dup = false;
                for (Chat x : list) if (x.id == id) dup = true;
                if (dup) continue;
                Chat c = new Chat();
                c.id = id;
                String u = ch.optString("username", "");
                c.title = (ch.optString("first_name", "") + " " + ch.optString("last_name", "") + (u.isEmpty() ? "" : " @" + u)).trim();
                list.add(c);
            }
        } catch (Exception ignored) { }
        return list;
    }

    // ---- Arkadaşa mesaj kuyruğu (internet yoksa sonra tekrar dener)

    public static void send(Context c, String text) {
        app = c.getApplicationContext();
        queue.add(text);
        startSender();
    }

    public static void alert(Context c, String kind, String text) {
        synchronized (lastAlert) {
            Long t = lastAlert.get(kind);
            if (t != null && System.currentTimeMillis() - t < 30 * 60_000L) return;
            lastAlert.put(kind, System.currentTimeMillis());
        }
        send(c, "🚨 Temiz Sayfa uyarısı (" + Store.userName(c) + " - telefon)\n" + text);
    }

    static synchronized void startSender() {
        if (senderStarted) return;
        senderStarted = true;
        bg.execute(() -> {
            while (true) {
                try {
                    String msg = queue.take();
                    for (int attempt = 0; attempt < 40; attempt++) {
                        int r = sendResult(Store.botToken(app), Store.friendId(app), msg);
                        if (r != 1) break;          // gönderildi ya da kalıcı hata: sıradakine geç
                        Thread.sleep(30_000);
                    }
                } catch (InterruptedException e) { return; }
                catch (Exception ignored) { }
            }
        });
    }

    // ---- Alarm sunucusu

    static final long started = System.currentTimeMillis() / 1000;

    public static boolean heartbeat(Context c, String event) {
        return heartbeat(Store.hbUrl(c), Store.hbSecret(c), event, Store.botToken(c), Store.friendId(c), Store.userName(c));
    }

    /** Alarm sunucusu ilk sinyalde bu bilgilerle kendini kurar; sonra gizli anahtarla korunur. */
    public static boolean heartbeat(String url, String secret, String event, String token, long chat, String user) {
        if (url == null || url.isEmpty()) return false;
        try {
            long boot = (System.currentTimeMillis() - android.os.SystemClock.elapsedRealtime()) / 1000;
            JSONObject o = new JSONObject().put("secret", secret).put("event", event)
                    .put("pc", "Telefon (" + Build.MODEL + ")").put("kind", "phone")
                    .put("started", started).put("boot", boot).put("ver", BuildInfo.VERSION)
                    .put("token", token).put("chat", chat).put("user", user);
            String u = url.endsWith("/") ? url.substring(0, url.length() - 1) : url;
            http("POST", u + "/hb", o.toString().getBytes(StandardCharsets.UTF_8), "application/json", 15000);
            return true;
        } catch (Exception e) { return false; }
    }
}
