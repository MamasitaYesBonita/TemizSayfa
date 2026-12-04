using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace TemizSayfa;

public static class Paths
{
    public const string MainService = "TemizSayfaServis";
    public const string WatchdogService = "TemizSayfaBekci";
    public const string PipeName = "TemizSayfaPipe";
    public const string Version = "1.1.0";

    public static string InstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "TemizSayfa");
    public static string InstalledExe => Path.Combine(InstallDir, "TemizSayfa.exe");
    public static string DataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "TemizSayfa");
    public static string ConfigFile => Path.Combine(DataDir, "config.json");
    public static string StateFile => Path.Combine(DataDir, "state.json");
    public static string LogFile => Path.Combine(DataDir, "temizsayfa.log");
    public static string RemoteListFile => Path.Combine(DataDir, "liste.txt");
    public static string StagedUpdate => Path.Combine(DataDir, "guncelleme.exe");
    public static string HostsFile => Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts");
    public static string Sys(string exe) => Path.Combine(Environment.SystemDirectory, exe);
}

public sealed class Config
{
    public string BotToken { get; set; } = "";
    public long FriendChatId { get; set; }
    public string FriendName { get; set; } = "";
    public string UserName { get; set; } = "";
    public string HeartbeatUrl { get; set; } = "";
    public string HeartbeatSecret { get; set; } = "";
    public int UninstallDelayHours { get; set; } = 24;
}

public sealed class WhitelistEntry
{
    public string Domain { get; set; } = "";
    public DateTime? UntilUtc { get; set; }
}

public sealed class PendingCode
{
    public string Id { get; set; } = "";
    public string Purpose { get; set; } = "";   // "unlock" | "uninstall"
    public string Domain { get; set; } = "";
    public int Minutes { get; set; }
    public string Salt { get; set; } = "";
    public string Hash { get; set; } = "";
    public DateTime ExpiresUtc { get; set; }
}

public sealed class State
{
    public List<string> ConfiguredAdapters { get; set; } = new();
    public List<WhitelistEntry> Whitelist { get; set; } = new();
    public List<PendingCode> Codes { get; set; } = new();
    public List<DateTime> FailedAttempts { get; set; } = new();
    public List<DateTime> UnlockRequests { get; set; } = new();
    public DateTime? UninstallRequestedUtc { get; set; }
    public bool UninstallCodeSent { get; set; }
    public bool Uninstalling { get; set; }
    public bool Updating { get; set; }
    public bool InstallNotified { get; set; }
    public bool HardeningApplied { get; set; }
    public bool CleanStop { get; set; } = true;
    public DateTime LastBootUtc { get; set; }
    public DateTime? RemoteListUpdatedUtc { get; set; }
    public int? OriginalHiberboot { get; set; }
    public DateTime? InstalledUtc { get; set; }
    public DateTime? LastWeeklyUtc { get; set; }
}

public static class Json
{
    public static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };
    public static readonly JsonSerializerOptions Compact = new() { WriteIndented = false };
}

public static class Store
{
    static readonly object Gate = new();

    public static Config? LoadConfig()
    {
        try { return JsonSerializer.Deserialize<Config>(File.ReadAllText(Paths.ConfigFile), Json.Opts); }
        catch { return null; }
    }

    public static void SaveConfig(Config c) => WriteAtomic(Paths.ConfigFile, JsonSerializer.Serialize(c, Json.Opts));

    public static State LoadState()
    {
        try { return JsonSerializer.Deserialize<State>(File.ReadAllText(Paths.StateFile), Json.Opts) ?? new State(); }
        catch { return new State(); }
    }

    public static void SaveState(State s)
    {
        lock (Gate) WriteAtomic(Paths.StateFile, JsonSerializer.Serialize(s, Json.Opts));
    }

    static void WriteAtomic(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content, Encoding.UTF8);
        File.Move(tmp, path, true);
    }
}

public static class Log
{
    static readonly object Gate = new();

    public static void Write(string msg)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Paths.DataDir);
                var fi = new FileInfo(Paths.LogFile);
                if (fi.Exists && fi.Length > 1_000_000)
                    File.Move(Paths.LogFile, Paths.LogFile + ".old", true);
                File.AppendAllText(Paths.LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}{Environment.NewLine}");
            }
        }
        catch { /* log yazılamazsa sessiz geç */ }
    }
}

public static class Shell
{
    public static (int Code, string Output) Run(string file, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(file)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(90_000)) { try { p.Kill(true); } catch { } return (-1, "zaman aşımı"); }
            return (p.ExitCode, outTask.Result + errTask.Result);
        }
        catch (Exception ex) { return (-1, ex.Message); }
    }

    public static (int Code, string Output) Sc(params string[] args) => Run(Paths.Sys("sc.exe"), args);

    public static (int Code, string Output) PowerShell(string script) =>
        Run(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script);

    public static void FlushDns() => Run(Paths.Sys("ipconfig.exe"), "/flushdns");
}
