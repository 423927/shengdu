package cn.shengdu.audio;

import android.Manifest;
import android.app.*;
import android.content.*;
import android.content.pm.PackageManager;
import android.content.res.Configuration;
import android.content.res.ColorStateList;
import android.graphics.*;
import android.graphics.drawable.*;
import android.os.*;
import android.provider.Settings;
import android.util.TypedValue;
import android.view.*;
import android.view.accessibility.AccessibilityNodeInfo;
import android.view.animation.DecelerateInterpolator;
import android.widget.*;

public final class MainActivity extends CaptureActivity {
    private static final int INK=0xff162237, SUB=0xff52647b, BLUE=0xff1261e6, MUTED=0xff61718a;
    private static final int NOTIFY=19;
    private final Handler main=new Handler(Looper.getMainLooper());
    static volatile boolean visible;
    private LinearLayout body,top,layout,volumeRow;
    private SeekBar volume;
    private TextView percent,volumeName;
    private boolean sliding;
    private int lastVolume=-1;
    private ScrollView root;
    private boolean wide,compact;
    private Dialog sheet;
    private DevicesView devices;
    private TextView action,other,small,title,subtitle,hint;
    private int rendered=111;
    private String old="",address="";
    private long lastNet;
    private float d;
    private int dp(float n){return Math.round(n*d);}
    private TextView label(String text,int size,int color,boolean strong){
        TextView t=new TextView(this);t.setText(text);t.setTextColor(color);t.setGravity(Gravity.CENTER);
        t.setTextSize(TypedValue.COMPLEX_UNIT_SP,size);t.setIncludeFontPadding(false);
        t.setTypeface(Typeface.create(strong?"sans-serif-medium":"sans-serif",Typeface.NORMAL));
        return t;
    }
    private GradientDrawable shape(int color,int r){
        GradientDrawable shape=new GradientDrawable();shape.setColor(color);shape.setCornerRadius(dp(r));return shape;
    }
    private void touch(TextView t,int color,int radius){
        t.setBackground(new RippleDrawable(ColorStateList.valueOf(0x18264395),shape(color,radius),null));
        t.setFocusable(true);t.setGravity(Gravity.CENTER);t.setClickable(true);
        t.setAccessibilityDelegate(new View.AccessibilityDelegate(){
            @Override public void onInitializeAccessibilityNodeInfo(View v,AccessibilityNodeInfo info){
                super.onInitializeAccessibilityNodeInfo(v,info);info.setClassName(Button.class.getName());
            }
        });
    }
    private void add(View item,int height,int gap){
        LinearLayout.LayoutParams p=new LinearLayout.LayoutParams(-1,height<0?height:dp(height));p.topMargin=dp(gap);layout.addView(item,p);
    }
    private void space(float weight){body.addView(new Space(this),new LinearLayout.LayoutParams(-1,dp(4),weight));}
    private class MenuButton extends View{
        private final Paint pen=new Paint(Paint.ANTI_ALIAS_FLAG);
        MenuButton(){
            super(MainActivity.this);setContentDescription("更多设置与帮助");setFocusable(true);setClickable(true);
            setBackground(new RippleDrawable(ColorStateList.valueOf(0x160e3884),null,shape(Color.WHITE,24)));
            setOnClickListener(v->help());
        }
        @Override protected void onDraw(Canvas c){
            super.onDraw(c);c.save();c.scale(d,d);pen.setStyle(Paint.Style.FILL);pen.setColor(0xdfffffff);c.drawCircle(24,24,19,pen);
            pen.setStyle(Paint.Style.STROKE);pen.setStrokeWidth(.7f);pen.setColor(0xffdfe7f2);c.drawCircle(24,24,19,pen);
            pen.setStyle(Paint.Style.FILL);pen.setColor(0xff30435e);for(int i=-1;i<=1;i++)c.drawCircle(24+i*6.5f,24,1.65f,pen);
            c.restore();
        }
    }
    @Override public void onCreate(Bundle saved){
        super.onCreate(saved);
        d=getResources().getDisplayMetrics().density;
        if(Build.VERSION.SDK_INT>=30)getWindow().setDecorFitsSystemWindows(false);
        root=new ScrollView(this);root.setFillViewport(true);root.setVerticalScrollBarEnabled(false);
        root.setBackground(new GradientDrawable(GradientDrawable.Orientation.TOP_BOTTOM,
            new int[]{0xfff9fbff,0xfff0f6ff,0xfffbfcff}));
        if(Build.VERSION.SDK_INT>=30)root.setOnApplyWindowInsetsListener((v,in)->{
            Insets pad=in.getInsets(WindowInsets.Type.systemBars()|WindowInsets.Type.displayCutout());
            v.setPadding(pad.left,pad.top,pad.right,pad.bottom);return in;
        });
        FrameLayout container=new FrameLayout(this);root.addView(container,new ScrollView.LayoutParams(-1,-2));
        body=new LinearLayout(this);body.setOrientation(LinearLayout.VERTICAL);
        body.setGravity(Gravity.CENTER_HORIZONTAL);
        container.addView(body,new FrameLayout.LayoutParams(-1,-1,Gravity.CENTER_HORIZONTAL));
        top=new LinearLayout(this);top.setGravity(Gravity.CENTER_VERTICAL);
        ImageView logo=new ImageView(this);logo.setImageResource(R.drawable.brand);
        top.addView(logo,new LinearLayout.LayoutParams(dp(31),dp(31)));
        TextView brand=label("声渡",20,INK,true);brand.setTypeface(Typeface.DEFAULT_BOLD);brand.setGravity(Gravity.CENTER_VERTICAL);
        brand.setPadding(dp(10),0,0,0);top.addView(brand,new LinearLayout.LayoutParams(0,-1,1));
        top.addView(new MenuButton(),new LinearLayout.LayoutParams(dp(48),dp(48)));
        devices=new DevicesView(this);
        title=label("",27,INK,true);title.setTypeface(Typeface.DEFAULT_BOLD);title.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        subtitle=label("",15,SUB,false);subtitle.setLineSpacing(dp(4),1f);
        hint=label("",13,BLUE,false);hint.setTextIsSelectable(true);hint.setGravity(Gravity.CENTER);
        action=label("开始串流",17,Color.WHITE,true);action.setOnClickListener(v->act());
        action.setPadding(dp(8),dp(12),dp(8),dp(12));
        other=label("拒绝连接",16,BLUE,true);touch(other,Color.TRANSPARENT,24);
        other.setOnClickListener(v->{if(StreamService.instance!=null)StreamService.instance.confirm(false);});
        small=label("",13,MUTED,false);small.setLineSpacing(dp(4),1f);small.setMinHeight(dp(24));
        volumeRow=new LinearLayout(this);
        volumeRow.setGravity(Gravity.CENTER_VERTICAL);
        volumeRow.setPadding(dp(15),dp(2),dp(15),dp(2));
        GradientDrawable field=shape(0xdfffffff,24);field.setStroke(Math.max(1,dp(.6f)),0xffdce7f8);
        volumeRow.setBackground(field);
        volumeName=label("电脑音量",14,INK,true);
        volumeRow.addView(volumeName,new LinearLayout.LayoutParams(-2,-2));
        volume=new SeekBar(this);volume.setMax(100);volume.setProgressTintList(ColorStateList.valueOf(BLUE));
        volume.setThumbTintList(ColorStateList.valueOf(BLUE));
        volume.setProgressBackgroundTintList(ColorStateList.valueOf(0xffd9e5f7));
        volume.setPadding(dp(17),0,dp(17),0);
        volumeRow.addView(volume,new LinearLayout.LayoutParams(0,dp(48),1));
        percent=label("",14,BLUE,true);percent.setGravity(Gravity.END|Gravity.CENTER_VERTICAL);
        percent.setMinWidth(dp(40));percent.setSingleLine(true);
        volumeRow.addView(percent,new LinearLayout.LayoutParams(-2,-2));
        volume.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener(){
            public void onStartTrackingTouch(SeekBar bar){sliding=true;}
            public void onStopTrackingTouch(SeekBar bar){sliding=false;lastVolume=-1;syncVolume();}
            public void onProgressChanged(SeekBar bar,int value,boolean fromUser){
                if(!fromUser)return;
                StreamService owner=StreamService.instance;
                if(owner!=null)owner.changeLevel(value);
                percent.setText(value+"%");
            }
        });
        setContentView(root);size();
    }
    private void size(){
        Configuration cfg=getResources().getConfiguration();
        int w=cfg.screenWidthDp,h=cfg.screenHeightDp;
        wide=w>=500 && w>h;
        compact=wide?h<375:h<660;
        for(View item:new View[]{top,devices,title,subtitle,hint,volumeRow,action,other,small})
            if(item.getParent() instanceof ViewGroup)((ViewGroup)item.getParent()).removeView(item);
        body.removeAllViews();layout=body;
        FrameLayout.LayoutParams p=(FrameLayout.LayoutParams)body.getLayoutParams();
        int max=wide?840:468;p.width=w>max?dp(max):-1;body.setLayoutParams(p);
        int side=w<360?20:26;
        body.setPadding(dp(side),dp(wide?3:11),dp(side),dp(wide?8:23));
        add(top,wide?48:54,0);
        if(wide){
            LinearLayout columns=new LinearLayout(this);columns.setGravity(Gravity.CENTER_VERTICAL);
            body.addView(columns,new LinearLayout.LayoutParams(-1,-2,1));
            columns.addView(devices,new LinearLayout.LayoutParams(0,dp(Math.min(270,Math.max(125,h-115))),.46f));
            layout=new LinearLayout(this);layout.setOrientation(LinearLayout.VERTICAL);
            layout.setGravity(Gravity.CENTER_VERTICAL);layout.setPadding(dp(18),dp(5),dp(3),dp(10));
            columns.addView(layout,new LinearLayout.LayoutParams(0,-2,.54f));
        }else{
            space(.68f);add(devices,(int)Math.min(282,Math.max(135,h*.321)),6);
        }
        subtitle.setTextSize(TypedValue.COMPLEX_UNIT_SP,wide||w<350?14:15);
        add(title,-2,wide?0:23);add(subtitle,-2,wide?8:13);add(hint,-2,wide?7:15);
        if(!wide)space(1.12f);
        add(volumeRow,-2,wide?9:17);
        action.setMinHeight(dp(wide?49:56));
        add(action,-2,wide?15:20);add(other,48,wide?0:6);add(small,-2,wide?7:14);
        rendered=111;render(StreamService.status);
        root.post(()->root.scrollTo(0,0));
    }
    @Override public void onConfigurationChanged(Configuration config){
        super.onConfigurationChanged(config);
        if(sheet!=null)sheet.dismiss();size();
    }
    private final Runnable update=new Runnable(){
        @Override public void run(){
            int s=StreamService.status;long now=SystemClock.elapsedRealtime();
            if(s!=StreamService.IDLE && now-lastNet>3500) {
                lastNet=now;Link.worker("NetworkInfo",()->{String a=Network.display();main.post(()->address=a);});
            }
            String details=StreamService.message+StreamService.code+StreamService.remote+address+asking+StreamService.paired(MainActivity.this)
                +VolumeControl.linked+VolumeControl.silent+VolumeControl.only(MainActivity.this)+VolumeKeys.running();
            if(rendered!=s || !details.equals(old)){
                boolean animate=rendered!=111 && rendered!=s;
                old=details;rendered=s;render(s);
                if(animate && android.animation.ValueAnimator.areAnimatorsEnabled()){
                    title.animate().cancel();title.setAlpha(.5f);title.setTranslationY(dp(5));
                    title.animate().alpha(1).translationY(0).setInterpolator(new DecelerateInterpolator()).setDuration(190).start();
                }
            }
            if(s>0)syncVolume();
            devices.update(s,StreamService.peak);
            main.postDelayed(this,s==StreamService.IDLE||s==StreamService.PAIR||s==Link.PAUSE?230:75);
        }
    };
    @Override public void onResume(){
        super.onResume();StreamTile.refresh(this);visible=true;rendered=111;main.removeCallbacks(update);update.run();
        if(!asking && StreamService.status==StreamService.IDLE && VolumeControl.recover(this,false)>0 && (sheet==null || !sheet.isShowing())){
            new AlertDialog.Builder(this).setTitle("恢复手机媒体音量？")
                .setMessage("上次串流意外结束，手机仍处于静音状态。")
                .setNegativeButton("保持静音",(a,w)->VolumeControl.dismissRecovery(this))
                .setPositiveButton("恢复",(a,w)->VolumeControl.recover(this,true)).show();
        }
    }
    @Override public void onPause(){
        visible=false;main.removeCallbacks(update);
        StreamService s=StreamService.instance;if(s!=null && s.sound!=null)s.sound.leftActivity();
        super.onPause();
    }
    @Override public boolean dispatchKeyEvent(KeyEvent e){
        if(VolumeControl.handle(e,false)){syncVolume();return true;}
        return super.dispatchKeyEvent(e);
    }
    private void syncVolume(){
        int current=VolumeControl.level;
        if(sliding || current==lastVolume)return;
        lastVolume=current;volume.setProgress(current);percent.setText(current+"%");
    }
    private void render(int s){
        boolean idle=s==StreamService.IDLE, pair=s==StreamService.PAIR;
        boolean paired=StreamService.paired(this);
        other.setVisibility(pair?View.VISIBLE:View.GONE);
        volumeRow.setVisibility(s>0?View.VISIBLE:View.GONE);
        if(!wide){
            int h=getResources().getConfiguration().screenHeightDp;
            int height=dp((int)Math.min(282,Math.max(115,h*(compact&&s>0?.235:.321))));
            ViewGroup.LayoutParams params=devices.getLayoutParams();
            if(params.height!=height){params.height=height;devices.setLayoutParams(params);}
        }
        subtitle.setTextColor(SUB);
        if(s>0){
            volumeName.setText(VolumeControl.linked?"电脑音量":"发送音量");
            volume.setContentDescription(volumeName.getText());syncVolume();
        }else sliding=false;
        action.setEnabled(!asking);action.setAlpha(asking?.62f:1);
        touch(action,idle||pair?BLUE:0xffe3eeff,28);
        action.setTextColor(idle||pair?Color.WHITE:0xff125acb);
        action.setText(asking?"等待授权…":idle?"开始串流":pair?"允许连接":"停止串流");
        action.setContentDescription(action.getText());
        small.setVisibility(pair?View.GONE:View.VISIBLE);
        hint.setText("");title.setTextSize(TypedValue.COMPLEX_UNIT_SP,pair?(wide?30:36):(wide?24:27));
        title.setLetterSpacing(pair?.07f:0);
        if(idle){
            title.setText("串流到电脑");subtitle.setText(paired?"打开电脑端，开始后会自动连接":"电脑连手机热点，或连接同一 Wi-Fi");
            small.setText(StreamService.message.isEmpty()?"仅传应用声音，不录麦克风和画面":StreamService.message);
        }else if(pair){
            String digits=StreamService.code;
            if(digits.length()==6)digits=digits.substring(0,3)+" "+digits.substring(3);
            title.setText(digits);subtitle.setText("请核对电脑上的配对码，一致后再允许");
            hint.setText("电脑  "+StreamService.remote);
        }else if(s==0 || s==StreamService.STARTING){
            title.setText(s==0?"等待电脑连接":"正在准备");
            subtitle.setText("请在电脑上打开「声渡」");
            if(s==0 && !address.isEmpty())hint.setText("手机地址   "+address);
            small.setText(VolumeControl.silent?"正在重连，手机暂时静音":"连接成功后才会采集声音");
        }else{
            boolean pause=s==Link.PAUSE;
            title.setText(pause?"串流已暂停":"正在串流");
            subtitle.setText(pause?"在电脑上继续播放即可恢复":"48 kHz   ·   立体声   ·   "+(s==Link.UDP?"实时传输":"兼容传输"));
            hint.setText(VolumeControl.silent?"仅在电脑播放":VolumeControl.only(this)?"请确认手机媒体音量已静音":"手机和电脑同时播放");
            if(compact){subtitle.setText(hint.getText());subtitle.setTextColor(BLUE);hint.setText("");}
            small.setText(pause?"已暂停采集，连接仍然保留":VolumeKeys.running()?"在其他应用中也可用音量键调节":"可用手机音量键调节串流声音");
            if(wide && compact && VolumeKeys.running())small.setVisibility(View.GONE);
        }
        hint.setVisibility(hint.getText().length()==0?View.GONE:View.VISIBLE);
        boolean offer=s>0 && !VolumeKeys.running();
        if(offer){
            small.setText("在其他应用中使用音量键  ›");
            small.setOnClickListener(v->backgroundKeys());
        }else small.setOnClickListener(null);
        small.setClickable(offer);small.setFocusable(offer);
        small.setTextColor(offer?BLUE:idle&&!StreamService.message.isEmpty()?0xff9c431a:MUTED);
        small.setMinHeight(dp(offer&&!wide?44:24));
    }

    private void act(){
        if(asking)return;
        int state=StreamService.status;
        if(state==StreamService.PAIR){if(StreamService.instance!=null)StreamService.instance.confirm(true);return;}
        if(state!=StreamService.IDLE){
            if(StreamService.instance!=null)StreamService.instance.finishStream("");return;
        }
        beginCapture();
    }

    private Dialog panel(LinearLayout content,String heading){
        if(sheet!=null)sheet.dismiss();
        final Dialog box=new Dialog(this);sheet=box;box.requestWindowFeature(Window.FEATURE_NO_TITLE);
        box.setOnKeyListener((dialog,code,event)->VolumeControl.handle(event,false));
        ScrollView scroll=new ScrollView(this);scroll.setVerticalScrollBarEnabled(false);
        scroll.setBackground(shape(0xfffbfdff,26));scroll.setClipToOutline(true);
        content.setOrientation(LinearLayout.VERTICAL);content.setPadding(dp(11),dp(12),dp(11),dp(14));
        scroll.addView(content,new ScrollView.LayoutParams(-1,-2));
        LinearLayout headingRow=new LinearLayout(this);headingRow.setGravity(Gravity.CENTER_VERTICAL);
        TextView name=label(heading,18,INK,true);name.setTypeface(Typeface.DEFAULT_BOLD);
        name.setGravity(Gravity.START|Gravity.CENTER_VERTICAL);name.setPadding(dp(13),0,0,0);
        headingRow.addView(name,new LinearLayout.LayoutParams(0,-2,1));
        TextView close=label("×",24,SUB,false);touch(close,Color.TRANSPARENT,24);
        close.setContentDescription("关闭");close.setOnClickListener(v->box.dismiss());
        headingRow.addView(close,new LinearLayout.LayoutParams(dp(48),dp(48)));
        content.addView(headingRow,new LinearLayout.LayoutParams(-1,-2));
        box.setContentView(scroll);box.setCanceledOnTouchOutside(true);
        Window window=box.getWindow();window.setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
        window.setDimAmount(.20f);window.setGravity(wide?Gravity.CENTER:Gravity.BOTTOM);
        WindowManager.LayoutParams attrs=window.getAttributes();attrs.y=wide?0:dp(14);window.setAttributes(attrs);
        window.setLayout(Math.min(dp(432),getResources().getDisplayMetrics().widthPixels-dp(28)),WindowManager.LayoutParams.WRAP_CONTENT);
        return box;
    }
    private void help(){
        String[] choices={"连接与权限","电脑没有声音","通知栏控制","忘记已配对的电脑",
            "仅在电脑播放","后台音量键","添加到控制中心"};
        LinearLayout items=new LinearLayout(this);Dialog box=panel(items,"设置与帮助");
        Switch only=new Switch(this);only.setText(choices[4]);only.setTextSize(16);only.setTextColor(INK);
        only.setMinHeight(dp(54));only.setPadding(dp(14),dp(10),dp(14),dp(10));only.setChecked(VolumeControl.only(this));
        only.setOnCheckedChangeListener((v,b)->VolumeControl.only(this,b));
        items.addView(only,new LinearLayout.LayoutParams(-1,-2));
        for(int i:new int[]{6,5,2,0,1,3}){
            if(i==3 && !StreamService.paired(this))continue;
            final int n=i;
            String description=i==5?choices[i]+(VolumeKeys.running()?"   ·   已开启":"   ›"):choices[i];
            TextView row=label(description,16,i==3?0xffb43737:INK,false);
            touch(row,Color.TRANSPARENT,15);row.setGravity(Gravity.START|Gravity.CENTER_VERTICAL);
            row.setPadding(dp(14),dp(12),dp(14),dp(12));row.setMinHeight(dp(54));
            row.setOnClickListener(v->{box.dismiss();select(choices,n);});
            items.addView(row,new LinearLayout.LayoutParams(-1,-2));
        }
        TextView ver=label("声渡  1.2",12,MUTED,false);ver.setPadding(0,dp(12),0,dp(5));items.addView(ver);
        box.show();
    }
    private void select(String[] choices,int n){
            if(n==0)explain(choices[n],"手机开启热点，电脑连接这个热点。也可以让两端加入同一 Wi-Fi。打开电脑端，手机点「开始串流」，允许录音和系统共享。首次请对照配对码。\n\n想要快速启动，可将「声渡」添加到控制中心，或长按桌面图标选择「开始或停止串流」。\n\n只读取允许内录的应用声音，不申请摄像头，不传图像。Android 可能在锁屏或切换录屏时结束共享。");
            if(n==1)explain(choices[n],"请播放普通视频，检查电脑默认输出和声渡音量。某些系统会连同内录一起静音。可暂时关闭「仅在电脑播放」，保留一格手机媒体音量试试。\n\n通话、受保护内容及禁止内录的应用无法正常传送。请先停止其他正在采集音频的应用。");
            if(n==5)backgroundKeys();
            if(n==6)addTile();
            if(n==2){
                if(Build.VERSION.SDK_INT>=33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS)!=PackageManager.PERMISSION_GRANTED && !getSharedPreferences("ui",0).getBoolean("notify",false)){
                    getSharedPreferences("ui",0).edit().putBoolean("notify",true).apply();
                    requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS},NOTIFY);
                }else startActivity(new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE,getPackageName()));
            }
            if(n==3) {
                if(!StreamService.paired(this)){explain("尚未配对","首次连接时，在手机上核对两端的配对码即可。");return;}
                new AlertDialog.Builder(this).setTitle("忘记电脑？").setMessage("串流将停止，下次连接时需重新确认。")
                  .setNegativeButton("取消",null).setPositiveButton("忘记",(a,w)->{
                      if(StreamService.instance!=null)StreamService.instance.finishStream("");
                      getSharedPreferences(StreamService.PREFS,0).edit().remove(StreamService.TRUST).apply();
                      StreamService.message="已解除配对";
                  }).show();
            }
    }
    private void addTile(){
        if(Build.VERSION.SDK_INT>=33){
            try{
                StatusBarManager bar=getSystemService(StatusBarManager.class);
                bar.requestAddTileService(new ComponentName(this,StreamTile.class),
                    "声渡",Icon.createWithResource(this,R.drawable.notice),getMainExecutor(),result->{
                        if(isFinishing()||isDestroyed())return;
                        if(result==StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_ADDED){
                            StreamTile.refresh(this);
                            Toast.makeText(this,"下拉控制中心，点「声渡」开始或停止串流",Toast.LENGTH_LONG).show();
                        }else if(result==StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_ALREADY_ADDED){
                            StreamTile.refresh(this);
                            explain("控制中心已添加声渡","下拉控制中心，点「声渡」开始或停止串流。找不到时可向左翻页。\n\n如果开关变灰，点「编辑」移除后重新添加。也可以长按桌面的声渡图标，选「开始或停止串流」。");
                        }else if(result==StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_NOT_ADDED){
                            Toast.makeText(this,"也可下拉控制中心，点「编辑」手动添加声渡",Toast.LENGTH_LONG).show();
                        }else tileHelp();
                    });
                return;
            }catch(RuntimeException ignored){}
        }
        tileHelp();
    }
    private void tileHelp(){
        explain("添加到控制中心","从屏幕顶部下拉，点「编辑」，找到「声渡」并拖到常用开关里。\n\n点「声渡」，确认系统共享后开始串流。再点一次即可停止。\n\n也可以长按桌面的声渡图标，选「开始或停止串流」。");
    }
    private void backgroundKeys(){
        new AlertDialog.Builder(this).setTitle("后台音量键")
          .setMessage("通常直接按手机音量键就能调节声渡音量。如果切到视频或游戏后按键失效，可在无障碍设置里开启「声渡 · 后台音量键」。\n\n连接时系统会转交按键事件。声渡只处理音量加减并短暂显示音量，不读取屏幕，不保存或发送按键记录。断开后交还系统。不开启也能用应用内的音量条。")
          .setNegativeButton("取消",null).setPositiveButton("去设置",(a,w)->{
              try{startActivity(new Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS));}
              catch(Exception ex){explain("后台音量键","请打开系统设置，搜索无障碍，找到「声渡 · 后台音量键」。");}
          }).show();
    }
    private void explain(String title,String text){
        LinearLayout items=new LinearLayout(this);Dialog box=panel(items,title);
        TextView t=label(text,15,SUB,false);t.setGravity(Gravity.START);
        t.setLineSpacing(dp(6),1);t.setPadding(dp(13),dp(8),dp(13),dp(20));items.addView(t);
        TextView ok=label("知道了",16,BLUE,true);touch(ok,0xffeaf2ff,24);
        ok.setOnClickListener(v->box.dismiss());items.addView(ok,new LinearLayout.LayoutParams(-1,dp(48)));box.show();
    }
    @Override protected void onDestroy(){if(sheet!=null)sheet.dismiss();super.onDestroy();}
}
