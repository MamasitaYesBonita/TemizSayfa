package org.temizsayfa.app;

import android.app.Activity;
import android.graphics.Color;
import android.graphics.Typeface;
import android.text.InputType;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

/** Kodla kurulan basit arayüz yardımcıları. */
final class Ui {
    static final int BLUE = Color.rgb(29, 78, 216);

    final Activity a;
    final LinearLayout box;

    Ui(Activity a) {
        this.a = a;
        ScrollView sv = new ScrollView(a);
        box = new LinearLayout(a);
        box.setOrientation(LinearLayout.VERTICAL);
        int p = dp(22);
        box.setPadding(p, dp(36), p, p);
        sv.addView(box);
        a.setContentView(sv);
    }

    int dp(int v) { return (int) (v * a.getResources().getDisplayMetrics().density); }

    void clear() { box.removeAllViews(); }

    void logo() {
        android.widget.ImageView iv = new android.widget.ImageView(a);
        iv.setImageResource(R.drawable.ic_logo);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(dp(72), dp(72));
        lp.bottomMargin = dp(10);
        iv.setLayoutParams(lp);
        box.addView(iv);
    }

    TextView title(String t) {
        TextView v = text(t);
        v.setTextSize(24);
        v.setTypeface(Typeface.DEFAULT_BOLD);
        v.setTextColor(BLUE);
        return v;
    }

    TextView heading(String t) {
        TextView v = text(t);
        v.setTextSize(18);
        v.setTypeface(Typeface.DEFAULT_BOLD);
        ((LinearLayout.LayoutParams) v.getLayoutParams()).topMargin = dp(14);
        return v;
    }

    TextView text(String t) {
        TextView v = new TextView(a);
        v.setText(t);
        v.setTextSize(16);
        v.setTextColor(Color.rgb(30, 30, 30));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.bottomMargin = dp(8);
        v.setLayoutParams(lp);
        box.addView(v);
        return v;
    }

    EditText edit(String hint, boolean number) {
        EditText e = new EditText(a);
        e.setHint(hint);
        e.setSingleLine(true);
        if (number) e.setInputType(InputType.TYPE_CLASS_NUMBER | InputType.TYPE_NUMBER_FLAG_SIGNED);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.bottomMargin = dp(10);
        e.setLayoutParams(lp);
        box.addView(e);
        return e;
    }

    Button button(String t, View.OnClickListener l) {
        Button b = new Button(a);
        b.setText(t);
        b.setAllCaps(false);
        b.setGravity(Gravity.CENTER);
        b.setOnClickListener(l);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.bottomMargin = dp(6);
        b.setLayoutParams(lp);
        box.addView(b);
        return b;
    }
}
