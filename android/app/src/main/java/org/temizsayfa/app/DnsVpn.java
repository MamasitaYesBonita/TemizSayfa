package org.temizsayfa.app;

import android.content.Context;
import android.content.Intent;
import android.net.VpnService;
import android.os.ParcelFileDescriptor;

import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/**
 * Yerel DNS filtresi. Sadece DNS sunucusu adresini tünele alır; diğer trafik normal akar.
 * Başka bir VPN (FortiVPN) açılınca Android bunu kapatır (onRevoke); FortiVPN kapanınca Guard tekrar açar.
 */
public class DnsVpn extends VpnService {
    static final String V4_ADDR = "10.111.222.1", V4_DNS = "10.111.222.2";
    static final String V6_ADDR = "fd00:5a:5a::1", V6_DNS = "fd00:5a:5a::2";
    static final String[] UPSTREAMS = {
        "https://1.1.1.1/dns-query", "https://1.0.0.1/dns-query", "https://8.8.8.8/dns-query", "https://9.9.9.9/dns-query",
    };
    // Reklam engelleme açıkken: önce AdGuard DNS, ulaşılamazsa Cloudflare (internet kesilmesin diye).
    static final String[] UPSTREAMS_ADBLOCK = {
        "https://dns.adguard-dns.com/dns-query", "https://1.1.1.1/dns-query", "https://8.8.8.8/dns-query",
    };

    static volatile boolean running;
    static volatile DnsVpn instance;
    static volatile int preferred;

    ParcelFileDescriptor tun;
    FileOutputStream out;
    final ExecutorService pool = Executors.newFixedThreadPool(8);

    public static void start(Context c) {
        try { c.startForegroundService(new Intent(c, DnsVpn.class)); } catch (Exception ignored) { }
    }

    public static void stop(Context c) {
        DnsVpn v = instance;
        if (v != null) v.shutdown();
    }

    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        instance = this;
        startForeground(1, Core.statusNotification(this));
        try { getSystemService(android.app.NotificationManager.class).cancel(3); } catch (Exception ignored) { }
        if (Store.uninstalled(this) || Core.otherVpnActive(this)) { shutdown(); return START_NOT_STICKY; }
        if (running) return START_STICKY;
        try {
            Builder b = new Builder().setSession("Temiz Sayfa")
                    .addAddress(V4_ADDR, 32).addDnsServer(V4_DNS).addRoute(V4_DNS, 32).setBlocking(true);
            try { b.addAddress(V6_ADDR, 128).addDnsServer(V6_DNS).addRoute(V6_DNS, 128); } catch (Exception ignored) { }
            // Temiz Sayfa'ın kendi bağlantıları (AdGuard adresini çözmek, Telegram) tünelin dışından gitsin.
            try { b.addDisallowedApplication(getPackageName()); } catch (Exception ignored) { }
            tun = b.establish();
        } catch (Exception e) { tun = null; }
        if (tun == null) { shutdown(); return START_NOT_STICKY; }
        out = new FileOutputStream(tun.getFileDescriptor());
        running = true;
        Core.init(this);
        Thread t = new Thread(this::readLoop, "dns-tun");
        t.setDaemon(true);
        t.start();
        return START_STICKY;
    }

    void readLoop() {
        try (FileInputStream in = new FileInputStream(tun.getFileDescriptor())) {
            byte[] buf = new byte[32767];
            while (running) {
                int n = in.read(buf);
                if (n <= 0) continue;
                byte[] pkt = new byte[n];
                System.arraycopy(buf, 0, pkt, 0, n);
                pool.execute(() -> handle(pkt));
            }
        } catch (Exception ignored) { }
        running = false;
    }

    void handle(byte[] pkt) {
        try {
            byte[] q = Packet.dnsPayload(pkt, pkt.length);
            if (q == null) return;
            Object[] qs = Packet.question(q);
            if (qs == null) return;
            String name = (String) qs[0];
            int qEnd = (Integer) qs[1];
            byte[] resp;
            if (Rules.check(name) != null) {
                resp = Packet.error(q, qEnd, 3); // NXDOMAIN
                Core.onDnsBlocked(this, name);
            } else {
                resp = forward(q);
                if (resp == null || resp.length < 12) resp = Packet.error(q, qEnd, 2);
                else { resp[0] = q[0]; resp[1] = q[1]; }
            }
            byte[] ip = Packet.reply(pkt, resp);
            synchronized (this) { if (running) out.write(ip); }
        } catch (Exception ignored) { }
    }

    byte[] forward(byte[] q) {
        if (Store.adblock(this)) {
            // Sırayla dene: AdGuard her zaman önce.
            for (String u : UPSTREAMS_ADBLOCK) {
                try { return Net.http("POST", u, q, "application/dns-message", 4000); } catch (Exception ignored) { }
            }
            return null;
        }
        int start = preferred;
        for (int i = 0; i < UPSTREAMS.length; i++) {
            int idx = (start + i) % UPSTREAMS.length;
            try {
                byte[] r = Net.http("POST", UPSTREAMS[idx], q, "application/dns-message", 4000);
                preferred = idx;
                return r;
            } catch (Exception ignored) { }
        }
        return null;
    }

    /** Ayar değişince tüneli yeniden kurar. */
    public static void restart(Context c) {
        stop(c);
        Net.bg.execute(() -> {
            try { Thread.sleep(1500); } catch (InterruptedException ignored) { }
            Core.ensureVpn(c);
        });
    }

    synchronized void shutdown() {
        running = false;
        try { if (tun != null) tun.close(); } catch (Exception ignored) { }
        tun = null;
        try { stopForeground(STOP_FOREGROUND_REMOVE); } catch (Exception ignored) { }
        stopSelf();
    }

    @Override
    public void onRevoke() {
        // Genelde FortiVPN bağlandığında olur. Guard, FortiVPN kapanınca filtreyi geri açar.
        shutdown();
        super.onRevoke();
    }

    @Override
    public void onDestroy() {
        shutdown();
        if (instance == this) instance = null;
        super.onDestroy();
    }
}
