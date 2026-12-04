package org.temizsayfa.app;

import java.io.BufferedReader;
import java.io.DataInputStream;
import java.io.DataOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.BufferedInputStream;
import java.io.BufferedOutputStream;
import java.io.InputStreamReader;
import java.nio.charset.StandardCharsets;
import java.util.Arrays;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;

/** Windows sürümündeki Blocklist'in birebir karşılığı. */
public final class Rules {
    static final String[] HARD = {
        "use-application-dns.net", "dns.google", "dns.google.com", "cloudflare-dns.com", "one.one.one.one",
        "1dot1dot1dot1.cloudflare-dns.com", "mozilla.cloudflare-dns.com", "chrome.cloudflare-dns.com",
        "doh.opendns.com", "dns.quad9.net", "dns.adguard.com", "dns.adguard-dns.com", "dns.nextdns.io",
        "doh.cleanbrowsing.org", "doh.dns.sb", "dns.mullvad.net", "doh.mullvad.net", "dns.controld.com",
        "freedns.controld.com", "doh.libredns.gr", "dns.alidns.com", "doh.pub", "dns.twnic.tw",
        "doh.xfinity.com", "dns11.quad9.net", "dns.brahma.world",
    };

    static final String[] DEFAULTS = {
        "nesine.com", "bilyoner.com", "misli.com", "iddaa.com", "tuttur.com", "oley.com", "birebin.com",
        "tjk.org", "ekuri.com", "bitalih.com", "millipiyangoonline.com", "sisal.com.tr", "hipodrom.com",
        "onwin.com", "casibom.com", "meritking.com", "bahsegel.com", "youwin.com", "betandyou.com",
        "betano.com", "betano.com.tr", "mostbet.com", "melbet.com", "1win.com", "parimatch.com",
        "bet365.com", "betway.com", "pinnacle.com", "williamhill.com", "unibet.com", "bwin.com",
        "pokerstars.com", "888.com", "888casino.com", "888sport.com", "stake.com", "stake.us", "roobet.com",
        "betfair.com", "paddypower.com", "ladbrokes.com", "coral.co.uk", "skybet.com", "draftkings.com",
        "fanduel.com", "betmgm.com", "22bet.com", "linebet.com", "betwinner.com", "rollbit.com", "bc.game",
        "gamdom.com", "csgoempire.com", "duelbits.com", "shuffle.com", "sportingbet.com", "tipico.com",
        "betsson.com", "leovegas.com", "mrgreen.com", "casumo.com", "partypoker.com", "ggpoker.com",
        "betvictor.com", "boylesports.com", "1xbet.com", "1xslot.com", "melbet.org", "pin-up.casino",
    };

    static final String[] KEYWORDS = {
        "bahis", "iddaa", "casino", "kazino", "kumar", "rulet", "roulette", "poker", "jackpot", "slot",
        "blackjack", "baccarat", "bakara", "tombala", "casibom", "onwin", "meritking", "bahsegel", "youwin",
        "parimatch", "1win", "sweetbonanza", "gatesofolympus", "pragmaticplay", "betting", "sportsbook",
    };

    // Uygulama adlarında ek olarak aranan marka adları.
    static final String[] APP_BRANDS = {
        "nesine", "bilyoner", "misli", "tuttur", "oley", "birebin", "bitalih", "ekuri", "tjk", "sisal",
        "pinnacle", "williamhill", "draftkings", "fanduel", "stake", "rollbit", "gamdom", "1xbet", "melbet",
        "mostbet", "betano", "pokerstars", "888",
    };

    static final String[] EXCEPTIONS = {
        "alphabet", "alfabet", "better", "between", "betty", "betul", "beta", "tibet", "diabet", "beton",
        "sorbet", "sherbet", "serbet", "bethesda", "bethlehem", "elizabeth", "betray", "nobet", "betik",
        "betim", "mabet", "abbet", "hebet", "timeslot", "slotted",
    };

    static final String[] TLDS = { "bet", "casino", "poker", "bingo", "lotto" };

    static final Set<String> hard = new HashSet<>(Arrays.asList(HARD));
    static final Set<String> defaults = new HashSet<>(Arrays.asList(DEFAULTS));
    static volatile long[] remote = new long[0];          // sıralı 64-bit özetler
    static volatile List<Store.WhiteEntry> whitelist = java.util.Collections.emptyList();

    public static String normalize(String d) {
        if (d == null) return "";
        d = d.trim().toLowerCase(Locale.ROOT);
        if (d.startsWith("http://")) d = d.substring(7);
        if (d.startsWith("https://")) d = d.substring(8);
        int cut = -1;
        for (char c : new char[]{'/', ':', '?', '#', ' '}) {
            int i = d.indexOf(c);
            if (i >= 0 && (cut < 0 || i < cut)) cut = i;
        }
        if (cut >= 0) d = d.substring(0, cut);
        while (d.endsWith(".")) d = d.substring(0, d.length() - 1);
        return d;
    }

    public static boolean isHard(String domain) { return suffix(normalize(domain), hard); }

    /** Engel sebebi; engellenmiyorsa null. */
    public static String check(String domain) {
        domain = normalize(domain);
        if (domain.isEmpty()) return null;
        if (suffix(domain, hard)) return "şifreli DNS";
        if (whitelisted(domain)) return null;
        if (suffix(domain, defaults)) return "bilinen site";
        if (remoteHas(domain)) return "site listesi";
        String[] labels = domain.split("\\.");
        if (labels.length >= 2 && Arrays.asList(TLDS).contains(labels[labels.length - 1])) return "uzantı";
        int end = labels.length > 1 ? labels.length - 1 : labels.length;
        for (int i = 0; i < end; i++) {
            for (String kw : KEYWORDS) if (unexcused(labels[i], kw)) return "anahtar kelime: " + kw;
            if (unexcused(labels[i], "bet")) return "anahtar kelime: bet";
        }
        return null;
    }

    /** Uygulama adı veya paket adı bahis/kumar uygulamasına mı benziyor? */
    public static boolean isGamblingName(String name) {
        if (name == null) return false;
        String s = name.toLowerCase(new Locale("tr"))
                .replace('ı', 'i').replace('ç', 'c').replace('ş', 's').replace('ğ', 'g').replace('ü', 'u').replace('ö', 'o')
                .replaceAll("[^a-z0-9]", "");
        if (s.isEmpty()) return false;
        for (String kw : KEYWORDS) if (unexcused(s, kw)) return true;
        if (unexcused(s, "bet")) return true;
        for (String b : APP_BRANDS) if (s.contains(b)) return true;
        return false;
    }

    static boolean whitelisted(String domain) {
        long now = System.currentTimeMillis();
        for (Store.WhiteEntry w : whitelist) {
            if (w.until > 0 && w.until < now) continue;
            if (domain.equals(w.domain) || domain.endsWith("." + w.domain)) return true;
        }
        return false;
    }

    static boolean suffix(String d, Set<String> set) {
        while (true) {
            if (set.contains(d)) return true;
            int dot = d.indexOf('.');
            if (dot < 0) return false;
            d = d.substring(dot + 1);
        }
    }

    static boolean remoteHas(String d) {
        long[] arr = remote;
        if (arr.length == 0) return false;
        while (true) {
            if (Arrays.binarySearch(arr, hash(d)) >= 0) return true;
            int dot = d.indexOf('.');
            if (dot < 0) return false;
            d = d.substring(dot + 1);
        }
    }

    static boolean unexcused(String label, String kw) {
        int i = label.indexOf(kw);
        while (i >= 0) {
            boolean excused = false;
            for (String ex : EXCEPTIONS) {
                int j = ex.indexOf(kw);
                while (j >= 0) {
                    int start = i - j;
                    if (start >= 0 && start + ex.length() <= label.length() && label.startsWith(ex, start)) { excused = true; break; }
                    j = ex.indexOf(kw, j + 1);
                }
                if (excused) break;
            }
            if (!excused) return true;
            i = label.indexOf(kw, i + 1);
        }
        return false;
    }

    static long hash(String s) { // FNV-1a 64
        long h = 0xcbf29ce484222325L;
        for (int i = 0; i < s.length(); i++) { h ^= s.charAt(i); h *= 0x100000001b3L; }
        return h;
    }

    /** İndirilen metin listesini özet dosyasına çevirir. */
    public static int buildHashFile(File txt, File out) throws Exception {
        long[] buf = new long[400_000];
        int n = 0;
        try (BufferedReader r = new BufferedReader(new InputStreamReader(new FileInputStream(txt), StandardCharsets.UTF_8))) {
            String line;
            while ((line = r.readLine()) != null) {
                line = line.trim();
                if (line.isEmpty() || line.charAt(0) == '#' || line.charAt(0) == '!') continue;
                String[] parts = line.split("\\s+");
                String host = normalize(parts.length >= 2 ? parts[1] : parts[0]);
                if (host.isEmpty() || !host.contains(".") || host.equals("localhost")) continue;
                if (n == buf.length) buf = Arrays.copyOf(buf, n * 2);
                buf[n++] = hash(host);
            }
        }
        long[] arr = Arrays.copyOf(buf, n);
        Arrays.sort(arr);
        try (DataOutputStream o = new DataOutputStream(new BufferedOutputStream(new FileOutputStream(out)))) {
            o.writeInt(arr.length);
            for (long v : arr) o.writeLong(v);
        }
        remote = arr;
        return arr.length;
    }

    public static int loadHashFile(File f) {
        if (!f.exists()) return 0;
        try (DataInputStream in = new DataInputStream(new BufferedInputStream(new FileInputStream(f)))) {
            int n = in.readInt();
            long[] arr = new long[n];
            for (int i = 0; i < n; i++) arr[i] = in.readLong();
            remote = arr;
            return n;
        } catch (Exception e) { return 0; }
    }

    public static String explain(String reason) {
        if (reason == null) return "Bahis/kumarla ilişkili bir adres.";
        if (reason.equals("bilinen site") || reason.equals("site listesi")) return "Bilinen bir bahis/kumar sitesi.";
        if (reason.equals("uzantı")) return "Bahis/kumar uzantılı bir adres.";
        if (reason.startsWith("anahtar kelime: ")) return "Adresinde \"" + reason.substring(16) + "\" geçiyor.";
        if (reason.equals("şifreli DNS")) return "Filtreyi atlatmaya yarayan bir şifreli DNS servisi.";
        return reason;
    }
}
