package org.temizsayfa.app;

/** IP/UDP/DNS paket yardımcıları (VPN tüneli için). */
public final class Packet {
    /** Tünelden gelen paket bir DNS sorgusuysa sorgu bölümünü döndürür, değilse null. */
    public static byte[] dnsPayload(byte[] p, int len) {
        if (len < 28) return null;
        int ver = (p[0] & 0xff) >> 4;
        int off;
        if (ver == 4) {
            if ((p[9] & 0xff) != 17) return null;
            off = (p[0] & 0x0f) * 4;
        } else if (ver == 6) {
            if (len < 48 || (p[6] & 0xff) != 17) return null;
            off = 40;
        } else return null;
        if (off + 8 > len) return null;
        int dport = ((p[off + 2] & 0xff) << 8) | (p[off + 3] & 0xff);
        if (dport != 53) return null;
        int ulen = ((p[off + 4] & 0xff) << 8) | (p[off + 5] & 0xff);
        int plen = Math.min(ulen - 8, len - off - 8);
        if (plen < 12) return null;
        byte[] q = new byte[plen];
        System.arraycopy(p, off + 8, q, 0, plen);
        return q;
    }

    /** Orijinal sorgu paketine göre DNS yanıtını taşıyan IP paketi oluşturur. */
    public static byte[] reply(byte[] req, byte[] dns) {
        int ver = (req[0] & 0xff) >> 4;
        if (ver == 4) {
            int ihl = (req[0] & 0x0f) * 4;
            int total = 20 + 8 + dns.length;
            byte[] r = new byte[total];
            r[0] = 0x45; r[2] = (byte) (total >> 8); r[3] = (byte) total;
            r[6] = 0x40; r[8] = 64; r[9] = 17;
            System.arraycopy(req, 16, r, 12, 4);          // kaynak = sorgunun hedefi
            System.arraycopy(req, 12, r, 16, 4);          // hedef = sorgunun kaynağı
            int cs = checksum(r, 0, 20, 0);
            r[10] = (byte) (cs >> 8); r[11] = (byte) cs;
            udp(r, 20, req, ihl, dns);
            return r;
        } else {
            int total = 40 + 8 + dns.length;
            byte[] r = new byte[total];
            r[0] = 0x60;
            int pl = 8 + dns.length;
            r[4] = (byte) (pl >> 8); r[5] = (byte) pl; r[6] = 17; r[7] = 64;
            System.arraycopy(req, 24, r, 8, 16);
            System.arraycopy(req, 8, r, 24, 16);
            udp(r, 40, req, 40, dns);
            // IPv6'da UDP sağlama toplamı zorunludur.
            long sum = 0;
            for (int i = 8; i < 40; i += 2) sum += ((r[i] & 0xff) << 8) | (r[i + 1] & 0xff);
            sum += pl;
            sum += 17;
            int cs = checksum(r, 40, pl, sum);
            if (cs == 0) cs = 0xffff;
            r[46] = (byte) (cs >> 8); r[47] = (byte) cs;
            return r;
        }
    }

    static void udp(byte[] r, int off, byte[] req, int reqOff, byte[] dns) {
        r[off] = req[reqOff + 2]; r[off + 1] = req[reqOff + 3];      // kaynak port = 53
        r[off + 2] = req[reqOff]; r[off + 3] = req[reqOff + 1];      // hedef port = istemci portu
        int ul = 8 + dns.length;
        r[off + 4] = (byte) (ul >> 8); r[off + 5] = (byte) ul;
        System.arraycopy(dns, 0, r, off + 8, dns.length);
    }

    static int checksum(byte[] b, int off, int len, long sum) {
        for (int i = 0; i + 1 < len; i += 2) sum += ((b[off + i] & 0xff) << 8) | (b[off + i + 1] & 0xff);
        if ((len & 1) == 1) sum += (b[off + len - 1] & 0xff) << 8;
        while ((sum >> 16) != 0) sum = (sum & 0xffff) + (sum >> 16);
        return (int) (~sum & 0xffff);
    }

    // ---------------- DNS ----------------

    /** Sorgudaki alan adı ve soru bölümünün bitiş konumu; geçersizse null. */
    public static Object[] question(byte[] q) {
        if (q.length < 12 || (q[2] & 0x80) != 0) return null;
        int qd = ((q[4] & 0xff) << 8) | (q[5] & 0xff);
        if (qd != 1) return null;
        int pos = 12;
        StringBuilder sb = new StringBuilder();
        while (true) {
            if (pos >= q.length) return null;
            int l = q[pos] & 0xff;
            if (l == 0) { pos++; break; }
            if ((l & 0xC0) != 0 || pos + 1 + l > q.length) return null;
            if (sb.length() > 0) sb.append('.');
            for (int i = 0; i < l; i++) {
                char ch = (char) (q[pos + 1 + i] & 0xff);
                sb.append(ch >= 'A' && ch <= 'Z' ? (char) (ch + 32) : ch);
            }
            if (sb.length() > 255) return null;
            pos += 1 + l;
        }
        if (pos + 4 > q.length) return null;
        return new Object[]{sb.toString(), pos + 4};
    }

    public static byte[] error(byte[] q, int qEnd, int rcode) {
        byte[] r = new byte[qEnd];
        System.arraycopy(q, 0, r, 0, qEnd);
        r[2] = (byte) (0x80 | (q[2] & 0x79));
        r[3] = (byte) (0x80 | (rcode & 0x0f));
        r[4] = 0; r[5] = 1;
        for (int i = 6; i < 12; i++) r[i] = 0;
        return r;
    }
}
