package cn.shengdu.audio;

import android.content.Intent;
import android.os.Bundle;
import android.widget.Toast;

/** An internal, transient activity. It only opens the app window for first-time pairing. */
public final class QuickStart extends CaptureActivity {
    @Override protected void onCreate(Bundle saved){
        super.onCreate(saved);
        if(asking)return;
        if(StreamService.status!=StreamService.IDLE){
            StreamService owner=StreamService.instance;
            if("cn.shengdu.audio.TOGGLE".equals(getIntent().getAction()) && owner!=null){
                owner.finishStream("");
                Toast.makeText(this,"已停止串流",Toast.LENGTH_SHORT).show();
            }
            finish();return;
        }
        beginCapture();
    }
    @Override void completed(boolean ok){
        if(isFinishing())return;
        if(ok && !StreamService.paired(this)){
            startActivity(new Intent(this,MainActivity.class).addFlags(
                Intent.FLAG_ACTIVITY_NEW_TASK|Intent.FLAG_ACTIVITY_CLEAR_TOP|Intent.FLAG_ACTIVITY_SINGLE_TOP));
        }else if(!ok && !StreamService.message.isEmpty() && !StreamService.message.startsWith("已取消")){
            Toast.makeText(this,StreamService.message,Toast.LENGTH_SHORT).show();
        }
        finish();
    }
}
