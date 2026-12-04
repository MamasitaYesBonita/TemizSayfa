# Gizlilik

Temiz Sayfa **hiçbir veriyi geliştiricilere göndermez.** Merkezi bir sunucu, hesap, reklam ya da analiz aracı yoktur.

## Veriler nerede durur?

| Veri | Nerede | Kim görebilir |
|---|---|---|
| Adın, bot tokenın, arkadaşının Telegram numarası | Kendi cihazında (Windows: `C:\ProgramData\TemizSayfa`, Android: uygulamanın kendi deposu) | Sadece sen |
| Arkadaşına giden mesajlar (onay kodları, uyarılar) | **Senin** oluşturduğun Telegram botu üzerinden | Sen ve arkadaşın (Telegram'ın kendi gizlilik koşulları geçerlidir) |
| Alarm sunucusu kayıtları (cihaz adı, son sinyal zamanı, bot tokenı, arkadaş numarası) | **Senin** ücretsiz Cloudflare hesabın | Sadece sen |
| Engellenen adresler | Hiçbir yere kaydedilmez ya da gönderilmez | - |

## Dış servisler

- **Şifreli DNS:** Engellenmeyen adresler Cloudflare (1.1.1.1), Google (8.8.8.8) ya da Quad9 (9.9.9.9) üzerinden çözülür. Android'de reklam engelleme açıksa AdGuard DNS kullanılır. Bu servisler, normal bir internet bağlantısında olduğu gibi hangi adresleri sorduğunu görebilir.
- **Bahis listesi:** Günde bir kez GitHub'dan ([The Block List Project](https://github.com/blocklistproject/Lists)) indirilir.
- **Telegram:** Sadece arkadaşına mesaj göndermek ve davet linkini eşleştirmek için kullanılır.
