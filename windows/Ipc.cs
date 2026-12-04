using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace TemizSayfa;

public sealed class Req
{
    public string Cmd { get; set; } = "";
    public string? Domain { get; set; }
    public string? Reason { get; set; }
    public int Minutes { get; set; }
    public string? Code { get; set; }
    public long Since { get; set; }
    public string? Url { get; set; }
    public string? Secret { get; set; }
}

public sealed class BlockEvent
{
    public long Id { get; set; }
    public DateTime Utc { get; set; }
    public string Domain { get; set; } = "";
    public string Reason { get; set; } = "";
}

public sealed class StatusInfo
{
    public string UserName { get; set; } = "";
    public string FriendName { get; set; } = "";
    public long FriendChatId { get; set; }
    public string BotToken { get; set; } = "";
    public bool DnsActive { get; set; }
    public int ListCount { get; set; }
    public int BlockedToday { get; set; }
    public DateTime? UninstallRequestedUtc { get; set; }
    public DateTime? UninstallCodeAtUtc { get; set; }
    public bool UninstallCodeSent { get; set; }
    public bool HeartbeatConfigured { get; set; }
    public string TelegramError { get; set; } = "";
    public DateTime? TelegramErrorUtc { get; set; }
    public DateTime? TelegramOkUtc { get; set; }
    public int PendingMessages { get; set; }
    public List<WhitelistEntry> Whitelist { get; set; } = new();
}

public sealed class Resp
{
    public bool Ok { get; set; }
    public string Msg { get; set; } = "";
    public List<BlockEvent>? Events { get; set; }
    public StatusInfo? Status { get; set; }
    public List<TgChat>? Chats { get; set; }

    public static Resp Good(string msg = "") => new() { Ok = true, Msg = msg };
    public static Resp Bad(string msg) => new() { Ok = false, Msg = msg };
}

public static class PipeClient
{
    public static async Task<Resp?> Call(Req req, int timeoutMs = 8000)
    {
        try
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            using var pipe = new NamedPipeClientStream(".", Paths.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(3000, cts.Token);
            var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
            var reader = new StreamReader(pipe, Encoding.UTF8);
            await writer.WriteLineAsync(JsonSerializer.Serialize(req, Json.Compact));
            var line = await reader.ReadLineAsync(cts.Token);
            return line == null ? null : JsonSerializer.Deserialize<Resp>(line, Json.Compact);
        }
        catch { return null; }
    }
}
