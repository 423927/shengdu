package cn.shengdu.audio;

import android.accessibilityservice.AccessibilityService;
import android.accessibilityservice.AccessibilityServiceInfo;
import android.content.Intent;
import android.graphics.*;
import android.graphics.drawable.GradientDrawable;
import android.os.Handler;
import android.os.Looper;
import android.view.*;
import android.widget.*;
import android.view.accessibility.AccessibilityEvent;

/** Opt-in shortcut for devices that give local players priority over remote sessions. */
public final class VolumeKeys extends AccessibilityService {
    private static volatile VolumeKeys enabled;
    private final Handler main=new Handler(Looper.getMainLooper());
    private LinearLayout indicator;
    private TextView value;
    private ProgressBar meter;
    private final Runnable remove=this::hide;
    private int dp(int n){return Math.round(getResources().getDisplayMetrics().density*n);}
    private void hide(){
        main.removeCallbacks(remove);
        if(indicator==null)return;
        try{getSystemService(WindowManager.class).removeViewImmediate(indicator);}catch(RuntimeException ignored){}
        indicator=null;value=null;meter=null;
    }
    // A short non-interactive level indicator, shown only after a volume key press.
    static boolean display(){
        VolumeKeys s=enabled;
        if(s==null || !VolumeControl.connected)return false;
        try{s.showLevel();return true;}catch(RuntimeException unavailable){s.hide();return false;}
    }
    private void showLevel(){
        if(indicator==null){
            indicator=new LinearLayout(this);indicator.setOrientation(LinearLayout.HORIZONTAL);
            indicator.setGravity(Gravity.CENTER_VERTICAL);indicator.setPadding(dp(13),0,dp(15),0);
            GradientDrawable d=new GradientDrawable();d.setColor(0xfaf9fbff);d.setCornerRadius(dp(24));
            d.setStroke(Math.max(1,dp(1)),0xffd4e4fc);indicator.setBackground(d);
            indicator.setElevation(dp(4));
            ImageView icon=new ImageView(this);icon.setImageResource(R.drawable.brand);
            indicator.addView(icon,new LinearLayout.LayoutParams(dp(22),dp(22)));
            meter=new ProgressBar(this,null,android.R.attr.progressBarStyleHorizontal);
            meter.setMax(100);meter.setIndeterminate(false);
            meter.setProgressTintList(android.content.res.ColorStateList.valueOf(0xff1764ed));
            meter.setProgressBackgroundTintList(android.content.res.ColorStateList.valueOf(0xffd9e5f7));
            LinearLayout.LayoutParams p=new LinearLayout.LayoutParams(dp(89),dp(12));
            p.leftMargin=dp(11);p.rightMargin=dp(6);indicator.addView(meter,p);
            value=new TextView(this);value.setTextColor(0xff162237);value.setTextSize(14);
            value.setMinWidth(dp(41));value.setGravity(Gravity.END|Gravity.CENTER_VERTICAL);
            value.setTypeface(Typeface.create("sans-serif-medium",Typeface.NORMAL));
            indicator.addView(value,new LinearLayout.LayoutParams(-2,-2));
            WindowManager.LayoutParams w=new WindowManager.LayoutParams(-2,dp(46),
                WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY,
                WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE|WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE,
                PixelFormat.TRANSLUCENT);
            w.gravity=Gravity.TOP|Gravity.CENTER_HORIZONTAL;w.y=dp(38);
            if(android.os.Build.VERSION.SDK_INT>=30){
                WindowInsets in=getSystemService(WindowManager.class).getCurrentWindowMetrics().getWindowInsets();
                w.y=Math.max(w.y,dp(9)+in.getInsetsIgnoringVisibility(WindowInsets.Type.statusBars()|WindowInsets.Type.displayCutout()).top);
            }
            w.setTitle("声渡音量");
            getSystemService(WindowManager.class).addView(indicator,w);
        }
        int level=VolumeControl.level;
        value.setText(level+"%");meter.setProgress(level);
        main.removeCallbacks(remove);main.postDelayed(remove,1150);
    }
    static boolean running(){return enabled!=null;}
    static void refresh(){
        VolumeKeys s=enabled;
        if(s==null)return;
        if(!VolumeControl.connected)s.hide();
        try{
            AccessibilityServiceInfo info=s.getServiceInfo();
            if(info==null)return;
            int flag=AccessibilityServiceInfo.FLAG_REQUEST_FILTER_KEY_EVENTS;
            int wanted=VolumeControl.connected ? info.flags|flag : info.flags&~flag;
            if(wanted!=info.flags){info.flags=wanted;s.setServiceInfo(info);}
        }catch(RuntimeException ignored){}
    }
    @Override protected void onServiceConnected(){enabled=this;refresh();}
    private void release(){
        hide();
        if(enabled==this){
            enabled=null;
            StreamService owner=StreamService.instance;
            if(owner!=null && owner.sound!=null)owner.sound.releaseKey();
        }
    }
    @Override public boolean onUnbind(Intent intent){release();return super.onUnbind(intent);}
    @Override public void onDestroy(){release();super.onDestroy();}
    @Override protected boolean onKeyEvent(KeyEvent event){return VolumeControl.handle(event,true);}
    @Override public void onAccessibilityEvent(AccessibilityEvent e){}
    @Override public void onInterrupt(){hide();}
}
