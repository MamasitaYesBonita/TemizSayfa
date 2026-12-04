<p align="center"><img src="docs/logo.png" alt="Temiz Sayfa" width="560"></p>

<p align="center"><b>Bahis ve kumar sitelerini engelleyen, anahtarı güvendiğin bir arkadaşında duran ücretsiz ve açık kaynak bir kilit.</b></p>

<p align="center"><a href="README.en.md">English</a> · <a href="../../releases/latest">İndir</a> · <a href="docs/KURULUM-WINDOWS.md">Windows kurulumu</a> · <a href="docs/KURULUM-ANDROID.md">Android kurulumu</a></p>

---

Temiz Sayfa, bahis bağımlılığıyla mücadele eden birinin kendi yazdığı bir araçtan doğdu. Amacı basit: **zor bir anda bahis sitesine ulaşmayı zorlaştırmak** ve bu kilidin anahtarını **güvendiğin bir insana** vermek.

> Zor bir an mı yaşıyorsun? Yeşilay Danışma Hattı **115** ücretsiz ve gizlidir. Bu program bir destek aracıdır; profesyonel yardımın yerini tutmaz.

## Nasıl çalışır?

- **Tarayıcıdan bağımsız engel:** Bilgisayardaki ve telefondaki tüm DNS istekleri Temiz Sayfa'dan geçer. 340.000'den fazla bilinen bahis/kumar adresi (her gün güncellenir) ve adında "bet", "bahis", "casino", "slot" gibi kelimeler geçen yeni adresler engellenir. `nobetcieczane`, `alphabet`, `betonarme` gibi masum adresler açık kalır.
- **Anahtar arkadaşında:** Kurulumda güvendiğin birine bir Telegram davet linki gönderirsin. O andan sonra:
  - Yanlış engellenen bir site için onay kodu **ona** gider.
  - Programı kaldırmak için önce bekleme süresi (24-72 saat) dolar, sonra kod yine **ona** gider.
  - Programla oynanırsa (DNS ayarı değiştirilirse, servis kapatılırsa vb.) **ona** haber gider.
  - Haftada bir "Temiz Sayfa X gündür çalışıyor ✅" mesajı **ona** gider. Gelmeyi bırakırsa bir şeylerin ters gittiğini anlar.
- **Kolay kolay kapanmaz:** Windows'ta yönetici bile servisleri durduramaz, silemez. Android'de ekran koruyucu, uygulamayı kapatmaya yarayan ayar ekranlarını kilitler.
- **Reklam engelleme (Android, isteğe bağlı):** Bahis filtresine ek olarak AdGuard DNS ile reklamları da engelleyebilir.

## Neden ücretsiz ve güvenli?

- **Senin verin sende kalır.** Merkezi bir sunucu yoktur. Mesajlar senin oluşturduğun Telegram botundan, isteğe bağlı alarm sunucusu da senin ücretsiz Cloudflare hesabından çalışır. Ayrıntılar: [Gizlilik](PRIVACY.md).
- **Açık kaynak.** Kodun tamamı burada. Yayınlanan dosyalar, GitHub Actions ile doğrudan bu koddan derlenir.

## Kurulum

| Platform | Durum | Rehber |
|---|---|---|
| Windows 10/11 | Hazır | [KURULUM-WINDOWS.md](docs/KURULUM-WINDOWS.md) |
| Android 9+ | Hazır | [KURULUM-ANDROID.md](docs/KURULUM-ANDROID.md) |
| Alarm sunucusu (isteğe bağlı) | Hazır | [ALARM-SUNUCUSU.md](docs/ALARM-SUNUCUSU.md) |
| iPhone | Yok (Apple kısıtlamaları) | Ekran Süresi şifresini arkadaşına verdirmek önerilir |

Kısaca: [Son sürümü](../../releases/latest) indir → Telegram'da @BotFather ile bir bot oluştur → kurulumda arkadaşına davet linkini gönder → bitti.

## Dürüst sınırlamalar

Kendi bilgisayarında tam yetkili biri, yeterince uğraşırsa her yazılımı aşabilir. Temiz Sayfa'nın amacı bunu **imkânsız** değil **zahmetli ve görünür** yapmak: çoğu aşma denemesi arkadaşına bildirilir.

- Windows'ta kendi şifreli tünelini kuran VPN'ler ve Tor bu sürümde engellenmez.
- Android "normal mod"da güvenli modla açılış mümkündür. Temiz Sayfa bunu bir sonraki açılışta arkadaşına bildirir.
- Android'de başka bir VPN (örneğin şirket VPN'i) açıkken sadece ekran koruyucu çalışır.
- Program şimdilik az sayıda cihazda denendi. Bir sorun görürsen lütfen [bildir](../../issues).

## Katkı

Hata bildirimleri, yanlış engellenen adresler, çeviri ve kod katkıları memnuniyetle karşılanır. Bir site yanlışlıkla engelleniyorsa ya da gözden kaçan bir bahis sitesi varsa bir [issue](../../issues) aç.

## Lisans

[MIT](LICENSE). Bahis listesi [The Block List Project](https://github.com/blocklistproject/Lists) kaynağından alınır.
