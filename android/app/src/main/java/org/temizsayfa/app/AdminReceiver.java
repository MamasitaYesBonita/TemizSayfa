package org.temizsayfa.app;

import android.app.admin.DeviceAdminReceiver;
import android.content.Context;
import android.content.Intent;

/** Cihaz yöneticisi: etkinken Temiz Sayfa kaldırılamaz. */
public class AdminReceiver extends DeviceAdminReceiver {
    @Override
    public CharSequence onDisableRequested(Context c, Intent intent) {
        return "Temiz Sayfa'ı devre dışı bırakmak için arkadaşının onayı gerekir. Bu işlem arkadaşına bildirilecek.";
    }

    @Override
    public void onDisabled(Context c, Intent intent) {
        if (Store.active(c) && !Store.uninstalled(c) && Store.suspendUntil(c) < System.currentTimeMillis())
            Net.alert(c, "admin", "Telefonda Temiz Sayfa'ın cihaz yöneticisi yetkisi kaldırıldı.");
    }
}
