using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;

namespace TemizSayfa;

public sealed record TgChat(long Id, string Title);

public static class Telegram
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>Son gönderim durumu (Durum penceresinde gösterilir).</summary>
    public static DateTime? LastOkUtc;
    public static string LastError = "";
    public static DateTime? LastErrorUtc;

    static string Url(string token, string method) => $"https://api.telegram.org/bot{token}/{method}";

    /// <summary>Kopyala-yapıştırdan gelen görünmez karakterleri ve boşlukları temizler.</summary>
    public static string CleanToken(string? t) =>
        new string((t ?? "").Where(c => char.IsAsciiLetterOrDigit(c) || c is ':' or '_' or '-').ToArray());

    /// <summary>0 = gönderildi, 1 = geçici hata (tekrar dene), 2 = kalıcı hata (vazgeç).</summary>
    public static async Task<int> Send(string token, long chatId, string text)
    {
        try
        {
            using var res = await Http.PostAsJsonAsync(Url(token, "sendMessage"),
                new { chat_id = chatId, text, disable_web_page_preview = true });
            if (res.IsSuccessStatusCode) { LastOkUtc = DateTime.UtcNow; return 0; }
            var body = await res.Content.ReadAsStringAsync();
            LastError = $"HTTP {(int)res.StatusCode}: {body}";
            LastErrorUtc = DateTime.UtcNow;
            int code = (int)res.StatusCode;
            return code == 429 || code >= 500 ? 1 : 2;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            LastErrorUtc = DateTime.UtcNow;
            return 1;
        }
    }

    public static async Task<bool> SendMessage(string token, long chatId, string text) => await Send(token, chatId, text) == 0;

    /// <summary>getMe HTTP sonucu: 200 geçerli, 401/404 geçersiz token, -1 ağ hatası.</summary>
    public static async Task<int> TokenStatus(string token)
    {
        try { using var r = await Http.GetAsync(Url(token, "getMe")); return (int)r.StatusCode; }
        catch { return -1; }
    }

    /// <summary>getChat sonucu: 200 sohbet var, 400 bulunamadı, -1 ağ hatası. Mesaj göndermez.</summary>
    public static async Task<int> ChatStatus(string token, long chatId)
    {
        try { using var r = await Http.GetAsync(Url(token, "getChat?chat_id=" + chatId)); return (int)r.StatusCode; }
        catch { return -1; }
    }

    /// <summary>Bot adını döndürür; token geçersizse null.</summary>
    public static async Task<string?> GetMe(string token)
    {
        try
        {
            var json = await Http.GetStringAsync(Url(token, "getMe"));
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("result").GetProperty("username").GetString();
        }
        catch { return null; }
    }

    static async Task<List<(TgChat Chat, string Text)>> Updates(string token)
    {
        var list = new List<(TgChat, string)>();
        try
        {
            var json = await Http.GetStringAsync(Url(token, "getUpdates"));
            using var doc = JsonDocument.Parse(json);
            foreach (var u in doc.RootElement.GetProperty("result").EnumerateArray())
            {
                if (!u.TryGetProperty("message", out var m)) continue;
                var c = m.GetProperty("chat");
                if (c.GetProperty("type").GetString() != "private") continue;
                long id = c.GetProperty("id").GetInt64();
                string first = c.TryGetProperty("first_name", out var f) ? f.GetString() ?? "" : "";
                string last = c.TryGetProperty("last_name", out var l) ? l.GetString() ?? "" : "";
                string user = c.TryGetProperty("username", out var un) ? "@" + un.GetString() : "";
                string text = m.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
                list.Add((new TgChat(id, $"{first} {last} {user}".Trim()), text));
            }
        }
        catch { }
        return list;
    }

    /// <summary>Bota /start yazmış kişileri listeler.</summary>
    public static async Task<List<TgChat>> GetPrivateChats(string token)
    {
        var list = new List<TgChat>();
        foreach (var (c, _) in await Updates(token))
            if (!list.Any(x => x.Id == c.Id)) list.Add(c);
        return list;
    }

    /// <summary>Davet linkine tıklayan kişiyi bulur (link: t.me/bot?start=KOD → mesaj "/start KOD").</summary>
    public static async Task<TgChat?> FindPairing(string token, string code)
    {
        foreach (var (c, text) in await Updates(token))
            if (text.Trim() == "/start " + code) return c;
        return null;
    }

    public static string NewPairingCode()
    {
        const string abc = "abcdefghijkmnpqrstuvwxyz23456789";
        return new string(Enumerable.Range(0, 10).Select(_ => abc[System.Security.Cryptography.RandomNumberGenerator.GetInt32(abc.Length)]).ToArray());
    }

    public static string NewSecret() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
}

/// <summary>Arkadaşa giden mesajları sıraya alır; internet yoksa sonra tekrar dener.</summary>
public sealed class Notifier
{
    readonly Config cfg;
    readonly ConcurrentQueue<string> queue = new();
    readonly SemaphoreSlim signal = new(0);
    readonly Dictionary<string, DateTime> lastAlert = new();

    public Notifier(Config cfg) => this.cfg = cfg;

    public void Send(string text)
    {
        queue.Enqueue(text);
        signal.Release();
    }

    /// <summary>Kurcalama uyarısı; aynı türden uyarı 30 dakikada en fazla bir kez gider.</summary>
    public void Alert(string kind, string text)
    {
        lock (lastAlert)
        {
            if (lastAlert.TryGetValue(kind, out var t) && DateTime.UtcNow - t < TimeSpan.FromMinutes(30)) return;
            lastAlert[kind] = DateTime.UtcNow;
        }
        Log.Write("UYARI: " + text);
        Send($"🚨 Temiz Sayfa uyarısı ({cfg.UserName})\n{text}");
    }

    public int Pending => queue.Count;

    public async Task<bool> SendNow(string text) => await Telegram.SendMessage(cfg.BotToken, cfg.FriendChatId, text);

    public async Task Run(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await signal.WaitAsync(TimeSpan.FromSeconds(30), ct); } catch (OperationCanceledException) { return; }
            while (queue.TryPeek(out var msg))
            {
                var r = await Telegram.Send(cfg.BotToken, cfg.FriendChatId, msg);
                if (r == 1) break;            // geçici hata: sonra tekrar dene
                queue.TryDequeue(out _);      // gönderildi ya da kalıcı hata: sıradakine geç
                if (r == 2) Log.Write("Telegram mesajı gönderilemedi: " + Telegram.LastError);
            }
        }
    }
}

public static class Heartbeat
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public static Config? Cfg;

    public static async Task<bool> Send(string url, string secret, string ev, DateTime startedUtc, DateTime bootUtc, Config? cfg = null)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        cfg ??= Cfg;
        try
        {
            using var res = await Http.PostAsJsonAsync(url.TrimEnd('/') + "/hb", new
            {
                secret,
                @event = ev,
                pc = Environment.MachineName,
                started = new DateTimeOffset(startedUtc).ToUnixTimeSeconds(),
                boot = new DateTimeOffset(bootUtc).ToUnixTimeSeconds(),
                ver = Paths.Version,
                kind = "pc",
                token = cfg?.BotToken,
                chat = cfg?.FriendChatId,
                user = cfg?.UserName,
            });
            return res.IsSuccessStatusCode;
        }
        catch { return false; }
    }
}
