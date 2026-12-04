package org.temizsayfa.app;

import android.app.Activity;
import android.content.Intent;
import android.os.Bundle;

/** "Temiz Sayfa engelledi" ekranı. */
public class BlockActivity extends Activity {
    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        render(getIntent());
    }

    @Override
    protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        render(intent);
    }

    void render(Intent in) {
        String kind = in.getStringExtra("kind");
        String what = in.getStringExtra("what");
        String reason = in.getStringExtra("reason");
        if (kind == null) kind = "site";
        if (what == null) what = "";

        Ui ui = new Ui(this);
        ui.logo();
        switch (kind) {
            case "app": ui.title("Bu uygulama engellendi"); break;
            case "vpn":
                ui.title("Bu uygulama engellendi");
                ui.text("FortiClient dışındaki VPN uygulamaları Temiz Sayfa çalışırken açılamaz.");
                break;
            case "settings":
                ui.title("Bu ekran kilitli");
                ui.text("Bu ayar Temiz Sayfa'ı kapatmaya yarayabileceği için kilitli. Gerçekten gerekiyorsa \"Bakım modu\" iste.");
                break;
            default: ui.title("Bu sayfa engellendi");
        }

        final String w = what;
        final String k = kind;
        if (k.equals("site"))
            ui.button("Yanlış engel mi? Erişim iste", v -> {
                startActivity(new Intent(this, MainActivity.class).putExtra("action", "unlock").putExtra("domain", w)
                        .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
                finish();
            });
        if (k.equals("settings") || k.equals("app"))
            ui.button("Bakım modu iste", v -> {
                startActivity(new Intent(this, MainActivity.class).putExtra("action", "maint").addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
                finish();
            });
        ui.button("Tamam", v -> finish());
        ui.text("");
        ui.text("Zor bir an mı? Bu his genelde 20-30 dakikada geçer. Biraz yürümek ya da birini aramak iyi gelebilir. Yeşilay 115 ücretsiz ve gizli.");
    }
}
