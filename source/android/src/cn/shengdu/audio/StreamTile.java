package cn.shengdu.audio;

import android.app.PendingIntent;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.os.*;
import android.service.quicksettings.*;
import android.widget.Toast;

/** Publish stream state on changes, even while the Quick Settings panel is closed. */
public final class StreamTile extends TileService {
    private static final Handler main=new Handler(Looper.getMainLooper());
    private static long lastAction;
    private static StreamTile listening;
    private static final Object updateToken=new Object();
    static void refresh(Context context){
        Context app=context.getApplicationContext();
        main.removeCallbacksAndMessages(updateToken);
        main.postDelayed(()->{
            if(listening!=null){listening.render();return;}
            try{TileService.requestListeningState(app,new ComponentName(app,StreamTile.class));}
            catch(RuntimeException ignored){}
        },updateToken,90);
    }
    private void render(){
        try{
            Tile t=getQsTile();if(t==null)return;
            int s=StreamService.status;
            boolean active=s!=StreamService.IDLE;
            String summary=s==StreamService.IDLE?"开始串流":s==StreamService.STARTING?"正在准备":
                s==StreamService.PAIR?"等待配对":s==0?"等待电脑":s==Link.PAUSE?"已暂停":"正在串流";
            t.setLabel("声渡");t.setSubtitle(summary);
            t.setContentDescription("声渡，"+summary+(active?"，点按停止串流":""));
            t.setState(active?Tile.STATE_ACTIVE:Tile.STATE_INACTIVE);t.updateTile();
        }catch(RuntimeException ignored){}
    }
    @Override public void onTileAdded(){super.onTileAdded();refresh(this);}
    @Override public void onStartListening(){super.onStartListening();listening=this;render();}
    @Override public void onStopListening(){if(listening==this)listening=null;super.onStopListening();}
    @Override public void onDestroy(){if(listening==this)listening=null;super.onDestroy();}
    @Override public void onClick(){
        super.onClick();
        long now=SystemClock.elapsedRealtime();
        if(now-lastAction<550)return;
        lastAction=now;
        final boolean stop=StreamService.status!=StreamService.IDLE;
        Runnable run=()->{
            StreamService owner=StreamService.instance;
            if(stop){
                if(owner!=null && StreamService.status!=StreamService.IDLE)owner.finishStream("");
                // System UI can keep the tap binding alive without another onStartListening callback.
                render();return;
            }
            if(StreamService.status!=StreamService.IDLE){refresh(this);return;}
            Intent intent=new Intent(this,QuickStart.class)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK|Intent.FLAG_ACTIVITY_SINGLE_TOP);
            try{
                if(Build.VERSION.SDK_INT>=34){
                    PendingIntent ticket=PendingIntent.getActivity(this,20,intent,
                        PendingIntent.FLAG_IMMUTABLE|PendingIntent.FLAG_UPDATE_CURRENT);
                    startActivityAndCollapse(ticket);
                }else startActivityAndCollapse(intent);
            }catch(RuntimeException e){
                Toast.makeText(this,"请打开声渡，点「开始串流」",Toast.LENGTH_SHORT).show();
            }
        };
        if(isLocked())unlockAndRun(run);else run.run();
    }
}
