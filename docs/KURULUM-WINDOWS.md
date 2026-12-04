# Windows kurulumu (Windows 10 / 11)

Süre: yaklaşık 5 dakika. Güvendiğin arkadaşının kurulum sırasında telefonunda Telegram'ı açabilecek durumda olması yeterli.

## 1. İndir ve çalıştır

1. [Son sürümden](../../../releases/latest) `TemizSayfa.exe` dosyasını indir.
2. Çift tıkla. Yönetici izni istenince **Evet** de.
   - Windows "bilgisayarınızı korudu" derse **Ek bilgi** > **Yine de çalıştır**. (İmza başvurusu sürüyor, bkz. [CODE_SIGNING.md](../CODE_SIGNING.md).)

## 2. Kurulum sihirbazı

1. **Adın:** Arkadaşına giden mesajlarda görünecek isim.
2. **Telegram botu:** Telegram'da **@BotFather**'ı aç → `/newbot` yaz → bota bir isim ve sonu `bot` ile biten bir kullanıcı adı ver → verdiği **tokenı** kopyalayıp yapıştır.
   - Bu tokenı kimseyle paylaşma. BotFather'da **Revoke** butonuna basarsan token değişir ve Temiz Sayfa'yı onarman gerekir.
3. **Arkadaşını ekle:** Sihirbaz bir **davet linki** gösterir. **Linki kopyala**'ya bas ve arkadaşına gönder (WhatsApp, SMS...). Arkadaşın linke tıklayıp **BAŞLAT**'a basınca eşleşme kendiliğinden tamamlanır ve ona bir merhaba mesajı gider.
4. **Alarm sunucusu (isteğe bağlı):** Kurduysan adresini yapıştır, kurmadıysan boş bırak. Bkz. [ALARM-SUNUCUSU.md](ALARM-SUNUCUSU.md).
5. **Bekleme süresi:** Kaldırma talebinden sonra kodun arkadaşına gitmesi için beklenecek süre (24 saat önerilir) → **Kur**.

Kurulum 1-2 dakika sürer. Bu sırada internet birkaç saniye kesilebilir. Bitince saatin yanında Temiz Sayfa simgesi görünür ve arkadaşına programı anlatan bir mesaj gider.

## 3. Günlük kullanım

Saat yanındaki simgeye **sağ tıkla**:

| Menü | Ne işe yarar |
|---|---|
| Durum | Korumanın durumu, Telegram bağlantısı, açılmış siteler. "Telegram'ı test et" butonu da burada. |
| Bir siteye erişim iste | Yanlış engellenen bir site için arkadaşına onay isteği gönderir. |
| Arkadaşımın verdiği kodu gir | Gelen 6 haneli kodu girersin. |
| Alarm sunucusu bağla | Kurulumda eklemediysen sonradan ekle. |
| Güvendiğim kişiyi değiştir | Yeni kişiye davet linki gönderilir; onay kodu **şu anki** kişiye gider. |
| Telegram bağlantısını onar | Token iptal edildiyse ya da arkadaşına mesaj gitmiyorsa. |
| Güncelleme yükle | Yeni `TemizSayfa.exe`'yi seç; onay kodu arkadaşına gider. |
| Kaldırma talebi | Bekleme süresi + arkadaşının kodu ile programı tamamen kaldırır. |

Bir bahis sitesi açılmaya çalışıldığında tarayıcı "DNS adresi bulunamadı" der ve sağ altta "Temiz Sayfa engelledi" penceresi çıkar.

## 4. Neleri korur?

- Tüm tarayıcılar ve uygulamalar (DNS seviyesinde).
- Görev Yöneticisi'nden kapatma (saniyeler içinde geri açılır ve arkadaşına haber gider).
- Hizmetlerden durdurma/silme, program klasörünü silme, güvenli mod.
- DNS ayarını değiştirme, hosts dosyasına site ekleme, güvenlik duvarı kuralını silme, tarayıcının "güvenli DNS" özelliğini açma (hepsi geri alınır ve arkadaşına haber gider).
- Başka bir DNS programı (ör. dnscrypt-proxy) DNS kapısını tutuyorsa durdurulur (silinmez).

## 5. Sorun giderme

- **İnternet tamamen gitti:** Önce bilgisayarı yeniden başlat. Hâlâ yoksa yönetici PowerShell'de:
  ```powershell
  Get-NetAdapter | Set-DnsClientServerAddress -ResetServerAddresses
  ```
  Temiz Sayfa çalışıyorsa bunu 15 saniye içinde geri alır ve arkadaşına haber verir; yani bir kaçış yolu değildir, sadece program bozulduysa interneti geri getirir. Lütfen bir [issue](../../../issues) aç.
- **Otel/kafe Wi-Fi giriş sayfası açılmıyor:** Bilinen bir sınırlama. Telefondan internet paylaşımı her zaman çalışır.
- **Kayıt dosyası:** `C:\ProgramData\TemizSayfa\temizsayfa.log`
