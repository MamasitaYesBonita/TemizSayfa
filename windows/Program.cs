using System.ComponentModel;
using System.Diagnostics;
using System.ServiceProcess;

namespace TemizSayfa;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        var mode = args.FirstOrDefault()?.ToLowerInvariant() ?? "";

        if (mode == "--service") { ServiceBase.Run(new MainService()); return 0; }
        if (mode == "--watchdog") { ServiceBase.Run(new WatchdogService()); return 0; }

        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        bool installed = Installer.IsInstalled();

        if (mode == "--uninstall")
        {
            if (!installed) { Ui.Info("Temiz Sayfa bu bilgisayarda kurulu değil."); return 0; }
            Application.Run(new UninstallForm());
            return 0;
        }

        if (!installed)
        {
            if (!Installer.IsElevated())
            {
                try
                {
                    Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" });
                }
                catch (Win32Exception)
                {
                    Ui.Info("Kurulum için yönetici izni gerekiyor. Programı tekrar açıp izin ver.");
                }
                return 0;
            }
            Application.Run(new SetupWizard());
            return 0;
        }

        using var mutex = new Mutex(true, @"Local\TemizSayfaTray", out bool first);
        if (!first)
        {
            Ui.Info("Temiz Sayfa zaten çalışıyor. Ekranın sağ altındaki Temiz Sayfa simgesine sağ tıklayarak menüyü açabilirsin.");
            return 0;
        }
        Application.Run(new TrayContext());
        return 0;
    }
}
