namespace TemizSayfa;

public sealed class SetupWizard : Form
{
    readonly Label header = new() { Dock = DockStyle.Top, Height = 48, Padding = new Padding(18, 14, 0, 0) };
    readonly FlowLayoutPanel content = new()
    {
        Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
        Padding = new Padding(18, 6, 18, 6), AutoScroll = true,
    };
    readonly Button back = new() { Text = "< Geri", Width = 110, Height = 34 };
    readonly Button next = new() { Text = "İleri >", Width = 130, Height = 34 };
    const int W = 560;

    int step;
    bool installing, installed;

    // Toplanan bilgiler
    string userName = "", token = "", botUser = "", hbUrl = "", hbSecret = "";
    TgChat? friend;
    bool testSent;
    int delayHours = 24;

    // Adımlara göre kontroller
    TextBox? nameBox, tokenBox, urlBox;
    Label? pairStatus;
    string? pairCode;
    readonly System.Windows.Forms.Timer pairTimer = new() { Interval = 3000 };
    bool pairBusy;
    ComboBox? delayBox;
    Label? statusLabel;

    public SetupWizard()
    {
        Text = "Temiz Sayfa Kurulumu";
        Font = new Font("Segoe UI", 10f);
        Icon = Ui.AppIcon;
        ClientSize = new Size(620, 540);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        header.Font = new Font("Segoe UI", 14f, FontStyle.Bold);

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12) };
        bottom.Controls.Add(next);
        bottom.Controls.Add(back);
        Controls.Add(content);
        Controls.Add(bottom);
        Controls.Add(header);

        back.Click += (_, _) => { if (step > 0 && !installing) { step--; Render(); } };
        next.Click += async (_, _) => await Next();
        FormClosing += (_, e) => { if (installing) e.Cancel = true; };
        pairTimer.Tick += async (_, _) =>
        {
            if (step != 3 || friend != null || pairBusy || pairCode == null) return;
            pairBusy = true;
            try
            {
                var c = await Telegram.FindPairing(token, pairCode);
                if (c == null) return;
                testSent = await Telegram.SendMessage(token, c.Id,
                    $"👋 Merhaba! {userName} seni Temiz Sayfa programında güvendiği kişi olarak eklemek üzere. " +
                    "Kurulum bitince sana ne işe yaradığını anlatan bir mesaj gelecek.");
                if (!testSent) return;
                friend = c;
                if (pairStatus != null && !pairStatus.IsDisposed) pairStatus.Text = $"✅ {c.Title} bağlandı. İleri'ye basabilirsin.";
                pairTimer.Stop();
            }
            finally { pairBusy = false; }
        };
        Render();
    }

    Label Para(string t, bool bold = false)
    {
        var l = new Label { Text = t, AutoSize = true, MaximumSize = new Size(W, 0), Margin = new Padding(0, 0, 0, 10) };
        if (bold) l.Font = new Font(Font, FontStyle.Bold);
        content.Controls.Add(l);
        return l;
    }

    TextBox Box(string value = "")
    {
        var t = new TextBox { Width = W, Text = value, Margin = new Padding(0, 0, 0, 12) };
        content.Controls.Add(t);
        return t;
    }

    Button Btn(string t, Func<Task> click)
    {
        var b = new Button { Text = t, AutoSize = true, Padding = new Padding(10, 3, 10, 3), Margin = new Padding(0, 0, 0, 10) };
        b.Click += async (_, _) => { b.Enabled = false; try { await click(); } finally { b.Enabled = true; } };
        content.Controls.Add(b);
        return b;
    }

    void Render()
    {
        content.Controls.Clear();
        back.Enabled = step > 0 && !installing && !installed;
        next.Text = "İleri >";
        switch (step)
        {
            case 0:
                header.Text = "Temiz Sayfa'a hoş geldin";
                Para("Temiz Sayfa bu bilgisayarda bahis ve kumar sitelerini, hangi tarayıcıyı kullanırsan kullan engeller.");
                Para("Nasıl çalışır?", true);
                Para("• Güvendiğin bir arkadaşını Telegram üzerinden sisteme ekleyeceğiz.\n" +
                     "• Bir site yanlışlıkla engellenirse arkadaşına onay isteği gider; o sana bir kod verir.\n" +
                     "• Programı kaldırmak için önce bekleme süresi dolmalı, sonra yine arkadaşının kodu gerekir.\n" +
                     "• Programla oynanırsa arkadaşına haber gider.");
                Para("Kuruluma başlamadan önce arkadaşına haber ver; birkaç dakika içinde Telegram'dan bir bota mesaj atması gerekecek.");
                break;

            case 1:
                header.Text = "Adın";
                Para("Arkadaşına giden mesajlarda hangi isimle görünmek istersin?");
                nameBox = Box(userName);
                break;

            case 2:
                header.Text = "Telegram botu oluştur";
                Para("Kodları arkadaşına bir Telegram botu gönderecek. Botu oluşturmak 1 dakika sürer:");
                Para("1. Telegram'da @BotFather'ı ara ve aç (mavi tikli olan).\n" +
                     "2. /newbot yaz ve gönder.\n" +
                     "3. Bota bir isim ver (örnek: Temiz Sayfa Onay).\n" +
                     "4. Sonu \"bot\" ile biten bir kullanıcı adı ver (örnek: temizsayfa_ahmet_bot).\n" +
                     "5. BotFather sana uzun bir token verecek (123456:ABC... gibi). Onu kopyalayıp aşağıya yapıştır.");
                Para("Bot tokenı:");
                tokenBox = Box(token);
                break;

            case 3:
                header.Text = "Arkadaşını ekle";
                pairCode ??= Telegram.NewPairingCode();
                var link = $"https://t.me/{botUser}?start={pairCode}";
                Para("Aşağıdaki davet linkini güvendiğin arkadaşına gönder (WhatsApp, SMS, e-posta...). " +
                     "Linke tıklayıp Telegram'da BAŞLAT'a basması yeterli; eşleşme kendiliğinden tamamlanır.");
                var linkBox = Box(link);
                linkBox.ReadOnly = true;
                Btn("Linki kopyala", () => { Clipboard.SetText(link); Ui.Info("Link kopyalandı. Arkadaşına yapıştırıp gönder."); return Task.CompletedTask; });
                pairStatus = Para(friend == null ? "⏳ Arkadaşının linke tıklaması bekleniyor..." : $"✅ {friend.Title} bağlandı.", true);
                pairTimer.Start();
                break;

            case 4:
                header.Text = "Alarm sunucusu (isteğe bağlı)";
                Para("Alarm sunucusu, Temiz Sayfa bir şekilde devre dışı bırakılırsa arkadaşına haber verir. " +
                     "Rehberdeki \"Alarm sunucusu\" bölümüyle Cloudflare'de ücretsiz kurulur (yaklaşık 5 dakika).");
                Para("Kurduysan adresini yapıştır. Kurmadıysan boş bırakıp devam et; sonra Temiz Sayfa simgesinin menüsünden de ekleyebilirsin.");
                Para("Sunucu adresi (https://....workers.dev):");
                urlBox = Box(hbUrl);
                break;

            case 5:
                header.Text = "Son ayar";
                Para("Kaldırma talebinden sonra kodun arkadaşına gitmesi için ne kadar beklensin?");
                delayBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, Margin = new Padding(0, 0, 0, 14) };
                delayBox.Items.AddRange(new object[] { "24 saat", "48 saat", "72 saat" });
                delayBox.SelectedIndex = delayHours switch { 48 => 1, 72 => 2, _ => 0 };
                content.Controls.Add(delayBox);
                Para("Özet", true);
                Para($"Adın: {userName}\nBot: @{botUser}\nGüvendiğin kişi: {friend?.Title}\n" +
                     $"Alarm sunucusu: {(string.IsNullOrEmpty(hbUrl) ? "yok (sonra eklenebilir)" : hbUrl)}");
                Para("Dikkat: Kurulumdan sonra Temiz Sayfa'ı kaldırmak veya kapatmak için arkadaşının onayı gerekecek. " +
                     "Kurulum sırasında internet bağlantısı kısa bir süre kesilebilir.");
                next.Text = "Kur";
                break;

            case 6:
                header.Text = installed ? "Kurulum tamamlandı 🎉" : "Kuruluyor...";
                statusLabel = Para(installed
                    ? $"Temiz Sayfa artık bu bilgisayarı koruyor. {friend?.Title} adlı arkadaşına bilgilendirme mesajı gönderildi.\n\n" +
                      "Ekranın sağ altında (saat yanında) bir Temiz Sayfa simgesi göreceksin. Sağ tıklayarak durumu görebilir, " +
                      "erişim isteği gönderebilir veya kodu girebilirsin.\n\nBu karar için tebrikler. 💪"
                    : "Lütfen bekle...");
                next.Text = "Bitir";
                next.Enabled = installed;
                back.Enabled = false;
                break;
        }
    }

    async Task Next()
    {
        switch (step)
        {
            case 1:
                userName = nameBox!.Text.Trim();
                if (userName.Length < 2) { Ui.Error("Bir isim yaz."); return; }
                break;

            case 2:
                token = Telegram.CleanToken(tokenBox!.Text);
                next.Enabled = false;
                var bot = await Telegram.GetMe(token);
                next.Enabled = true;
                if (bot == null) { Ui.Error("Token doğrulanamadı. Tamamen ve doğru kopyaladığından emin ol, internet bağlantını kontrol et."); return; }
                botUser = bot;
                break;

            case 3:
                if (friend == null || !testSent) { Ui.Error("Arkadaşının davet linkine tıklayıp BAŞLAT'a basmasını bekle."); return; }
                pairTimer.Stop();
                break;

            case 4:
                hbUrl = urlBox!.Text.Trim().TrimEnd('/');
                if (hbUrl.Length > 0)
                {
                    if (!hbUrl.StartsWith("https://")) { Ui.Error("Adres https:// ile başlamalı."); return; }
                    hbSecret = Telegram.NewSecret();
                    next.Enabled = false;
                    var tmp = new Config { BotToken = token, FriendChatId = friend!.Id, FriendName = friend.Title, UserName = userName };
                    var ok = await Heartbeat.Send(hbUrl, hbSecret, "test", DateTime.UtcNow, DateTime.UtcNow, tmp);
                    next.Enabled = true;
                    if (!ok) { Ui.Error("Alarm sunucusuna bağlanılamadı ya da sunucu başka bir kuruluma ait. Adresi kontrol et ya da boş bırak."); return; }
                }
                else hbSecret = "";
                break;

            case 5:
                delayHours = delayBox!.SelectedIndex switch { 1 => 48, 2 => 72, _ => 24 };
                step = 6;
                Render();
                await RunInstall();
                return;

            case 6:
                if (installed) Installer.LaunchTrayUnelevated();
                Close();
                return;
        }
        step++;
        Render();
    }

    async Task RunInstall()
    {
        installing = true;
        var cfg = new Config
        {
            BotToken = token,
            FriendChatId = friend!.Id,
            FriendName = friend.Title,
            UserName = userName,
            HeartbeatUrl = hbUrl,
            HeartbeatSecret = hbSecret,
            UninstallDelayHours = delayHours,
        };
        try
        {
            await Task.Run(() => Installer.Install(cfg, msg => BeginInvoke(() => statusLabel!.Text = msg)));
            installed = true;
        }
        catch (Exception ex)
        {
            Ui.Error("Kurulum tamamlanamadı:\n" + ex.Message);
        }
        installing = false;
        Render();
        if (!installed) { next.Text = "Kapat"; next.Enabled = true; }
    }
}
