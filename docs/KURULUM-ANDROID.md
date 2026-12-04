# Android kurulumu (Android 9 ve üstü)

Süre: yaklaşık 10 dakika. Xiaomi/HyperOS üzerinde denendi; diğer markalarda menü adları biraz farklı olabilir.

## Nasıl çalışır?

1. **DNS filtresi:** Telefonda yerel bir VPN açılır. Bu gerçek bir VPN değildir; sadece DNS isteklerini süzer. Başka bir VPN (ör. şirket VPN'i) bağlanınca kenara çekilir, o kapanınca kendiliğinden geri açılır.
2. **Ekran koruyucu (erişilebilirlik servisi):** Her zaman çalışır. Tarayıcılarda bahis adreslerini, bahis uygulamalarını ve (FortiClient dışındaki) VPN uygulamalarını engeller. Temiz Sayfa'yı kapatmaya yarayan ayar ekranlarını kilitler.

Engelleme sırasında bildirim gösterilmez. Bildirim çubuğunda sadece sessiz bir "Temiz Sayfa" yazısı durur.

## 1. Yükle

1. [Son sürümden](../../../releases/latest) `TemizSayfa.apk` dosyasını telefona indir.
2. Dosyaya dokun. "Bilinmeyen uygulamaları yükle" izni isterse ver. Telefon bir güvenlik uyarısı gösterirse "Yine de yükle" ile devam et.

## 2. Kurulum ekranı

1. **Adın.**
2. **Telegram botu:** **BotFather'ı aç** butonu → `/newbot` → isim ve sonu `bot` ile biten kullanıcı adı → tokenı yapıştır → **Tokenı doğrula**. Bilgisayarda da Temiz Sayfa kullanıyorsan **aynı botun** tokenını gir.
3. **Güvendiğin arkadaşın:** **Davet linki oluştur ve paylaş** → linki arkadaşına gönder → o **BAŞLAT**'a basınca "✅ ... bağlandı" yazar.
4. **Alarm sunucusu (isteğe bağlı):** Adresini yapıştır ya da boş bırak.
5. **Bekleme süresi** → **Kaydet ve devam et**.

## 3. İzinler

Uygulama sırayla şunları ister:

1. **Bildirimler.**
2. **Cihaz yöneticisi:** "Etkinleştir". Onaysız kaldırmayı önler.
3. **VPN izni:** "Tamam".
4. **Ekran koruyucu (erişilebilirlik):** Android 13 ve sonrası, mağaza dışından yüklenen uygulamalarda bu izni kilitler:
   1. **Uygulama bilgisi** → sağ üstteki **⋮** → **Kısıtlanmış ayarlara izin ver**.
   2. **Erişilebilirlik ayarları** → **Yüklü/İndirilen uygulamalar** → **Temiz Sayfa ekran koruyucu** → aç.
5. **Pil:** Xiaomi'de Ayarlar > Uygulamalar > Temiz Sayfa > Pil tasarrufu > **Kısıtlama yok**, sonra uygulamadaki **Yaptım**'a bas.
6. **Otomatik başlatma (Xiaomi):** Açılan listede Temiz Sayfa'yı aç.

Gerekli adımlar ✅ olunca **🛡 Korumayı başlat**. Bu aşamada başka bir VPN bağlıysa önce bağlantıyı kes.

## 4. Kullanım

- **Bir siteye erişim iste / Kodu gir:** Yanlış engeller için.
- **Bakım modu (15 dk):** Güncelleme yüklerken ya da kilitli bir ayar ekranında işin varsa. Arkadaşının koduyla ekran koruyucu 15 dakika duraklar; DNS filtresi çalışmaya devam eder.
- **Reklam engelleme:** Açarsan sorgular AdGuard DNS üzerinden gider. Bahis filtresi aynen çalışır. Telefonun **Özel DNS** ayarı **Kapalı** olmalı.
- **Telegram'ı test et / Bağlantıyı onar:** Arkadaşına mesaj gitmiyorsa hatanın sebebini gösterir ve düzeltir.
- **Kaldırma talebi:** Bekleme süresi + arkadaşının kodu.

## 5. Güncelleme

Koruma açıkken ekran koruyucu yükleme ekranını kilitler. Önce **Bakım modu iste** → kodu gir → 15 dakika içinde yeni APK'yı yükle. Ayarların kaybolmaz.

## 6. Sınırlamalar

- Başka bir VPN açıkken sadece ekran koruyucu çalışır; uygulama içi tarayıcıları kaçırabilir.
- Güvenli modla açılış engellenemez; bir sonraki normal açılışta arkadaşına bildirilir.
- Ayarlarda "Temiz Sayfa" adının geçtiği bazı ekranlar gereğinden fazla kilitlenebilir; bakım modunu kullan ve bir [issue](../../../issues) aç.
