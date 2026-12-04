// Temiz Sayfa alarm sunucusu (Cloudflare Worker)
//
// Kurulum: Bu kodu bir Cloudflare Worker'a yapıştır, "KV" adıyla bir KV namespace bağla ve
// "*/10 * * * *" zamanlayıcısını ekle. Gizli değer girmen GEREKMEZ: Temiz Sayfa ilk bağlandığında
// bot tokenını ve arkadaşının numarasını sunucuya kendisi bildirir.
//
// Güvenlik: Her cihaz kendine özel rastgele bir anahtar üretir; sunucu sadece anahtarın özetini saklar.
// Sunucuya ilk bağlanan kurulum onu sahiplenir. Sonradan yeni bir cihaz (örneğin telefon) ancak aynı
// Telegram botunu kullanıyorsa eklenebilir. Bu yüzden sunucuyu kurduktan hemen sonra bağla.

const PC_SILENCE_MINUTES = 45;       // Bilgisayar açıkken bu kadar sinyal gelmezse uyarı
const PHONE_SILENCE_MINUTES = 360;   // Telefon uykuda sinyal geciktirebildiği için 6 saat
const OFFLINE_NOTICE_HOURS = 48;     // Düzgün kapatıldıktan sonra bu kadar ses çıkmazsa bilgi mesajı
const MIN_WRITE_MINUTES = 14;        // Ücretsiz KV yazma sınırını aşmamak için "buradayım" sinyalleri seyrek kaydedilir
const QUIET_EVENTS = ["shutdown", "sleep"];

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (request.method === "POST" && url.pathname === "/hb") return heartbeat(request, env);
    return new Response("Temiz Sayfa alarm sunucusu çalışıyor.", { headers: { "content-type": "text/plain; charset=utf-8" } });
  },

  async scheduled(event, env, ctx) {
    const list = await env.KV.list({ prefix: "dev:" });
    for (const k of list.keys) {
      const d = await env.KV.get(k.name, "json");
      if (!d || d.event === "uninstalled") continue;
      const mins = (Date.now() - d.last) / 60000;
      const name = d.user || "Kullanıcı";

      if (QUIET_EVENTS.includes(d.event)) {
        if (!d.offlineNotified && mins >= OFFLINE_NOTICE_HOURS * 60) {
          await tg(env, d, `ℹ️ ${name}'nin cihazı (${d.device}) ${Math.round(mins / 60)} saattir kapalı görünüyor (düzgün kapatılmıştı). ` +
            "Uzun süre kullanmıyor olabilir; merak edersen bir sor.");
          d.offlineNotified = true;
          await env.KV.put(k.name, JSON.stringify(d));
        }
        continue;
      }

      const limit = d.kind === "phone" ? PHONE_SILENCE_MINUTES : PC_SILENCE_MINUTES;
      if (!d.alerted && mins >= limit) {
        const extra = d.kind === "phone"
          ? "Olası sebepler: telefonun şarjı bitmiş ya da kapalı olabilir, uzun süre internetsiz kalmış olabilir ya da Temiz Sayfa kapatılmış olabilir."
          : "Olası sebepler: internet kesintisi, elektrik kesintisi ya da Temiz Sayfa'nın devre dışı bırakılması.";
        await tg(env, d, `🚨 Temiz Sayfa uyarısı: ${name}'nin cihazından (${d.device}) ${Math.round(mins)} dakikadır sinyal gelmiyor.\n\n` +
          extra + " Cihaz geri geldiğinde sana ne olduğunu söyleyeceğim. Merak edersen ona bir sor.");
        d.alerted = true;
        await env.KV.put(k.name, JSON.stringify(d));
      }
    }
  },
};

async function heartbeat(request, env) {
  let b;
  try { b = await request.json(); } catch { return new Response("bad", { status: 400 }); }
  if (!b || typeof b.secret !== "string" || b.secret.length < 16) return new Response("forbidden", { status: 403 });

  const key = "dev:" + (await sha256(b.secret)).slice(0, 32);
  let d = await env.KV.get(key, "json");

  if (!d) {
    // Yeni cihaz: ilk cihaz sunucuyu sahiplenir; sonrakiler aynı botu kullanmalı.
    if (!b.token || !b.chat) return new Response("missing", { status: 400 });
    const list = await env.KV.list({ prefix: "dev:" });
    if (list.keys.length > 0) {
      let shared = false;
      for (const k of list.keys) {
        const o = await env.KV.get(k.name, "json");
        if (o && o.token === b.token) { shared = true; break; }
      }
      if (!shared) return new Response("forbidden", { status: 403 });
    }
    d = { created: Date.now() };
  }

  // Bağlantı bilgisi her sinyalde güncellenir (token/arkadaş onarıldıysa sunucu da güncellenir).
  if (b.token) d.token = String(b.token);
  if (b.chat) d.chat = b.chat;
  if (b.user) d.user = String(b.user).slice(0, 60);
  d.device = String(b.pc || d.device || "Cihaz").slice(0, 60);
  d.kind = b.kind === "phone" ? "phone" : "pc";
  const name = d.user || "Kullanıcı";
  const now = Date.now();
  let mustWrite = b.event !== "alive" || d.alerted || d.offlineNotified || !d.last || now - d.last > MIN_WRITE_MINUTES * 60000;

  if (b.event === "test") {
    await tg(env, d, `✅ Temiz Sayfa alarm sunucusu ${name}'nin cihazına (${d.device}) bağlandı. ` +
      "Program devre dışı bırakılırsa sana buradan haber vereceğim.");
  } else if (d.alerted) {
    let what;
    if (d.started && b.started === d.started) {
      what = "Temiz Sayfa bu süre boyunca hiç kapanmamış; büyük ihtimalle cihaz uykudaydı ya da internet kesikti. Endişelenecek bir şey görünmüyor.";
    } else if (d.boot && Math.abs(b.boot - d.boot) > 120) {
      what = "Cihaz bu arada yeniden başlatılmış (elektrik/şarj bitmesi ya da kapatma olabilir).";
    } else {
      what = "Temiz Sayfa bu arada yeniden başlatılmış; kapatılmış olabilir.";
    }
    await tg(env, d, `🔄 ${name}'nin cihazı (${d.device}) yeniden sinyal veriyor (${Math.round((now - d.last) / 60000)} dakika sessizlikten sonra).\n${what}`);
  } else if (d.offlineNotified && b.event !== "uninstalled") {
    await tg(env, d, `🔄 ${name}'nin cihazı (${d.device}) tekrar açıldı ve Temiz Sayfa çalışıyor.`);
  }

  if (mustWrite) {
    d.last = now;
    d.event = b.event;
    d.started = b.started;
    d.boot = b.boot;
    d.alerted = false;
    d.offlineNotified = false;
    await env.KV.put(key, JSON.stringify(d));
  }
  return new Response("ok");
}

async function sha256(text) {
  const buf = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text));
  return [...new Uint8Array(buf)].map(x => x.toString(16).padStart(2, "0")).join("");
}

async function tg(env, d, text) {
  const token = env.BOT_TOKEN || d.token;
  const chat = env.CHAT_ID || d.chat;
  if (!token || !chat) return;
  await fetch(`https://api.telegram.org/bot${token}/sendMessage`, {
    method: "POST",
    headers: { "content-type": "application/json" },
    body: JSON.stringify({ chat_id: chat, text, disable_web_page_preview: true }),
  });
}
