# Alarm sunucusu (isteğe bağlı, ücretsiz)

Temiz Sayfa kapatılırsa kendi kendine haber veremez. Alarm sunucusu her cihazdan düzenli "buradayım" sinyali alır. Sinyal kesilirse arkadaşına yazar, cihaz geri gelince de ne olduğunu (uyku mu, yeniden başlatma mı, kapatma mı) tahmin edip söyler.

Sunucu **senin** ücretsiz Cloudflare hesabında çalışır. **Hiçbir gizli değer girmen gerekmez:** Temiz Sayfa ilk bağlandığında gerekli bilgileri sunucuya kendisi bildirir.

## Kurulum (yaklaşık 5 dakika)

1. [dash.cloudflare.com](https://dash.cloudflare.com) adresinden ücretsiz hesap aç (kart gerekmez).
2. **Veri deposu:** Storage & databases > **Workers KV** > **Create** > adı: `temiz-sayfa` > Create.
3. **Sunucu:** Compute (Workers) > **Workers & Pages** > **Create** > **Start with Hello World!** > adı: `temiz-sayfa-alarm` > **Deploy**.
4. **Kod:** **Edit code** > içindekileri sil > bu depodaki [`worker/worker.js`](../worker/worker.js) dosyasının tamamını yapıştır > **Deploy**.
5. **Depoyu bağla:** Worker > **Settings** > **Bindings** > **Add** > **KV namespace** > Variable name: `KV` (tam olarak böyle) > namespace: `temiz-sayfa` > kaydet.
6. **Zamanlayıcı:** **Settings** > **Trigger Events** > **Add** > **Cron Triggers** > `*/10 * * * *` > kaydet.
7. **Adres:** Worker sayfasındaki `https://temiz-sayfa-alarm.XXXX.workers.dev` adresini kopyala. Tarayıcıda açınca "Temiz Sayfa alarm sunucusu çalışıyor." yazmalı.
8. **Bağla:** Bu adresi Temiz Sayfa'ya gir (kurulumda ya da Windows'ta simge > **Alarm sunucusu bağla**). Arkadaşına "alarm sunucusu bağlandı" mesajı gider.

> **Önemli:** Sunucuya **ilk bağlanan kurulum** onu sahiplenir. Bu yüzden kurduktan hemen sonra bağla. Sonradan eklenen cihazlar (ör. telefon) ancak **aynı Telegram botunu** kullanıyorsa kabul edilir.

Komut satırı kullanıyorsan `worker/` klasöründe `npx wrangler deploy` da yeterlidir (KV deposu ve zamanlayıcı `wrangler.toml` ile otomatik kurulur).

## Ne zaman haber verir?

- Bilgisayar açıkken **45 dakika**, telefonda **6 saat** sinyal gelmezse (telefonlar uykuda sinyali geciktirebildiği için süre uzun).
- Cihaz geri gelince ne olduğunu söyler.
- Düzgün kapatılmış bir bilgisayar **48 saat** açılmazsa küçük bir bilgi mesajı atar.

Ücretsiz Cloudflare planının sınırları birkaç cihaz için fazlasıyla yeterlidir.
