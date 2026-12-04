namespace TemizSayfa;

public static class Ui
{
    public static void Info(string msg) =>
        MessageBox.Show(msg, "Temiz Sayfa", MessageBoxButtons.OK, MessageBoxIcon.Information);

    public static void Error(string msg) =>
        MessageBox.Show(msg, "Temiz Sayfa", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    public static string Local(DateTime? utc) => utc?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "-";

    static readonly Dictionary<Type, Form> Open = new();

    /// <summary>Aynı pencereden ikincisini açmaz, varsa öne getirir.</summary>
    public static void Show<T>(Func<T> make) where T : Form
    {
        if (Open.TryGetValue(typeof(T), out var f) && !f.IsDisposed) { f.Activate(); return; }
        var form = make();
        Open[typeof(T)] = form;
        form.FormClosed += (_, _) => Open.Remove(typeof(T));
        form.Show();
        form.Activate();
    }

    static Icon? appIcon;

    /// <summary>Programın kendi logosu (exe içindeki simge).</summary>
    public static Icon AppIcon
    {
        get
        {
            if (appIcon != null) return appIcon;
            try { appIcon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Shield; }
            catch { appIcon = SystemIcons.Shield; }
            return appIcon;
        }
    }

    public const string NoService = "Temiz Sayfa servisine ulaşılamadı. Birkaç saniye sonra tekrar dene; sorun sürerse bilgisayarı yeniden başlat.";
}

/// <summary>Alt alta dizilen basit form.</summary>
public class SimpleForm : Form
{
    protected readonly FlowLayoutPanel Body;
    protected readonly int W;

    public SimpleForm(string title, int width = 440)
    {
        W = width;
        Text = title;
        Font = new Font("Segoe UI", 10f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Icon = Ui.AppIcon;
        ShowIcon = true;
        Body = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(18),
        };
        Controls.Add(Body);
    }

    protected Label AddText(string text, bool bold = false)
    {
        var l = new Label { Text = text, AutoSize = true, MaximumSize = new Size(W, 0), Margin = new Padding(0, 0, 0, 10) };
        if (bold) l.Font = new Font(Font.FontFamily, 11f, FontStyle.Bold);
        Body.Controls.Add(l);
        return l;
    }

    protected TextBox AddBox(bool multiline = false, string text = "")
    {
        var t = new TextBox { Width = W, Multiline = multiline, Text = text, Margin = new Padding(0, 0, 0, 12) };
        if (multiline) { t.Height = 70; t.ScrollBars = ScrollBars.Vertical; }
        Body.Controls.Add(t);
        return t;
    }

    protected Button AddButton(string text, Func<Button, Task> onClick)
    {
        var b = new Button { Text = text, AutoSize = true, Padding = new Padding(10, 4, 10, 4), Margin = new Padding(0, 4, 0, 4) };
        b.Click += async (_, _) =>
        {
            b.Enabled = false;
            try { await onClick(b); }
            catch (Exception ex) { Ui.Error("Hata: " + ex.Message); }
            finally { if (!b.IsDisposed) b.Enabled = true; }
        };
        Body.Controls.Add(b);
        return b;
    }
}

public sealed class TrayContext : ApplicationContext
{
    readonly NotifyIcon icon;
    readonly System.Windows.Forms.Timer timer;
    readonly Dictionary<string, DateTime> toasted = new();
    long since;
    bool initialized, busy;
    DateTime lastToast = DateTime.MinValue;
    string lastDomain = "";

    public TrayContext()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Durum", null, (_, _) => Ui.Show(() => new StatusForm()));
        menu.Items.Add("Bir siteye erişim iste", null, (_, _) => Ui.Show(() => new UnlockForm("")));
        menu.Items.Add("Arkadaşımın verdiği kodu gir", null, (_, _) => Ui.Show(() => new CodeForm()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Alarm sunucusu bağla", null, (_, _) => Ui.Show(() => new HeartbeatForm()));
        menu.Items.Add("Güvendiğim kişiyi değiştir", null, (_, _) => Ui.Show(() => new FriendChangeForm()));
        menu.Items.Add("Telegram bağlantısını onar", null, (_, _) => Ui.Show(() => new RepairForm()));
        menu.Items.Add("Güncelleme yükle", null, async (_, _) => await RequestUpdate());
        menu.Items.Add("Kaldırma talebi", null, (_, _) => Ui.Show(() => new UninstallForm()));

        icon = new NotifyIcon { Icon = Ui.AppIcon, Text = "Temiz Sayfa - koruma aktif", Visible = true, ContextMenuStrip = menu };
        icon.DoubleClick += (_, _) => Ui.Show(() => new StatusForm());
        icon.BalloonTipClicked += (_, _) => { var d = lastDomain; Ui.Show(() => new UnlockForm(d)); };

        timer = new System.Windows.Forms.Timer { Interval = 3000 };
        timer.Tick += async (_, _) => await Poll();
        timer.Start();
    }

    static async Task RequestUpdate()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Yeni Temiz Sayfa programını seç",
            Filter = "Temiz Sayfa programı (TemizSayfa.exe)|TemizSayfa.exe|Programlar (*.exe)|*.exe",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\Downloads",
        };
        if (dlg.ShowDialog() != DialogResult.OK) return;
        var r = await PipeClient.Call(new Req { Cmd = "request_update", Url = dlg.FileName }, 30000);
        if (r == null) { Ui.Error(Ui.NoService); return; }
        if (!r.Ok) { Ui.Error(r.Msg); return; }
        Ui.Info(r.Msg);
        Ui.Show(() => new CodeForm());
    }

    async Task Poll()
    {
        if (busy) return;
        busy = true;
        try
        {
            var r = await PipeClient.Call(new Req { Cmd = "events", Since = since }, 4000);
            if (r?.Events == null) { icon.Text = "Temiz Sayfa - servise ulaşılamıyor"; return; }
            icon.Text = "Temiz Sayfa - koruma aktif";
            foreach (var e in r.Events.OrderBy(e => e.Id))
            {
                since = Math.Max(since, e.Id);
                if (!initialized) continue; // açılıştan önceki eski olayları gösterme
                if (e.Reason == "şifreli DNS") continue; // tarayıcıların arka plan istekleri; kullanıcıyı rahatsız etme
                var now = DateTime.UtcNow;
                if (toasted.TryGetValue(e.Domain, out var t) && now - t < TimeSpan.FromMinutes(10)) continue;
                if (now - lastToast < TimeSpan.FromSeconds(15)) continue;
                toasted[e.Domain] = now;
                lastToast = now;
                lastDomain = e.Domain;
                BlockPopup.ShowFor(e.Domain, e.Reason);
            }
            initialized = true;
        }
        finally { busy = false; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { timer.Dispose(); icon.Visible = false; icon.Dispose(); }
        base.Dispose(disposing);
    }
}

public sealed class StatusForm : SimpleForm
{
    public StatusForm() : base("Temiz Sayfa - Durum")
    {
        var text = AddText("Yükleniyor...");
        AddButton("Telegram'ı test et", async _ =>
        {
            var r = await PipeClient.Call(new Req { Cmd = "test_telegram" }, 20000);
            if (r == null) Ui.Error(Ui.NoService); else if (r.Ok) Ui.Info(r.Msg); else Ui.Error(r.Msg);
        });
        AddButton("Kapat", _ => { Close(); return Task.CompletedTask; });
        Load += async (_, _) =>
        {
            var r = await PipeClient.Call(new Req { Cmd = "status" });
            if (r?.Status is not { } s) { text.Text = Ui.NoService; return; }
            var lines = new List<string>
            {
                s.DnsActive ? "🛡 Koruma: AKTİF" : "⚠ Koruma: DNS filtresi çalışmıyor",
                $"Güvendiğin kişi: {s.FriendName} (CHAT_ID: {s.FriendChatId})",
                $"Bugün engellenen istek: {s.BlockedToday}",
                $"Site listesindeki adres sayısı: {s.ListCount:N0}",
                $"Alarm sunucusu: {(s.HeartbeatConfigured ? "bağlı" : "bağlı değil")}",
                s.TelegramErrorUtc > (s.TelegramOkUtc ?? DateTime.MinValue)
                    ? $"⚠ Telegram hatası ({Ui.Local(s.TelegramErrorUtc)}): {s.TelegramError}  →  menüden \"Telegram bağlantısını onar\""
                    : s.TelegramOkUtc != null ? $"Telegram: son mesaj {Ui.Local(s.TelegramOkUtc)} ✅" : "Telegram: henüz mesaj gönderilmedi",
            };
            if (s.Whitelist.Count > 0)
            {
                lines.Add("");
                lines.Add("Onayla açılmış adresler:");
                lines.AddRange(s.Whitelist.Select(w => $"  • {w.Domain} ({(w.UntilUtc == null ? "kalıcı" : Ui.Local(w.UntilUtc) + "'e kadar")})"));
            }
            if (s.UninstallRequestedUtc != null)
            {
                lines.Add("");
                lines.Add(s.UninstallCodeSent
                    ? "Kaldırma kodu arkadaşına gönderildi."
                    : $"Bekleyen kaldırma talebi var. Kod {Ui.Local(s.UninstallCodeAtUtc)} tarihinde arkadaşına gidecek.");
            }
            text.Text = string.Join(Environment.NewLine, lines);
        };
    }
}

public sealed class UnlockForm : SimpleForm
{
    public UnlockForm(string domain) : base("Temiz Sayfa - Erişim isteği")
    {
        AddText("Bir site yanlışlıkla engellendiyse buradan arkadaşına onay isteği gönderebilirsin. Arkadaşın uygun görürse sana bir kod verecek.");
        AddText("Engellenen adres:");
        var d = AddBox(text: domain);
        AddText("Neden lazım? (arkadaşın bunu görecek)");
        var reason = AddBox(multiline: true);
        AddText("Ne kadar süre açılsın?");
        var dur = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, Margin = new Padding(0, 0, 0, 12) };
        dur.Items.AddRange(new object[] { "1 saat", "1 gün", "Kalıcı" });
        dur.SelectedIndex = 0;
        Body.Controls.Add(dur);
        AddButton("Arkadaşıma onay isteği gönder", async _ =>
        {
            int minutes = dur.SelectedIndex switch { 0 => 60, 1 => 1440, _ => 0 };
            var r = await PipeClient.Call(new Req { Cmd = "request_unlock", Domain = d.Text, Reason = reason.Text, Minutes = minutes });
            if (r == null) { Ui.Error(Ui.NoService); return; }
            if (!r.Ok) { Ui.Error(r.Msg); return; }
            Ui.Info(r.Msg);
            Close();
            Ui.Show(() => new CodeForm());
        });
    }
}

public sealed class CodeForm : SimpleForm
{
    public CodeForm() : base("Temiz Sayfa - Kodu gir", 320)
    {
        AddText("Arkadaşının sana verdiği 6 haneli kodu gir:");
        var code = AddBox();
        code.Font = new Font("Consolas", 16f);
        code.MaxLength = 7;
        AddButton("Onayla", async _ =>
        {
            var r = await PipeClient.Call(new Req { Cmd = "submit_code", Code = code.Text });
            if (r == null) { Ui.Error(Ui.NoService); return; }
            if (!r.Ok) { Ui.Error(r.Msg); return; }
            Ui.Info(r.Msg);
            Close();
        });
        AcceptButton = (Button)Body.Controls[^1];
    }
}

public sealed class HeartbeatForm : SimpleForm
{
    public HeartbeatForm() : base("Temiz Sayfa - Alarm sunucusu")
    {
        AddText("Rehberdeki \"Alarm sunucusu\" bölümüyle Cloudflare'de kurduğun sunucunun adresini yapıştır. " +
                "Gerisini Temiz Sayfa kendisi ayarlar. Bir kez bağlandıktan sonra değiştirilemez.");
        AddText("Sunucu adresi (https://....workers.dev):");
        var url = AddBox();
        AddButton("Bağla", async _ =>
        {
            var r = await PipeClient.Call(new Req { Cmd = "set_heartbeat", Url = url.Text }, 20000);
            if (r == null) { Ui.Error(Ui.NoService); return; }
            if (!r.Ok) { Ui.Error(r.Msg); return; }
            Ui.Info(r.Msg + " Arkadaşına bir test mesajı gitmiş olmalı.");
            Close();
        });
    }
}

/// <summary>Bozuk Telegram bağlantısını onarma (iptal edilmiş token / yanlış arkadaş).</summary>
public sealed class RepairForm : SimpleForm
{
    string? pairCode;
    long? pairedId;
    string pairedName = "";

    public RepairForm() : base("Temiz Sayfa - Telegram bağlantısını onar")
    {
        var info = AddText("Yükleniyor...");
        AddText("Botun güncel tokenı (BotFather > /mybots > bot > API Token; \"Revoke\"e basma). Değişmediyse boş bırak:");
        var tok = AddBox();
        AddText("Arkadaşına mesaj gitmiyorsa (\"chat not found\" hatası) ona yeni bir davet linki gönder:");
        var linkBox = AddBox();
        linkBox.ReadOnly = true;
        var pairInfo = AddText("");
        var timer = new System.Windows.Forms.Timer { Interval = 3000 };
        AddButton("Davet linki oluştur", async _ =>
        {
            var t = Telegram.CleanToken(tok.Text);
            string? me = t.Length > 0 ? await Telegram.GetMe(t)
                : (await PipeClient.Call(new Req { Cmd = "bot_name" }) is { Ok: true } bn ? bn.Msg : null);
            if (me == null) { Ui.Error("Bot tokenı geçersiz. Önce yukarıya botun güncel tokenını yapıştır."); return; }
            pairCode = Telegram.NewPairingCode();
            linkBox.Text = $"https://t.me/{me}?start={pairCode}";
            Clipboard.SetText(linkBox.Text);
            pairInfo.Text = "Link kopyalandı. Arkadaşına gönder; BAŞLAT'a basmasını bekliyorum...";
            timer.Start();
        });
        timer.Tick += async (_, _) =>
        {
            if (pairCode == null || pairedId != null) return;
            var t = Telegram.CleanToken(tok.Text);
            TgChat? c = t.Length > 0 ? await Telegram.FindPairing(t, pairCode)
                : (await PipeClient.Call(new Req { Cmd = "find_pair", Domain = pairCode }, 20000))?.Chats?.FirstOrDefault();
            if (c == null) return;
            pairedId = c.Id; pairedName = c.Title;
            pairInfo.Text = $"✅ {c.Title} bağlandı. Şimdi \"Onar\"a bas.";
            timer.Stop();
        };
        FormClosed += (_, _) => timer.Dispose();
        AddButton("Onar", async _ =>
        {
            var r = await PipeClient.Call(new Req
            {
                Cmd = "repair_link", Url = tok.Text, Domain = pairedId?.ToString(), Reason = pairedName,
            }, 30000);
            if (r == null) { Ui.Error(Ui.NoService); return; }
            if (!r.Ok) { Ui.Error(r.Msg); return; }
            Ui.Info(r.Msg);
            Close();
        });
        Load += async (_, _) =>
        {
            var r = await PipeClient.Call(new Req { Cmd = "status" });
            if (r?.Status is not { } s) { info.Text = Ui.NoService; return; }
            info.Text = s.TelegramErrorUtc > (s.TelegramOkUtc ?? DateTime.MinValue)
                ? $"Son hata ({Ui.Local(s.TelegramErrorUtc)}): {s.TelegramError}"
                : "Telegram bağlantısında bilinen bir hata yok. Sorun yoksa bu pencereyi kapatabilirsin.";
        };
    }
}

public sealed class UninstallForm : SimpleForm
{
    public UninstallForm() : base("Temiz Sayfa - Kaldırma")
    {
        var info = AddText("Yükleniyor...");
        Load += async (_, _) =>
        {
            var r = await PipeClient.Call(new Req { Cmd = "status" });
            if (r?.Status is not { } s) { info.Text = Ui.NoService; return; }

            if (s.UninstallRequestedUtc == null)
            {
                info.Text =
                    "Temiz Sayfa'ı kaldırmak için bir talep oluşturabilirsin. Talepten sonra bir bekleme süresi başlar, " +
                    $"süre dolunca kaldırma kodu {s.FriendName} adlı arkadaşına gider. Kodu girersen program tamamen silinir.\n\n" +
                    "Bir dakika dur: Bu isteği şu an bir dürtüyle mi yapıyorsun? Dürtüler genelde 20-30 dakika içinde geçer. " +
                    "Konuşmak istersen Yeşilay Danışma Hattı 115'i ücretsiz arayabilirsin.";
                AddText("Neden kaldırmak istiyorsun? (arkadaşın görecek)");
                var reason = AddBox(multiline: true);
                AddButton("Kaldırma talebi oluştur", async b =>
                {
                    var rr = await PipeClient.Call(new Req { Cmd = "request_uninstall", Reason = reason.Text });
                    if (rr == null) { Ui.Error(Ui.NoService); return; }
                    Ui.Info(rr.Msg);
                    Close();
                });
                return;
            }

            info.Text = s.UninstallCodeSent
                ? "Kaldırma kodu arkadaşına gönderildi. Kodu sana verirse aşağıya girebilirsin."
                : $"Kaldırma talebin {Ui.Local(s.UninstallRequestedUtc)} tarihinde oluşturuldu.\n" +
                  $"Kod {Ui.Local(s.UninstallCodeAtUtc)} tarihinde arkadaşına gidecek.";

            if (s.UninstallCodeSent)
            {
                var code = AddBox();
                code.Font = new Font("Consolas", 16f);
                AddButton("Kodu gir ve Temiz Sayfa'ı kaldır", async _ =>
                {
                    var rr = await PipeClient.Call(new Req { Cmd = "submit_code", Code = code.Text });
                    if (rr == null) { Ui.Error(Ui.NoService); return; }
                    if (!rr.Ok) { Ui.Error(rr.Msg); return; }
                    Ui.Info(rr.Msg);
                    Close();
                });
            }
            AddButton("Talebi iptal et (Temiz Sayfa kalsın)", async _ =>
            {
                var rr = await PipeClient.Call(new Req { Cmd = "cancel_uninstall" });
                if (rr == null) { Ui.Error(Ui.NoService); return; }
                Ui.Info(rr.Msg);
                Close();
            });
        };
    }
}

/// <summary>Sağ altta beliren, Windows bildirim ayarlarından bağımsız küçük engel penceresi.</summary>
public sealed class BlockPopup : Form
{
    static BlockPopup? current;
    readonly System.Windows.Forms.Timer life = new() { Interval = 15000 };

    public static void ShowFor(string domain, string reason)
    {
        current?.Close();
        current = new BlockPopup(domain, reason);
        current.Show();
    }

    static string Explain(string reason) => reason switch
    {
        "bilinen site" or "site listesi" => "Bilinen bir bahis/kumar sitesi.",
        "uzantı" => "Bahis/kumar uzantılı bir adres.",
        _ when reason.StartsWith("anahtar kelime: ") => $"Adresinde \"{reason[16..]}\" geçiyor.",
        _ => "Bahis/kumarla ilişkili bir adres.",
    };

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x00000080; return cp; } // NOACTIVATE | TOOLWINDOW
    }

    BlockPopup(string domain, string reason)
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(37, 99, 235);
        Padding = new Padding(2);
        Font = new Font("Segoe UI", 10f);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var inner = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = SystemColors.Window, Padding = new Padding(14, 10, 14, 10),
        };
        var title = new Label { Text = "🛡  Temiz Sayfa engelledi", AutoSize = true, Font = new Font("Segoe UI", 11.5f, FontStyle.Bold), ForeColor = Color.FromArgb(29, 78, 216) };
        var site = new Label { Text = domain, AutoSize = true, MaximumSize = new Size(360, 0), Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), Margin = new Padding(3, 6, 3, 0) };
        var why = new Label { Text = Explain(reason), AutoSize = true, MaximumSize = new Size(360, 0), ForeColor = SystemColors.GrayText };
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 8, 0, 0) };
        var ask = new Button { Text = "Yanlış engel mi? Erişim iste", AutoSize = true, Padding = new Padding(6, 2, 6, 2) };
        var close = new Button { Text = "Tamam", AutoSize = true, Padding = new Padding(6, 2, 6, 2) };
        ask.Click += (_, _) => { Close(); Ui.Show(() => new UnlockForm(domain)); };
        close.Click += (_, _) => Close();
        buttons.Controls.Add(ask);
        buttons.Controls.Add(close);
        inner.Controls.AddRange(new Control[] { title, site, why, buttons });
        Controls.Add(inner);

        life.Tick += (_, _) => Close();
        Load += (_, _) =>
        {
            var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
            Location = new Point(wa.Right - Width - 12, wa.Bottom - Height - 12);
            life.Start();
        };
        MouseEnter += (_, _) => life.Stop();
        FormClosed += (_, _) => { life.Dispose(); if (current == this) current = null; };
    }
}

public sealed class FriendChangeForm : SimpleForm
{
    string? pairCode;

    public FriendChangeForm() : base("Temiz Sayfa - Güvendiğim kişiyi değiştir")
    {
        var intro = AddText("Yükleniyor...");
        var linkBox = AddBox();
        linkBox.ReadOnly = true;
        var pairInfo = AddText("");
        var timer = new System.Windows.Forms.Timer { Interval = 3000 };
        TgChat? found = null;
        AddButton("Davet linki oluştur", async _ =>
        {
            var st = await PipeClient.Call(new Req { Cmd = "status" });
            if (st?.Status == null) { Ui.Error(Ui.NoService); return; }
            var me = await PipeClient.Call(new Req { Cmd = "bot_name" });
            if (me?.Ok != true) { Ui.Error("Bot adı alınamadı. Önce menüden \"Telegram bağlantısını onar\"ı dene."); return; }
            pairCode = Telegram.NewPairingCode();
            linkBox.Text = $"https://t.me/{me.Msg}?start={pairCode}";
            Clipboard.SetText(linkBox.Text);
            pairInfo.Text = "Link kopyalandı. Yeni kişiye gönder; BAŞLAT'a basmasını bekliyorum...";
            timer.Start();
        });
        timer.Tick += async (_, _) =>
        {
            if (pairCode == null || found != null) return;
            var r = await PipeClient.Call(new Req { Cmd = "find_pair", Domain = pairCode }, 20000);
            if (r?.Chats is not { Count: > 0 } list) return;
            found = list[0];
            pairInfo.Text = $"✅ {found.Title} bağlandı. Şimdi \"Değiştir\"e bas.";
            timer.Stop();
        };
        FormClosed += (_, _) => timer.Dispose();
        AddButton("Değiştir", async _ =>
        {
            if (found == null) { Ui.Error("Önce davet linkini gönder ve yeni kişinin BAŞLAT'a basmasını bekle."); return; }
            var r = await PipeClient.Call(new Req { Cmd = "request_friend_change", Domain = found.Id.ToString() }, 20000);
            if (r == null) { Ui.Error(Ui.NoService); return; }
            if (!r.Ok) { Ui.Error(r.Msg); return; }
            Ui.Info(r.Msg);
            Close();
            Ui.Show(() => new CodeForm());
        });
        Load += async (_, _) =>
        {
            var r = await PipeClient.Call(new Req { Cmd = "status" });
            if (r?.Status is not { } s) { intro.Text = Ui.NoService; return; }
            intro.Text =
                $"Şu anki güvendiğin kişi: {s.FriendName}\n\n" +
                "1. \"Davet linki oluştur\"a bas ve linki yeni kişiye gönder. Linke tıklayıp BAŞLAT'a basması yeterli.\n" +
                "2. Bağlandığını görünce \"Değiştir\"e bas. Onay kodu ŞU ANKİ güvendiğin kişiye gider; kodu girince değişiklik tamamlanır.";
        };
    }
}
