package cn.shengdu.audio;

import android.app.*;
import android.content.*;
import android.content.pm.ServiceInfo;
import android.media.*;
import android.media.projection.*;
import android.net.wifi.WifiManager;
import android.os.*;
import android.security.keystore.*;
import android.util.Base64;
import java.io.*;
import java.math.BigInteger;
import java.net.*;
import java.security.*;
import java.security.cert.X509Certificate;
import java.security.spec.ECGenParameterSpec;
import java.util.*;
import javax.net.ssl.*;
import javax.security.auth.x500.X500Principal;

public final class StreamService extends Service implements Link.Callbacks {
    static final String PREFS="link", TRUST="paired", STOP="cn.shengdu.audio.STOP";
    static final int IDLE=-10, STARTING=-9, PAIR=-8;
    static volatile int status=IDLE, peak;
    static volatile String message="", code="", remote="";
    static volatile StreamService instance;
    private volatile MediaProjection projection;
    private volatile Link link;
    VolumeControl sound;
    private volatile boolean ending;
    private WifiManager.WifiLock wifi;
    private WifiManager.MulticastLock multicast;
    private PowerManager.WakeLock wake;
    private final Handler main=new Handler(Looper.getMainLooper());
    private static final String ALIAS="ShengDuIdentity1";
    private final MediaProjection.Callback ended=new MediaProjection.Callback(){
        @Override public void onStop(){finishStream("系统已结束共享，点下方按钮可重新开始");}
    };
    static boolean paired(Context ctx){return ctx.getSharedPreferences(PREFS,0).contains(TRUST);}
    @Override public IBinder onBind(Intent i){return null;}
    @Override public void onCreate() {
        super.onCreate(); sound=new VolumeControl(this); instance=this;
        NotificationChannel channel=new NotificationChannel("playback","声音串流",NotificationManager.IMPORTANCE_LOW);
        channel.setShowBadge(false);
        getSystemService(NotificationManager.class).createNotificationChannel(channel);
    }
    private Notification notice(String info) {
        int flags=PendingIntent.FLAG_UPDATE_CURRENT|PendingIntent.FLAG_IMMUTABLE;
        PendingIntent open=PendingIntent.getActivity(this,1,
            new Intent(this,MainActivity.class).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),flags);
        PendingIntent stop=PendingIntent.getService(this,2,new Intent(this,StreamService.class).setAction(STOP),flags);
        return new Notification.Builder(this,"playback").setSmallIcon(R.drawable.notice)
            .setColor(0xff11665a).setContentTitle("声渡").setContentText(info)
            .setOngoing(true).setOnlyAlertOnce(true).setContentIntent(open)
            .setVisibility(Notification.VISIBILITY_PRIVATE)
            .addAction(new Notification.Action.Builder((android.graphics.drawable.Icon)null,"停止串流",stop).build()).build();
    }
    private void notifyState(String text) {
        main.post(()->{if(!ending)try{getSystemService(NotificationManager.class).notify(18,notice(text));}catch(Exception ignored){}});
    }
    @Override public int onStartCommand(Intent intent,int flags,int id){
        if(intent==null || STOP.equals(intent.getAction())) {finishStream("");return START_NOT_STICKY;}
        if(projection!=null || ending)return START_NOT_STICKY;
        message=""; status=STARTING;StreamTile.refresh(this);
        try{
            Intent result=intent.getParcelableExtra("data");
            if(result==null)throw new IllegalArgumentException();
            startForeground(18,notice("正在准备连接"),ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION);
            projection=getSystemService(MediaProjectionManager.class).getMediaProjection(Activity.RESULT_OK,result);
            if(projection==null)throw new IllegalStateException();
            projection.registerCallback(ended,main);
            try{
                WifiManager manager=(WifiManager)getApplicationContext().getSystemService(WIFI_SERVICE);
                multicast=manager.createMulticastLock("shengdu:discovery");
                multicast.setReferenceCounted(false);multicast.acquire();
            }catch(Exception ignored){}
            Link.worker("Session",this::listen);
        }catch(Exception ex){finishStream("没有取得共享权限，请重新允许共享设备音频");}
        return START_NOT_STICKY;
    }
    private void listen(){
        try {
            KeyStore ks=KeyStore.getInstance("AndroidKeyStore");
            ks.load(null);
            if(!ks.containsAlias(ALIAS)) {
                KeyPairGenerator g=KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_EC,"AndroidKeyStore");
                Calendar end=Calendar.getInstance();end.add(Calendar.YEAR,25);
                g.initialize(new KeyGenParameterSpec.Builder(ALIAS,KeyProperties.PURPOSE_SIGN|KeyProperties.PURPOSE_VERIFY)
                    .setCertificateSubject(new X500Principal("CN=ShengDu"))
                    .setCertificateSerialNumber(BigInteger.ONE).setCertificateNotAfter(end.getTime())
                    .setAlgorithmParameterSpec(new ECGenParameterSpec("secp256r1"))
                    .setDigests(KeyProperties.DIGEST_SHA256,KeyProperties.DIGEST_SHA384,KeyProperties.DIGEST_SHA512,KeyProperties.DIGEST_NONE)
                    .build());
                g.generateKeyPair();
                ks.load(null);
            }
            final PrivateKey key=(PrivateKey)ks.getKey(ALIAS,null);
            final X509Certificate cert=(X509Certificate)ks.getCertificate(ALIAS);
            if(cert==null || key==null)throw new KeyStoreException();
            X509KeyManager km=new X509KeyManager(){
                public String[] getClientAliases(String kind,Principal[] a){return null;}
                public String chooseClientAlias(String[] kinds,Principal[] a,Socket s){return null;}
                public String[] getServerAliases(String kind,Principal[] a){return kind.startsWith("EC")?new String[]{ALIAS}:null;}
                public String chooseServerAlias(String kind,Principal[] a,Socket s){return kind.startsWith("EC")?ALIAS:null;}
                public X509Certificate[] getCertificateChain(String alias){return new X509Certificate[]{cert};}
                public PrivateKey getPrivateKey(String alias){return key;}
            };
            SSLContext ctx=SSLContext.getInstance("TLS");
            ctx.init(new KeyManager[]{km},null,Link.RNG);
            if(ending)return;
            Link serving=new Link(ctx,cert.getEncoded(),this);
            link=serving;
            if(ending){serving.close();return;}
            state(0,""); serving.run();
        } catch(BindException e){error("连接端口被占用，请稍后重试");}
        catch(Exception e){if(!ending)error("无法建立本机连接（"+e.getClass().getSimpleName()+"）");}
    }
    public boolean local(InetAddress addr){return Network.local(addr);}
    public int trust(byte[] hash){
        String value=getSharedPreferences(PREFS,0).getString(TRUST,null);
        if(value==null)return 0;
        return MessageDigest.isEqual(hash,Base64.decode(value,Base64.NO_WRAP))?1:-1;
    }
    public void remember(byte[] hash)throws Exception{
        if(!getSharedPreferences(PREFS,0).edit().putString(TRUST,Base64.encodeToString(hash,Base64.NO_WRAP)).commit())
            throw new IOException();
    }
    public synchronized void ask(String digits,String ip){
        if(ending)return;
        code=digits;remote=ip;status=PAIR;StreamTile.refresh(this);notifyState("请打开声渡，核对电脑上的配对码");
    }
    private void performance(boolean active){
        if(active && !ending){
            try{
                if(wake==null)wake=getSystemService(PowerManager.class).newWakeLock(
                    PowerManager.PARTIAL_WAKE_LOCK,"shengdu:audio");
                if(!wake.isHeld())wake.acquire();
            }catch(Exception ignored){}
            try{
                if(wifi==null)wifi=((WifiManager)getApplicationContext().getSystemService(WIFI_SERVICE))
                    .createWifiLock(WifiManager.WIFI_MODE_FULL_LOW_LATENCY,"shengdu:stream");
                if(!wifi.isHeld())wifi.acquire();
            }catch(Exception ignored){}
        } else {
            try{if(wake!=null && wake.isHeld())wake.release();}catch(Exception ignored){}
            try{if(wifi!=null && wifi.isHeld())wifi.release();}catch(Exception ignored){}
        }
    }
    public synchronized void state(int mode,String addr){
        if(ending)return;
        remote=addr;code="";peak=0;status=mode;StreamTile.refresh(this);
        main.post(()->{
            if(ending)return;
            sound.state(mode!=0);
            performance(mode==Link.UDP||mode==Link.TCP);
        });
        notifyState(mode==0?"正在等电脑连接":mode==Link.PAUSE?"电脑已暂停接收":"正在向电脑传送媒体声音");
    }
    public int savedLevel(){return getSharedPreferences("sound",0).getInt("sendLevel",100);}
    public void volume(int value,boolean linked){
        if(ending)return;
        VolumeControl.level=value;VolumeControl.linked=linked;
        if(!linked)getSharedPreferences("sound",0).edit().putInt("sendLevel",value).apply();
        main.post(()->{if(!ending)sound.sync();});
    }
    void changeLevel(int value){Link current=link;if(current!=null && !ending)current.adjust(value);}
    public void meter(int level){peak=level;}
    public void error(String why){main.post(()->finishStream(why));}
    public Link.AudioSource source() throws Exception {
        android.os.Process.setThreadPriority(android.os.Process.THREAD_PRIORITY_AUDIO);
        final MediaProjection p=projection;
        if(p==null)throw new IOException();
        AudioPlaybackCaptureConfiguration config=new AudioPlaybackCaptureConfiguration.Builder(p)
            .addMatchingUsage(AudioAttributes.USAGE_MEDIA)
            .addMatchingUsage(AudioAttributes.USAGE_GAME)
            .addMatchingUsage(AudioAttributes.USAGE_UNKNOWN).build();
        int min=AudioRecord.getMinBufferSize(48000,AudioFormat.CHANNEL_IN_STEREO,AudioFormat.ENCODING_PCM_16BIT);
        AudioFormat fmt=new AudioFormat.Builder().setSampleRate(48000).setEncoding(AudioFormat.ENCODING_PCM_16BIT)
            .setChannelMask(AudioFormat.CHANNEL_IN_STEREO).build();
        final AudioRecord recorder=new AudioRecord.Builder().setAudioPlaybackCaptureConfig(config)
            .setAudioFormat(fmt).setBufferSizeInBytes(Math.max(8*Link.BLOCK,2*min)).build();
        try {
            recorder.startRecording();
            if(recorder.getRecordingState()!=AudioRecord.RECORDSTATE_RECORDING)throw new IOException();
        }catch(Exception e){recorder.release();throw e;}
        return new Link.AudioSource(){
            public void read(byte[] b) throws Exception {
                int pos=0;
                while(pos<b.length){
                    int n=recorder.read(b,pos,b.length-pos,AudioRecord.READ_BLOCKING);
                    if(n<=0)throw new IOException();
                    pos+=n;
                }
            }
            public void close(){
                try{recorder.stop();}catch(Exception ignored){}
                recorder.release();
            }
        };
    }
    void confirm(boolean yes){
        Link l=link;if(l!=null)l.decide(yes);
    }
    void finishStream(String reason){
        synchronized(this){
            if(ending)return;
            ending=true;message=reason;status=IDLE;peak=0;remote="";code="";
        }
        StreamTile.refresh(this);
        Link current=link;if(current!=null)current.close();
        MediaProjection p=projection; projection=null;
        if(p!=null)try{p.unregisterCallback(ended);p.stop();}catch(Exception ignored){}
        sound.close();performance(false);
        try{if(multicast!=null && multicast.isHeld())multicast.release();}catch(Exception ignored){}
        stopForeground(STOP_FOREGROUND_REMOVE);
        stopSelf();
    }
    @Override public void onDestroy(){
        finishStream("");
        if(instance==this)instance=null;
        super.onDestroy();
    }
}
