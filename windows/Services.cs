using System.Diagnostics;
using System.Security.Principal;
using System.ServiceProcess;

namespace TemizSayfa;

public sealed class MainService : ServiceBase
{
    readonly CancellationTokenSource cts = new();
    Core? core;

    public MainService()
    {
        ServiceName = Paths.MainService;
        CanStop = true;
        CanShutdown = true;
        CanHandlePowerEvent = true;
        CanPauseAndContinue = false;
        AutoLog = false;
    }

    protected override void OnStart(string[] args)
    {
        core = new Core();
        Task.Run(async () =>
        {
            try { await core.RunAsync(cts.Token); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log.Write("Servis çöktü: " + ex); }
        });
    }

    protected override void OnStop()
    {
        core?.OnStopping("stop");
        cts.Cancel();
    }

    protected override void OnShutdown()
    {
        core?.OnStopping("shutdown");
        cts.Cancel();
    }

    protected override bool OnPowerEvent(PowerBroadcastStatus status)
    {
        if (status == PowerBroadcastStatus.Suspend) core?.PowerEvent("sleep");
        else if (status is PowerBroadcastStatus.ResumeSuspend or PowerBroadcastStatus.ResumeAutomatic) core?.PowerEvent("resume");
        return true;
    }
}

/// <summary>Ana servisi izleyen bekçi. Ana servis kapanırsa saniyeler içinde geri açar.</summary>
public sealed class WatchdogService : ServiceBase
{
    readonly CancellationTokenSource cts = new();

    public WatchdogService()
    {
        ServiceName = Paths.WatchdogService;
        CanStop = true;
        CanShutdown = true;
        AutoLog = false;
    }

    protected override void OnStart(string[] args)
    {
        Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    var s = Store.LoadState();
                    if (!s.Uninstalling && !s.Updating)
                    {
                        using var sc = new ServiceController(Paths.MainService);
                        sc.Refresh();
                        if (sc.Status == ServiceControllerStatus.Stopped)
                        {
                            Log.Write("Bekçi: ana servis durmuş, yeniden başlatılıyor");
                            sc.Start();
                        }
                    }
                }
                catch { }
                try { await Task.Delay(3000, cts.Token); } catch { return; }
            }
        });
    }

    protected override void OnStop() => cts.Cancel();
    protected override void OnShutdown() => cts.Cancel();
}

public static class Installer
{
    public static bool IsInstalled()
    {
        try { return ServiceController.GetServices().Any(s => s.ServiceName == Paths.MainService); }
        catch { return false; }
    }

    public static bool IsElevated()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>Programı kurar. Yönetici olarak çalıştırılmalıdır.</summary>
    public static void Install(Config cfg, Action<string> progress)
    {
        progress("Dosyalar kopyalanıyor...");
        Directory.CreateDirectory(Paths.InstallDir);
        Directory.CreateDirectory(Paths.DataDir);
        var src = Environment.ProcessPath!;
        if (!string.Equals(Path.GetFullPath(src), Path.GetFullPath(Paths.InstalledExe), StringComparison.OrdinalIgnoreCase))
            File.Copy(src, Paths.InstalledExe, true);

        Store.SaveConfig(cfg);
        Store.SaveState(new State());

        progress("Servisler oluşturuluyor...");
        CreateService(Paths.MainService, "Temiz Sayfa Koruma Servisi", "--service", "Bahis ve kumar sitelerini engeller.");
        CreateService(Paths.WatchdogService, "Temiz Sayfa Bekçi Servisi", "--watchdog", "Temiz Sayfa koruma servisinin çalışmasını denetler.");
        Hardening.ConfigureRecovery(Paths.MainService);
        Hardening.ConfigureRecovery(Paths.WatchdogService);

        progress("Koruma başlatılıyor...");
        var start = Shell.Sc("start", Paths.MainService);
        if (start.Code != 0) throw new Exception("Servis başlatılamadı: " + start.Output.Trim());

        progress("Korumaların devreye girmesi bekleniyor (bu 1-2 dakika sürebilir)...");
        var until = DateTime.UtcNow.AddMinutes(3);
        while (DateTime.UtcNow < until)
        {
            var r = PipeClient.Call(new Req { Cmd = "status" }).GetAwaiter().GetResult();
            if (r?.Status?.DnsActive == true) return;
            Thread.Sleep(2000);
        }
        throw new Exception("Servis başladı ama yanıt vermedi. Bilgisayarı yeniden başlatıp kontrol et.");
    }

    static void CreateService(string name, string display, string arg, string description)
    {
        var bin = $"\"{Paths.InstalledExe}\" {arg}";
        var r = Shell.Sc("create", name, "binPath=", bin, "start=", "auto", "DisplayName=", display);
        if (r.Code != 0 && !r.Output.Contains("1073")) // 1073: servis zaten var
            throw new Exception($"{name} oluşturulamadı: {r.Output.Trim()}");
        Shell.Sc("description", name, description);
    }

    /// <summary>Simge uygulamasını yönetici olmayan normal kullanıcı olarak açar.</summary>
    public static void LaunchTrayUnelevated()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                $"\"{Paths.InstalledExe}\"") { UseShellExecute = false });
        }
        catch { }
    }
}
