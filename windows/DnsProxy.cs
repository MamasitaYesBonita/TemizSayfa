using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;

namespace TemizSayfa;

/// <summary>
/// 127.0.0.1:53 ve [::1]:53 üzerinde çalışan yerel DNS sunucusu.
/// Engelli adreslere NXDOMAIN döner, diğerlerini şifreli DNS (DoH) ile dışarı sorar.
/// </summary>
public sealed class DnsProxy
{
    static readonly string[] Upstreams =
    {
        "https://1.1.1.1/dns-query", "https://1.0.0.1/dns-query",
        "https://8.8.8.8/dns-query", "https://9.9.9.9/dns-query",
    };

    readonly Func<string, bool> isBlocked;
    readonly Action<string> onBlocked;
    readonly HttpClient http;
    int preferred;

    public volatile bool Listening;

    /// <summary>127.0.0.1:53 dolu olduğunda çağrılır (başka bir DNS programını durdurmak için).</summary>
    public Action? OnPortBusy;

    public DnsProxy(Func<string, bool> isBlocked, Action<string> onBlocked)
    {
        this.isBlocked = isBlocked;
        this.onBlocked = onBlocked;
        http = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectTimeout = TimeSpan.FromSeconds(3),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            MaxConnectionsPerServer = 16,
        })
        { Timeout = TimeSpan.FromSeconds(4) };
    }

    public void Start(CancellationToken ct)
    {
        _ = Task.Run(() => UdpLoop(IPAddress.Loopback, ct));
        _ = Task.Run(() => UdpLoop(IPAddress.IPv6Loopback, ct));
        _ = Task.Run(() => TcpLoop(IPAddress.Loopback, ct));
        _ = Task.Run(() => TcpLoop(IPAddress.IPv6Loopback, ct));
    }

    async Task UdpLoop(IPAddress addr, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            UdpClient? udp = null;
            try
            {
                udp = new UdpClient(addr.AddressFamily);
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ExclusiveAddressUse, true);
                udp.Client.Bind(new IPEndPoint(addr, 53));
                // Windows'ta ICMP "port ulaşılamaz" hatası ReceiveAsync'i bozmasın (SIO_UDP_CONNRESET).
                try { udp.Client.IOControl(-1744830452, new byte[] { 0 }, null); } catch { }
            }
            catch (Exception ex)
            {
                udp?.Dispose();
                Log.Write($"DNS UDP {addr} dinlenemedi: {ex.Message}");
                if (addr.Equals(IPAddress.Loopback) && OnPortBusy != null)
                {
                    try { OnPortBusy(); } catch { }
                    await Task.Delay(2_000, ct).ContinueWith(_ => { });
                }
                else await Task.Delay(10_000, ct).ContinueWith(_ => { });
                continue;
            }

            if (addr.Equals(IPAddress.Loopback)) Listening = true;
            Log.Write($"DNS UDP {addr}:53 dinleniyor");
            using (udp)
            {
                while (!ct.IsCancellationRequested)
                {
                    UdpReceiveResult r;
                    try { r = await udp.ReceiveAsync(ct); }
                    catch (OperationCanceledException) { return; }
                    catch (SocketException) { continue; }
                    catch (ObjectDisposedException) { break; }

                    var buf = r.Buffer;
                    var ep = r.RemoteEndPoint;
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            var resp = await Handle(buf, udp: true);
                            if (resp != null) await udp.SendAsync(resp, ep);
                        }
                        catch { }
                    });
                }
            }
        }
    }

    async Task TcpLoop(IPAddress addr, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpListener listener;
            try
            {
                listener = new TcpListener(addr, 53);
                listener.ExclusiveAddressUse = true;
                listener.Start();
            }
            catch (Exception ex)
            {
                Log.Write($"DNS TCP {addr} dinlenemedi: {ex.Message}");
                await Task.Delay(10_000, ct).ContinueWith(_ => { });
                continue;
            }

            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var client = await listener.AcceptTcpClientAsync(ct);
                    _ = Task.Run(() => HandleTcp(client));
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log.Write("DNS TCP hata: " + ex.Message); }
            finally { listener.Stop(); }
        }
    }

    async Task HandleTcp(TcpClient client)
    {
        using (client)
        {
            try
            {
                var s = client.GetStream();
                var lenBuf = new byte[2];
                while (true)
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    if (!await ReadExact(s, lenBuf, cts.Token)) return;
                    int len = (lenBuf[0] << 8) | lenBuf[1];
                    if (len < 12) return;
                    var q = new byte[len];
                    if (!await ReadExact(s, q, cts.Token)) return;
                    var resp = await Handle(q, udp: false);
                    if (resp == null) return;
                    var outBuf = new byte[resp.Length + 2];
                    outBuf[0] = (byte)(resp.Length >> 8);
                    outBuf[1] = (byte)resp.Length;
                    Buffer.BlockCopy(resp, 0, outBuf, 2, resp.Length);
                    await s.WriteAsync(outBuf);
                }
            }
            catch { }
        }
    }

    static async Task<bool> ReadExact(Stream s, byte[] buf, CancellationToken ct)
    {
        int read = 0;
        while (read < buf.Length)
        {
            int n = await s.ReadAsync(buf.AsMemory(read), ct);
            if (n == 0) return false;
            read += n;
        }
        return true;
    }

    public async Task<byte[]?> Handle(byte[] q, bool udp)
    {
        var parsed = DnsPacket.ParseQuestion(q);
        if (parsed == null) return null;
        var (name, qEnd) = parsed.Value;

        if (isBlocked(name))
        {
            onBlocked(name);
            return DnsPacket.MakeError(q, qEnd, rcode: 3); // NXDOMAIN
        }

        var resp = await Forward(q);
        if (resp == null || resp.Length < 12) return DnsPacket.MakeError(q, qEnd, rcode: 2); // SERVFAIL
        resp[0] = q[0];
        resp[1] = q[1];

        if (udp && resp.Length > DnsPacket.MaxUdpSize(q, qEnd))
            return DnsPacket.MakeTruncated(q, qEnd, resp);
        return resp;
    }

    async Task<byte[]?> Forward(byte[] q)
    {
        int start = preferred;
        for (int i = 0; i < Upstreams.Length; i++)
        {
            int idx = (start + i) % Upstreams.Length;
            try
            {
                using var content = new ByteArrayContent(q);
                content.Headers.ContentType = new MediaTypeHeaderValue("application/dns-message");
                using var req = new HttpRequestMessage(HttpMethod.Post, Upstreams[idx]) { Content = content };
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/dns-message"));
                using var res = await http.SendAsync(req);
                if (!res.IsSuccessStatusCode) continue;
                var bytes = await res.Content.ReadAsByteArrayAsync();
                preferred = idx;
                return bytes;
            }
            catch { }
        }
        return null;
    }
}

public static class DnsPacket
{
    /// <summary>Tek soruluk bir DNS sorgusundan alan adını ve soru bölümünün bittiği konumu çıkarır.</summary>
    public static (string Name, int QEnd)? ParseQuestion(byte[] q)
    {
        if (q.Length < 12) return null;
        if ((q[2] & 0x80) != 0) return null;           // bu bir yanıt
        int qd = (q[4] << 8) | q[5];
        if (qd != 1) return null;
        int pos = 12;
        var sb = new System.Text.StringBuilder();
        while (true)
        {
            if (pos >= q.Length) return null;
            int len = q[pos];
            if (len == 0) { pos++; break; }
            if ((len & 0xC0) != 0) return null;
            if (pos + 1 + len > q.Length) return null;
            if (sb.Length > 0) sb.Append('.');
            for (int i = 0; i < len; i++)
            {
                char c = (char)q[pos + 1 + i];
                sb.Append(c is >= 'A' and <= 'Z' ? (char)(c + 32) : c);
            }
            if (sb.Length > 255) return null;
            pos += 1 + len;
        }
        if (pos + 4 > q.Length) return null;
        return (sb.ToString(), pos + 4);
    }

    public static byte[] MakeError(byte[] q, int qEnd, int rcode)
    {
        var r = new byte[qEnd];
        Buffer.BlockCopy(q, 0, r, 0, qEnd);
        r[2] = (byte)(0x80 | (q[2] & 0x79));             // QR=1, opcode ve RD korunur
        r[3] = (byte)(0x80 | (rcode & 0x0F));            // RA=1
        r[4] = 0; r[5] = 1;                              // QDCOUNT
        r[6] = r[7] = r[8] = r[9] = r[10] = r[11] = 0;   // AN/NS/AR = 0
        return r;
    }

    public static byte[] MakeTruncated(byte[] q, int qEnd, byte[] resp)
    {
        var r = new byte[qEnd];
        Buffer.BlockCopy(q, 0, r, 0, qEnd);
        r[2] = (byte)(resp[2] | 0x82);                   // QR=1, TC=1
        r[3] = resp[3];
        r[4] = 0; r[5] = 1;
        r[6] = r[7] = r[8] = r[9] = r[10] = r[11] = 0;
        return r;
    }

    /// <summary>İstemcinin EDNS ile bildirdiği UDP boyutu; yoksa 512.</summary>
    public static int MaxUdpSize(byte[] q, int qEnd)
    {
        int ar = (q[10] << 8) | q[11];
        if (ar >= 1 && qEnd + 11 <= q.Length && q[qEnd] == 0 && q[qEnd + 1] == 0 && q[qEnd + 2] == 41)
        {
            int size = (q[qEnd + 3] << 8) | q[qEnd + 4];
            return Math.Clamp(size, 512, 4096);
        }
        return 512;
    }
}
