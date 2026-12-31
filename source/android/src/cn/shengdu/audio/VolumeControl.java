package cn.shengdu.audio;

import android.content.*;
import android.database.ContentObserver;
import android.media.*;
import android.media.session.MediaSession;
import android.media.session.PlaybackState;
import android.os.*;
import android.provider.Settings;
import android.view.KeyEvent;
import android.widget.Toast;
import java.util.List;

/** Owns the phone's media volume only during an authenticated stream.
 * Neither microphone capture nor the device's ring or call volume is involved. */
final class VolumeControl {
    static final String ONLY="computerOnly";
    private static final int MUSIC=AudioManager.STREAM_MUSIC;
    private static final long RECONNECT_MS=5000;
    static volatile boolean silent;
    static volatile boolean connected;
    static volatile int level=100;
    static volatile boolean linked;
    private final StreamService service;
    private final SharedPreferences prefs;
    private final Handler main=new Handler(Looper.getMainLooper());
    private final AudioManager audio;
    private MediaSession session;
    private VolumeProvider remote;
    private boolean held, watching, closing, temporaryMute;
    private int route=-1,originalRoute=-1,originalVolume;
    private int pressed;
    private boolean globalKey;
    private long started;
    private final Runnable repeat=()->step(true);
    private Toast toast;
    private final Runnable feedback=()->showFeedback();
    private final Runnable expired=()->releaseLocal();
    private final Runnable check=()->monitor();
    private final Runnable onRoute=()->{if(held)ensureSilent();};
    private final ContentObserver observer=new ContentObserver(main){
        @Override public void onChange(boolean self){if(held)ensureSilent();}
    };
    private final AudioDeviceCallback devices=new AudioDeviceCallback(){
        @Override public void onAudioDevicesAdded(AudioDeviceInfo[] d){routeChanged();}
        @Override public void onAudioDevicesRemoved(AudioDeviceInfo[] d){routeChanged();}
    };
    VolumeControl(StreamService s){
        service=s;audio=s.getSystemService(AudioManager.class);
        prefs=s.getSharedPreferences("sound",Context.MODE_PRIVATE);
    }
    static boolean only(Context ctx){return ctx.getSharedPreferences("sound",0).getBoolean(ONLY,true);}
    static void only(Context ctx,boolean enabled){
        ctx.getSharedPreferences("sound",0).edit().putBoolean(ONLY,enabled).apply();
        StreamService owner=StreamService.instance;
        if(owner==null || owner.sound==null)return;
        if(!enabled)owner.sound.releaseLocal();
        else if(connected)owner.sound.holdLocal();
    }
    private static int musicRoute(AudioManager am){
        if(Build.VERSION.SDK_INT>=33)try{
            List<AudioDeviceInfo> sinks=am.getAudioDevicesForAttributes(
                new AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).build());
            if(!sinks.isEmpty())return sinks.get(0).getType();
        }catch(RuntimeException ignored){}
        if(am.isWiredHeadsetOn())return AudioDeviceInfo.TYPE_WIRED_HEADSET;
        if(am.isBluetoothA2dpOn())return AudioDeviceInfo.TYPE_BLUETOOTH_A2DP;
        return AudioDeviceInfo.TYPE_BUILTIN_SPEAKER;
    }
    private static String before(int type){return "before_"+type;}
    private static String since(int type){return "since_"+type;}
    // If Android killed the process, let the owner explicitly restore the saved volume.
    static void dismissRecovery(Context ctx){
        try{
            int type=musicRoute(ctx.getSystemService(AudioManager.class));
            ctx.getSharedPreferences("sound",0).edit().remove(before(type)).remove(since(type)).apply();
        }catch(RuntimeException ignored){}
    }
    static int recover(Context ctx,boolean apply){
        if(connected || StreamService.instance!=null)return 0;
        try{
            AudioManager am=ctx.getSystemService(AudioManager.class);
            int type=musicRoute(am);
            SharedPreferences p=ctx.getSharedPreferences("sound",0);
            int original=p.getInt(before(type),0);
            if(original<=0)return 0;
            long elapsed=System.currentTimeMillis()-p.getLong(since(type),0);
            if(am.getStreamVolume(MUSIC)!=0 || elapsed<0 || elapsed>86400000L){
                p.edit().remove(before(type)).remove(since(type)).apply();return 0;
            }
            if(apply){
                am.setStreamVolume(MUSIC,original,0);
                if(am.getStreamVolume(MUSIC)>0)p.edit().remove(before(type)).remove(since(type)).apply();
            }
            return original;
        }catch(RuntimeException e){return 0;}
    }
    private void routeChanged(){
        if(!held)return;
        main.removeCallbacks(onRoute);main.postDelayed(onRoute,135);
        ensureSilent();
    }
    private void holdLocal(){
        if(held || closing || !only(service))return;
        held=true;route=originalRoute=-1;originalVolume=0;temporaryMute=false;
        ensureSilent();
        try{service.getContentResolver().registerContentObserver(Settings.System.CONTENT_URI,true,observer);}catch(Exception ignored){}
        try{audio.registerAudioDeviceCallback(devices,main);}catch(Exception ignored){}
    }
    private void ensureSilent(){
        if(!held || closing)return;
        try{
            if(audio.isVolumeFixed()){silent=false;return;}
            int type=musicRoute(audio),v=audio.getStreamVolume(MUSIC);
            if(route!=type){
                route=type;
                if(originalRoute<0){originalRoute=type;originalVolume=v;}
                if(v>0 || System.currentTimeMillis()-prefs.getLong(since(type),0)>86400000L){
                    prefs.edit().putInt(before(type),v).putLong(since(type),System.currentTimeMillis()).apply();
                }
            }
            if(v!=0){
                // A stream mute retains per-device indices on platforms that support it.
                audio.adjustStreamVolume(MUSIC,AudioManager.ADJUST_MUTE,0);
                temporaryMute=audio.isStreamMute(MUSIC);
                if(audio.getStreamVolume(MUSIC)>0){temporaryMute=false;audio.setStreamVolume(MUSIC,0,0);}
            }
            silent=audio.getStreamVolume(MUSIC)==0;
        }catch(RuntimeException failure){silent=false;}
    }
    private void releaseLocal(){
        main.removeCallbacks(expired);main.removeCallbacks(onRoute);
        if(!held)return;
        held=false;silent=false;
        try{service.getContentResolver().unregisterContentObserver(observer);}catch(Exception ignored){}
        try{audio.unregisterAudioDeviceCallback(devices);}catch(Exception ignored){}
        try{
            int type=musicRoute(audio);
            if(temporaryMute && originalVolume>0 && audio.isStreamMute(MUSIC))
                audio.adjustStreamVolume(MUSIC,AudioManager.ADJUST_UNMUTE,0);
            if(temporaryMute && originalRoute!=type && originalRoute>=0 && originalVolume>0)
                prefs.edit().remove(before(originalRoute)).remove(since(originalRoute)).apply();
            if(type==route){
                int value=prefs.getInt(before(type),0);
                if(value>0 && audio.getStreamVolume(MUSIC)==0)audio.setStreamVolume(MUSIC,value,0);
                if(value==0 || audio.getStreamVolume(MUSIC)!=0)
                    prefs.edit().remove(before(type)).remove(since(type)).apply();
            }
        }catch(RuntimeException ignored){}
        route=-1;
    }
    private boolean allowed(){
        try{return connected && !closing && audio.getMode()==AudioManager.MODE_NORMAL;}
        catch(RuntimeException e){return false;}
    }
    private void startSession(){
        if(session!=null || !allowed())return;
        try{
            MediaSession m=new MediaSession(service,"ShengDuRemote");
            session=m;
            remote=new VolumeProvider(VolumeProvider.VOLUME_CONTROL_ABSOLUTE,100,level){
                @Override public void onAdjustVolume(int direction){
                    main.post(()->{
                        if(this!=remote || !allowed())return;
                        if(direction==AudioManager.ADJUST_RAISE || direction==AudioManager.ADJUST_LOWER)
                            service.changeLevel(level+5*direction);
                    });
                }
                @Override public void onSetVolumeTo(int value){
                    main.post(()->{if(this==remote && allowed())service.changeLevel(value);});
                }
            };
            // Android delivers VolumeProvider messages on the session callback's handler.
            m.setCallback(new MediaSession.Callback(){},main);
            m.setPlaybackToRemote(remote);
            m.setMetadata(new MediaMetadata.Builder().putString(MediaMetadata.METADATA_KEY_TITLE,"声渡")
                .putString(MediaMetadata.METADATA_KEY_ARTIST,"电脑播放").build());
            m.setPlaybackState(new PlaybackState.Builder().setState(PlaybackState.STATE_PLAYING,
                PlaybackState.PLAYBACK_POSITION_UNKNOWN,1).build());
            m.setActive(true);
        }catch(RuntimeException e){endSession();}
    }
    private void endSession(){
        remote=null;MediaSession s=session;session=null;
        if(s!=null)try{s.release();}catch(RuntimeException ignored){}
    }
    void sync(){
        if(remote!=null && remote.getCurrentVolume()!=level)try{remote.setCurrentVolume(level);}catch(RuntimeException ignored){}
    }
    private void monitor(){
        if(!watching || closing)return;
        if(connected){
            if(allowed())startSession();else endSession();
        }
        if(held)ensureSilent();
        main.postDelayed(check,850);
    }
    void state(boolean live){
        if(closing || connected==live)return;
        connected=live;
        if(live){
            main.removeCallbacks(expired);
            holdLocal();startSession();sync();
            watching=true;
            main.removeCallbacks(check);main.postDelayed(check,850);
        }else{
            releaseKey();endSession();watching=false;
            main.removeCallbacks(check);main.removeCallbacks(feedback);
            if(held)main.postDelayed(expired,RECONNECT_MS);
        }
        VolumeKeys.refresh();
    }
    static boolean handle(KeyEvent event,boolean background){
        final int key=event.getKeyCode();
        if(key!=KeyEvent.KEYCODE_VOLUME_DOWN && key!=KeyEvent.KEYCODE_VOLUME_UP)return false;
        StreamService s=StreamService.instance;
        if(s==null||s.sound==null||!s.sound.allowed())return false;
        VolumeControl c=s.sound;
        if(event.getAction()==KeyEvent.ACTION_UP){
            if(c.pressed==key)c.releaseKey();
        }else if(event.getAction()==KeyEvent.ACTION_DOWN && event.getRepeatCount()==0){
            c.releaseKey();c.pressed=key;c.globalKey=background;
            c.started=SystemClock.uptimeMillis();c.step(false);
        }
        return true;
    }
    void releaseKey(){pressed=0;main.removeCallbacks(repeat);}
    void leftActivity(){if(!globalKey)releaseKey();}
    private void step(boolean heldDown){
        if(pressed==0 || !allowed() || SystemClock.uptimeMillis()-started>2550){releaseKey();return;}
        boolean up=pressed==KeyEvent.KEYCODE_VOLUME_UP;
        service.changeLevel(level+(up?5:-5));
        if(globalKey && !MainActivity.visible){
            sync();main.removeCallbacks(feedback);
            if(!VolumeKeys.display())main.postDelayed(feedback,170);
        }
        if(up?level<100:level>0)main.postDelayed(repeat,heldDown?105:420);
    }
    private void showFeedback(){
        if(!connected||closing)return;
        if(toast!=null)toast.cancel();
        toast=Toast.makeText(service,(linked?"电脑音量  ":"发送音量  ")+level+"%",Toast.LENGTH_SHORT);toast.show();
    }
    void close(){
        if(closing)return;
        closing=true;connected=false;watching=false;
        VolumeKeys.refresh();
        releaseKey();endSession();releaseLocal();main.removeCallbacksAndMessages(null);
        if(toast!=null)toast.cancel();
        linked=false;silent=false;
    }
}
