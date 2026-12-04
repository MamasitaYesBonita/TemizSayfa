package org.temizsayfa.app;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

/** Telefon açıldığında DNS filtresini başlatır. */
public class BootReceiver extends BroadcastReceiver {
    @Override
    public void onReceive(Context c, Intent intent) {
        Core.init(c);
        PendingResult pr = goAsync();
        Net.bg.execute(() -> {
            try { Core.ensureVpn(c); } finally { pr.finish(); }
        });
    }
}
